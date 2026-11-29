using System.Runtime.ExceptionServices;
using CharacterRuntime.Acs;

namespace CharacterRuntime.Core;

/// <summary>Byte budgets of one <see cref="CharacterResources"/> (per character source, shared by every animation, preview and request
/// that uses it). Defaults were chosen from memory measurements of typical characters.</summary>
/// <param name="ImageCacheBytes">Decoded indexed images kept (1 byte per pixel). Shared images that their owner keeps resident anyway
/// (<see cref="IndexedImage.IsShared"/>) are not copied and not counted.</param>
/// <param name="FrameCacheBytes">Composed canvas RGBA frames kept (width × height × 4 each).</param>
public sealed record ResourceBudget(long ImageCacheBytes = 64L * 1024 * 1024, long FrameCacheBytes = 16L * 1024 * 1024);

/// <summary>Resource counters of one <see cref="CharacterResources"/> (snapshot).</summary>
public readonly record struct ResourceStatistics(CacheStatistics Images, CacheStatistics Frames, long ImageDecodes, long Compositions,
    long MouthCompositions, long AnimationChecks, long Generations, long StalePublishesDiscarded, long RevisionsKeepingCaches);

/// <summary>
/// The identity of one composed frame's pixels: content generation, canvas, the ordered layer set (image, offset) and the mouth overlay
/// (image, offset, Replace Body). Two frames with equal keys compose to identical pixels, so they share one bitmap across animations.
/// </summary>
/// <remarks>Equality compares every component (a hash collision can never cause reuse). The layer list is copied when the key is made,
/// so later writes to the inspection model cannot change a stored key. Palette, color key, undecodable images and canvas policy belong to
/// the content revision, which the generation identifies. Animation and frame indexes are deliberately NOT part of the key.</remarks>
public sealed class FrameKey : IEquatable<FrameKey>
{
    readonly (uint Image, short X, short Y)[] layers;
    readonly int hash;
    public long Generation { get; }
    public int Width { get; }
    public int Height { get; }
    /// <summary>The mouth overlay image, or -1 for a plain frame.</summary>
    public int MouthImage { get; }
    public short MouthX { get; }
    public short MouthY { get; }
    public bool ReplaceBody { get; }
    public int LayerCount => layers.Length;
    internal (uint Image, short X, short Y)[] Layers => layers;
    internal FrameKey(long generation, int width, int height, IReadOnlyList<Layer> source, MouthOverlayRecord? mouth)
    {
        Generation = generation; Width = width; Height = height;
        layers = new (uint, short, short)[source.Count];
        for (int i = 0; i < layers.Length; i++) layers[i] = (source[i].Image, source[i].X, source[i].Y);
        MouthImage = mouth?.Image ?? -1; MouthX = mouth?.X ?? 0; MouthY = mouth?.Y ?? 0; ReplaceBody = mouth?.ReplaceFlag == 1;
        var h = new HashCode(); h.Add(generation); h.Add(width); h.Add(height); h.Add(MouthImage); h.Add(MouthX); h.Add(MouthY); h.Add(ReplaceBody);
        foreach (var l in layers) h.Add(l); hash = h.ToHashCode();
    }
    public bool Equals(FrameKey? other) => other is not null && (ReferenceEquals(this, other) ||
        hash == other.hash && Generation == other.Generation && Width == other.Width && Height == other.Height && MouthImage == other.MouthImage &&
        MouthX == other.MouthX && MouthY == other.MouthY && ReplaceBody == other.ReplaceBody && layers.AsSpan().SequenceEqual(other.layers));
    public override bool Equals(object? obj) => Equals(obj as FrameKey);
    public override int GetHashCode() => hash;
    public override string ToString() => $"g{Generation} {Width}x{Height} [{string.Join(";", layers.Select(l => $"{l.Image}@{l.X},{l.Y}"))}]" + (MouthImage >= 0 ? $" mouth {MouthImage}@{MouthX},{MouthY}{(ReplaceBody ? " replace" : "")}" : "");
}

/// <summary>
/// Portable, bounded resource management for one character source: decoded indexed images and composed RGBA frames are produced on
/// demand and kept in byte-bounded LRU caches shared by every animation, preview and request of that source. Thread-safe.
/// </summary>
/// <remarks>
/// <para>Identity and invalidation: the caches belong to one <see cref="CharacterContent"/> revision. Every call compares the source's
/// current <see cref="ICharacterSource.Content"/> with the one cached; a different object (an edited project) starts a new generation and
/// drops everything, unless the new revision proves it draws every image identically (<see cref="CharacterContent.DrawsLike"/>, for example a
/// duration edit), in which case images and frames are kept and only the animation checks are dropped. Work that started under an older generation may finish, but its result is never published (it is still returned to
/// its caller, which asked for that revision). <see cref="Invalidate"/> forces a new generation.</para>
/// <para>Hold frames: <see cref="ComposeFrame"/> composes exactly a frame's own layers and is context-free (an image-less frame is a blank
/// canvas). Whether an image-less frame instead repeats the previous image is a presentation rule of the caller:
/// <see cref="SequentialSource"/> applies the preview rule (<see cref="Compositor.HoldsPreviousFrame"/>) by index, never by caching a held
/// image under the image-less frame's key; request playback presents nothing (<c>Agent.TryPresent</c>).</para>
/// </remarks>
public sealed class CharacterResources : IDisposable
{
    readonly object gate = new();
    readonly ByteBudgetCache<uint, IndexedImage> images;
    readonly ByteBudgetCache<FrameKey, RgbaBitmap> frames;
    readonly Dictionary<uint, bool> undecodable = new(); // per generation: image -> cannot be decoded
    readonly Dictionary<int, (IReadOnlyList<string>? Warnings, ExceptionDispatchInfo? Error)> checks = new();
    CharacterContent? content;
    long generation, decodes, compositions, mouthCompositions, animationChecks, stale, retained;
    bool disposed;

    public CharacterResources(ICharacterSource source, ResourceBudget? budget = null)
    {
        Source = source ?? throw new ArgumentNullException(nameof(source));
        Budget = budget ?? new();
        images = new(Budget.ImageCacheBytes); frames = new(Budget.FrameCacheBytes);
    }
    public ICharacterSource Source { get; }
    public ResourceBudget Budget { get; }

    /// <summary>The content revision currently cached and its generation number (a new source content starts a new generation).</summary>
    public (CharacterContent Content, long Generation) Current()
    {
        var now = Source.Content;
        lock (gate)
        {
            if (!ReferenceEquals(now, content))
            {
                // A revision that draws every image exactly like the cached one (for example a duration or layer edit of a project) keeps
                // the decoded images and composed frames; only the memoized animation checks depend on the metadata.
                if (content != null && now.DrawsLike(content)) { content = now; checks.Clear(); retained++; }
                else { content = now; NewGeneration(); }
            }
            return (content!, generation);
        }
    }
    /// <summary>The current generation (after comparing with the source's current content).</summary>
    public long Generation => Current().Generation;
    /// <summary>Drops every cached resource and starts a new generation (explicit invalidation; normally unnecessary because a changed
    /// source publishes a new content object).</summary>
    public void Invalidate() { lock (gate) { content = Source.Content; NewGeneration(); } }
    void NewGeneration() { generation++; images.Clear(); frames.Clear(); undecodable.Clear(); checks.Clear(); }

    public ResourceStatistics Statistics
    {
        get { lock (gate) return new(images.Statistics, frames.Statistics, decodes, compositions, mouthCompositions, animationChecks, generation, stale, retained); }
    }

    /// <summary>Validates an animation like the source's bulk decode (same refusals and warnings; memoized per generation, including a
    /// refusal) without composing it. Images decoded on the way warm the image cache.</summary>
    public IReadOnlyList<string> CheckAnimation(int animation, CancellationToken cancellation = default)
    {
        var (c, g) = Current();
        lock (gate)
        {
            if (checks.TryGetValue(animation, out var known))
            {
                known.Error?.Throw();
                return known.Warnings!;
            }
        }
        IReadOnlyList<string> warnings;
        try
        {
            warnings = c.CheckAnimation(animation, (index, image) => { Interlocked.Increment(ref decodes); Publish(g, index, image); }, cancellation);
            Interlocked.Increment(ref animationChecks);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Interlocked.Increment(ref animationChecks);
            lock (gate) if (g == generation && !disposed) checks[animation] = (null, ExceptionDispatchInfo.Capture(ex));
            throw;
        }
        lock (gate) if (g == generation && !disposed) checks[animation] = (warnings, null);
        return warnings;
    }

    /// <summary>The pixel identity of a frame's own layers (no mouth).</summary>
    public FrameKey FrameKey(int animation, int frame) { var (c, g) = Current(); return Key(c, g, animation, frame, null); }
    static FrameKey Key(CharacterContent c, long g, int animation, int frame, MouthOverlayRecord? mouth)
        => new(g, c.Width, c.Height, c.Character.Animations[animation].Frames[frame].Layers, mouth);

    /// <summary>Composes the frame's own layers (an image-less frame is a blank canvas), from the cache when an identical layer set was
    /// composed before in any animation of this generation.</summary>
    public RgbaBitmap ComposeFrame(int animation, int frame, CancellationToken cancellation = default)
    {
        var (c, g) = Current();
        return Compose(c, g, Key(c, g, animation, frame, null), cancellation);
    }
    /// <summary>The frame with one mouth overlay applied (the source's mouth refusals; cached under a key that includes the overlay).</summary>
    public RgbaBitmap ComposeMouthFrame(int animation, int frame, MouthShape shape, CancellationToken cancellation = default)
    {
        var (c, g) = Current();
        var mouth = c.SelectMouth(animation, frame, shape);
        return Compose(c, g, Key(c, g, animation, frame, mouth), cancellation);
    }
    /// <summary>Key of the mouth frame (performs the source's mouth refusal checks).</summary>
    public FrameKey MouthKey(int animation, int frame, MouthShape shape)
    { var (c, g) = Current(); return Key(c, g, animation, frame, c.SelectMouth(animation, frame, shape)); }

    internal RgbaBitmap Compose(FrameKey key, CancellationToken cancellation)
    {
        var (c, g) = Current();
        if (key.Generation != g) throw new InvalidOperationException("The frame key belongs to an earlier content revision.");
        return Compose(c, g, key, cancellation);
    }
    RgbaBitmap Compose(CharacterContent c, long g, FrameKey key, CancellationToken cancellation)
    {
        lock (gate) if (g == generation && frames.TryGet(key, out var hit)) return hit;
        cancellation.ThrowIfCancellationRequested();
        var layers = new IndexedLayer?[key.LayerCount];
        var source = key.Layers;
        for (int i = 0; i < layers.Length; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            layers[i] = Image(c, g, source[i].Image) is { } image ? new(image, source[i].X, source[i].Y) : null;
        }
        RgbaBitmap bitmap;
        if (key.MouthImage < 0) { bitmap = Compositor.ComposeIndexedFrame(c.Width, c.Height, layers, c.Palette.Span, c.TransparentIndex, c.MaxBitmapBytes); Interlocked.Increment(ref compositions); }
        else
        {
            var overlay = Image(c, g, (uint)key.MouthImage) is { } image ? new IndexedLayer(image, key.MouthX, key.MouthY) : null;
            bitmap = Compositor.ComposeIndexedMouthFrame(c.Width, c.Height, layers, overlay, key.ReplaceBody, c.Palette.Span, c.TransparentIndex, c.MaxBitmapBytes);
            Interlocked.Increment(ref mouthCompositions);
        }
        lock (gate)
        {
            if (g != generation || disposed) stale++;
            else frames.Add(key, bitmap, bitmap.ByteLength);
        }
        return bitmap;
    }

    IndexedImage? Image(CharacterContent c, long g, uint index)
    {
        lock (gate)
        {
            if (g == generation)
            {
                if (undecodable.TryGetValue(index, out bool bad) && bad) return null;
                if (images.TryGet(index, out var cached)) return cached;
            }
        }
        var image = c.ReadImage(index); Interlocked.Increment(ref decodes);
        if (image == null) { lock (gate) if (g == generation && !disposed) undecodable[index] = true; return null; }
        Publish(g, index, image);
        return image;
    }
    void Publish(long g, uint index, IndexedImage image)
    {
        lock (gate)
        {
            if (g != generation || disposed) { stale++; return; }
            // Shared images (kept resident by their owner) are not copied and cost nothing extra; they are not cached.
            if (!image.IsShared) images.Add(index, image, image.ByteLength);
        }
    }

    /// <summary>The preview hold rule by index: the frame whose composition the sequential preview shows at <paramref name="frame"/> —
    /// the frame itself when it has image layers, otherwise the nearest earlier frame with layers; when there is none, frame 0 (an
    /// image-less first frame composes to a blank canvas). Same result as <see cref="Compositor.HoldsPreviousFrame"/> applied in order.</summary>
    public int SequentialSource(int animation, int frame) => SequentialSource(Current().Content.Character.Animations[animation], frame);
    internal static int SequentialSource(Animation animation, int frame)
    {
        for (int f = frame; f >= 0; f--) if (animation.Frames[f].Layers.Length > 0) return f;
        return 0;
    }

    /// <summary>An animation for previews and exports with lazily composed frames: <see cref="DecodedAnimation.Frames"/> composes frame
    /// <c>i</c> when it is read (sequential hold rule applied), through the shared caches. Validation, warnings and refusals are those of
    /// the source's bulk decode, except that the bulk whole-animation byte limits do not apply. The frames belong to the revision that was
    /// current when it was opened, even if the source changes later.</summary>
    public DecodedAnimation OpenAnimation(int animation, CancellationToken cancellation = default)
    {
        var (c, g) = Current();
        var warnings = CheckAnimation(animation, cancellation);
        var a = c.Character.Animations[animation];
        return new(a.Name, new LazyFrames(this, c, g, animation), Array.AsReadOnly(a.Frames.Select(f => (int)f.DurationTicks * 10).ToArray()), warnings);
    }
    sealed class LazyFrames(CharacterResources owner, CharacterContent content, long generation, int animation) : IReadOnlyList<RgbaBitmap>
    {
        public int Count => content.Character.Animations[animation].Frames.Length;
        public RgbaBitmap this[int index]
        {
            get
            {
                if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
                int source = SequentialSource(content.Character.Animations[animation], index);
                return owner.Compose(content, generation, Key(content, generation, animation, source, null), CancellationToken.None);
            }
        }
        public IEnumerator<RgbaBitmap> GetEnumerator() { for (int i = 0; i < Count; i++) yield return this[i]; }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>Releases every cached resource. Later calls still work (results are computed, never cached).</summary>
    public void Dispose() { lock (gate) { disposed = true; images.Clear(); frames.Clear(); undecodable.Clear(); checks.Clear(); } }
}
