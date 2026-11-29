namespace CharacterRuntime.Acs;

/// <summary>The image and sound decoding surface shared by an ACS 2.x document (<see cref="AcsDocument"/>) and an ACS 1.5 document
/// (<see cref="Acs15Document"/>): the inspection model plus per-index decoding with one set of checks, codes and messages. The runtime's
/// composition (<c>AcsComposition</c>) works over it, so both formats use the same composition rules.</summary>
public interface IAcsDocument
{
    /// <summary>The inspection model (read-only by contract).</summary>
    Character Character { get; }
    DecodeLimits Limits { get; }
    string Source { get; }
    ReadOnlyMemory<uint> DecodePalette { get; }
    byte DecodeTransparentIndex { get; }
    RgbaBitmap DecodeImage(uint index, ISet<string>? warnings = null);
    IndexedImage DecodeIndexedImage(uint index, ISet<string>? warnings = null);
    WaveAudio ReadSound(int index);
}

/// <summary>Byte budget of the decoded-stream cache of one <see cref="Acs15Document"/> (decoded animation payloads kept for image and
/// sound reads). Images decoded from them are cached by the runtime's own resources, so this cache only avoids repeated LZ expansion of
/// the same stream.</summary>
public sealed record Acs15StreamBudget(long DecodedStreamBytes = 8L * 1024 * 1024);

/// <summary>Counters of the decoded-stream cache (snapshot). <see cref="OpenDecompressions"/> counts the one pass over every stream when
/// the document is opened; <see cref="Decompressions"/> the later expansions for image and sound reads.</summary>
public readonly record struct Acs15StreamStatistics(long OpenDecompressions, long Decompressions, long Hits, long Evictions, long CachedBytes, int CachedStreams);

public enum Acs15ImageKind { Frame, Mouth }

/// <summary>Where a runtime image index comes from: the legacy animation (index into the <c>char.acf</c> list), its stream, and the
/// record inside the decoded stream (offset into the decoded payload, not into the file).</summary>
public sealed record Acs15ImageOrigin(int LegacyAnimation, string StreamName, Acs15ImageKind Kind, int LocalImage, int Frame, int Overlay,
    int DecodedOffset, int PixelOffset, int PixelLength, int Width, int Height, int RegionOffset, int RegionLength);

/// <summary>Where a runtime sound index comes from.</summary>
public sealed record Acs15SoundOrigin(int LegacyAnimation, string StreamName, int LocalSound, int DecodedOffset, int DataOffset, int Length);

/// <summary>
/// An ACS 1.5 character opened for inspection and direct playback: the raw legacy model (<see cref="File"/>, <see cref="Layouts"/>) and an
/// ACS 2.x-shaped inspection model (<see cref="Character"/>) built with the conventions of <see cref="Acs15Conversion"/>, with images and
/// sounds decoded on demand. No ACS 2.1 file is produced.
/// </summary>
/// <remarks>
/// <para>Resources: opening expands every animation stream once to read its layout (one stream at a time) and keeps only the compound
/// file, the layouts and the inspection model. Image and sound reads re-expand the owning stream through a byte-bounded LRU of decoded
/// payloads (<see cref="Acs15StreamBudget"/>); the runtime caches decoded images itself (<c>CharacterResources</c>), so streams are not
/// retained permanently.</para>
/// <para>Identity: runtime image indexes are assigned once, in list order of the intact animations: each animation's frame images (record
/// order), then its non-empty mouth bitmaps (frame order, overlay order). Sounds likewise. Indexes are stable for the document's lifetime;
/// equal pixels in different streams keep different indexes (no hashing is involved).</para>
/// <para>Damaged animations (<see cref="Unavailable"/>) are not part of <see cref="Character"/>; states and returns that name them keep the
/// names verbatim and are reported (<see cref="Findings"/>). Nothing is redirected or repaired.</para>
/// <para>Inspection-model values for a legacy character: <c>Major/Minor</c> = the legacy version (1.30/1.31), <c>Style</c> = the stored
/// value, <c>UnknownHeader</c> = 0 (absent in 1.5), one name with LANGID 0x0409 (default), retained <c>tts</c>/<c>balloon</c> blocks in
/// the converted ACS 2.1 layout, no locators (<see cref="Character.Images"/>/<see cref="Character.Sounds"/> carry zero locators — use
/// <see cref="ImageOrigins"/>/<see cref="SoundOrigins"/> for provenance).</para>
/// </remarks>
public sealed class Acs15Document : IAcsDocument
{
    readonly Acs15File file;
    readonly DecodeLimits limits;
    readonly Acs15StreamBudget budget;
    readonly uint[] palette;
    readonly byte transparent;
    readonly Acs15AnimationLayout?[] layouts;
    readonly Acs15ImageOrigin[] images;
    readonly Acs15SoundOrigin[] sounds;
    readonly object gate = new();
    readonly Dictionary<int, LinkedListNode<CachedStream>> cache = new();
    readonly LinkedList<CachedStream> lru = new();
    long cachedBytes, openDecompressions, decompressions, hits, evictions;

    sealed class CachedStream(int animation)
    {
        public readonly int Animation = animation;
        public Lazy<byte[]>? Data;
        public long Bytes;
    }

    Acs15Document(byte[] bytes, string source, DecodeLimits limits, Acs15StreamBudget budget, CancellationToken cancellation)
    {
        Source = source; this.limits = limits; this.budget = budget;
        file = Acs15Reader.Open(bytes);
        var h = file.Header;
        if (h.Width > limits.MaxDimension || h.Height > limits.MaxDimension || (long)h.Width * h.Height * 4 > limits.MaxBitmapBytes)
            throw new AcsFormatException("image-limit", $"Dimensions {h.Width}x{h.Height} exceed decode policy or are empty.");
        palette = h.Palette.ToArray(); transparent = h.TransparentIndex;
        layouts = new Acs15AnimationLayout?[h.Animations.Length];
        var unavailable = new List<Acs15AnimationError>();
        var findings = new List<string>();
        var imageList = new List<Acs15ImageOrigin>(); var soundList = new List<Acs15SoundOrigin>();
        var animations = new List<Animation>(); var loaded = new List<int>();
        int emptyMouths = 0;
        for (int a = 0; a < h.Animations.Length; a++)
        {
            cancellation.ThrowIfCancellationRequested();
            var entry = h.Animations[a];
            if (!Acs15Reader.TryLoadAnimation(file, a, out var content, out var error, cancellation)) { unavailable.Add(error!); continue; }
            openDecompressions++;
            var layout = content!.Layout; layouts[a] = layout;
            if (layout.ChecksumMismatch) findings.Add($"Animation '{entry.Name}': stream checksum 0x{layout.Envelope.Checksum:X8} differs from the char.acf value 0x{entry.Checksum:X8} (algorithm unknown; reported, not repaired).");
            int imageBase = imageList.Count, soundBase = soundList.Count;
            for (int i = 0; i < layout.Images.Length; i++)
            {
                var im = layout.Images[i];
                imageList.Add(new(a, entry.StreamName, Acs15ImageKind.Frame, i, -1, -1, im.DecodedOffset, im.PixelOffset, im.PixelLength, h.Width, h.Height, im.RegionOffset, im.RegionLength));
            }
            for (int s = 0; s < layout.Sounds.Length; s++)
            {
                var so = layout.Sounds[s];
                soundList.Add(new(a, entry.StreamName, s, so.DecodedOffset, so.DataOffset, so.Length));
            }
            var frames = new Frame[layout.Frames.Length];
            for (int f = 0; f < frames.Length; f++)
            {
                var fr = layout.Frames[f];
                if (fr.Word6 != 0 || fr.Word8 != 0) findings.Add($"Animation '{entry.Name}' frame {f}: unknown frame words are {fr.Word6}, {fr.Word8} (0 everywhere in the corpus; preserved, not interpreted).");
                var mouths = new List<byte>();
                for (int m = 0; m < fr.Mouths.Length; m++)
                {
                    var mo = fr.Mouths[m];
                    if (mo.IsEmpty) { emptyMouths++; continue; }
                    if (mo.Flag != 0) findings.Add($"Animation '{entry.Name}' frame {f} mouth {m}: overlay flag {mo.Flag} (0 everywhere in the corpus; meaning unknown; not interpreted, the converted record uses Replace 0).");
                    int global = imageList.Count;
                    if (global > ushort.MaxValue) throw new AcsFormatException("limit", "More than 65,536 images cannot be referenced by mouth records.");
                    imageList.Add(new(a, entry.StreamName, Acs15ImageKind.Mouth, -1, f, m, mo.DecodedOffset, mo.PixelOffset, (int)mo.PixelLength, mo.Width, mo.Height, 0, 0));
                    var record = new byte[14]; Acs15Conversion.WriteMouthRecord(record, mo, (ushort)global); mouths.AddRange(record);
                }
                var layers = fr.Image == Acs15Frame.NoImage ? Array.Empty<Layer>() : [new Layer((uint)(imageBase + fr.Image), 0, 0)];
                short sound = fr.Sound < 0 ? fr.Sound : checked((short)(soundBase + fr.Sound));
                frames[f] = new(layers, sound, fr.Duration, Acs15Conversion.ExitFrame, fr.Branches.ToArray(), mouths.ToArray());
            }
            animations.Add(new(entry.Name, entry.Name, Acs15Conversion.ReturnType(entry), entry.ReturnName, frames, 0));
            loaded.Add(a);
        }
        if (imageList.Count > limits.MaxImages) throw new AcsFormatException("image-limit", "Image count exceeds decode policy.");
        if (emptyMouths > 0) findings.Add($"{emptyMouths} empty mouth record(s) (size 0) are not converted.");
        foreach (string s in file.UnlistedStreams) findings.Add($"Stream '{s}' is not named by the animation list (ignored).");
        var available = new HashSet<string>(animations.Select(x => x.Name), StringComparer.OrdinalIgnoreCase);
        var damaged = new HashSet<string>(unavailable.Select(x => x.Name), StringComparer.OrdinalIgnoreCase);
        string Missing(string name) => damaged.Contains(name) ? "is unavailable (damaged stream)" : "does not exist";
        foreach (var state in h.States) foreach (string member in state.Animations)
            if (!available.Contains(member)) findings.Add($"State '{state.Name}' names animation '{member}', which {Missing(member)}.");
        foreach (var entry in h.Animations)
            if (entry.ReturnName.Length > 0 && !available.Contains(entry.ReturnName) && available.Contains(entry.Name))
                findings.Add($"Animation '{entry.Name}' returns to '{entry.ReturnName}', which {Missing(entry.ReturnName)}.");
        images = imageList.ToArray(); sounds = soundList.ToArray();
        Unavailable = unavailable.AsReadOnly(); Findings = findings.AsReadOnly(); LoadedAnimations = loaded.AsReadOnly();
        Conventions = Acs15Conversion.Describe(h);
        var retained = new List<RetainedBlock>();
        if (h.Tts != null) retained.Add(new("tts", 0, Acs15Conversion.TtsBlock(h.Tts)));
        if (h.Balloon != null) retained.Add(new("balloon", 0, Acs15Conversion.BalloonBlock(h.Balloon)));
        Character = new(h.Version.Major, h.Version.Minor, h.Id, h.Width, h.Height, h.TransparentIndex, h.Style, 0,
            [new LocalizedName(Acs15Conversion.DefaultLanguage, h.Name, h.Description, h.ExtraDescription)], h.Palette.ToArray(),
            h.States.ToDictionary(s => s.Name, s => s.Animations.ToArray(), StringComparer.Ordinal), animations.ToArray(),
            images.Select(_ => new Asset(new Locator(0, 0), 0)).ToArray(), sounds.Select(_ => new Asset(new Locator(0, 0), 0)).ToArray(), [], [])
        { RetainedBlocks = retained.ToArray() };
    }

    public static Acs15Document Open(string path, DecodeLimits? limits = null, Acs15StreamBudget? budget = null, CancellationToken cancellation = default)
    {
        using var stream = System.IO.File.OpenRead(path);
        return new(ReadBounded(stream), Path.GetFullPath(path), limits ?? new(), budget ?? new(), cancellation);
    }
    /// <summary>Opens from bytes in memory (copied). <paramref name="sourceName"/> only labels diagnostics.</summary>
    public static Acs15Document Open(ReadOnlySpan<byte> bytes, string sourceName, DecodeLimits? limits = null, Acs15StreamBudget? budget = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(sourceName);
        if (bytes.Length > AcsReader.MaxFileBytes) throw new AcsFormatException("limit", "File exceeds 256 MiB policy.");
        return new(bytes.ToArray(), sourceName, limits ?? new(), budget ?? new(), cancellation);
    }
    /// <summary>Opens by reading <paramref name="stream"/> to its end (bounded by the 256 MiB file policy). The stream is not closed.</summary>
    public static Acs15Document Open(Stream stream, string sourceName, DecodeLimits? limits = null, Acs15StreamBudget? budget = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(stream); ArgumentNullException.ThrowIfNull(sourceName);
        return new(ReadBounded(stream), sourceName, limits ?? new(), budget ?? new(), cancellation);
    }
    internal static byte[] ReadBounded(Stream stream)
    {
        if (stream.CanSeek)
        {
            if (stream.Length - stream.Position > AcsReader.MaxFileBytes) throw new AcsFormatException("limit", "File exceeds 256 MiB policy.");
            byte[] bytes = new byte[(int)(stream.Length - stream.Position)]; stream.ReadExactly(bytes); return bytes;
        }
        using var copy = new MemoryStream(); var buffer = new byte[81920]; int read;
        while ((read = stream.Read(buffer)) > 0)
        {
            if (copy.Length + read > AcsReader.MaxFileBytes) throw new AcsFormatException("limit", "File exceeds 256 MiB policy.");
            copy.Write(buffer, 0, read);
        }
        return copy.ToArray();
    }

    /// <summary>The raw legacy file (container, header).</summary>
    public Acs15File File => file;
    public Acs15Header Header => file.Header;
    /// <summary>Layout of each legacy animation (by <c>char.acf</c> list index); null for an unavailable one.</summary>
    public IReadOnlyList<Acs15AnimationLayout?> Layouts => layouts;
    /// <summary>Animations whose stream could not be loaded, with the reason. They are not part of <see cref="Character"/>.</summary>
    public IReadOnlyList<Acs15AnimationError> Unavailable { get; }
    /// <summary>Legacy list index of each animation of <see cref="Character"/>.</summary>
    public IReadOnlyList<int> LoadedAnimations { get; }
    /// <summary>Origin of each runtime image index.</summary>
    public IReadOnlyList<Acs15ImageOrigin> ImageOrigins => images;
    /// <summary>Origin of each runtime sound index.</summary>
    public IReadOnlyList<Acs15SoundOrigin> SoundOrigins => sounds;
    /// <summary>The conversion conventions applied (<see cref="Acs15Conversion.Describe"/>).</summary>
    public IReadOnlyList<string> Conventions { get; }
    /// <summary>Observations about this file: checksum discrepancies, non-zero unknown fields, empty mouth records, unlisted streams,
    /// states and returns that name missing or unavailable animations.</summary>
    public IReadOnlyList<string> Findings { get; }
    /// <summary>True when at least one animation is unavailable.</summary>
    public bool IsPartial => Unavailable.Count > 0;

    public Character Character { get; }
    public DecodeLimits Limits => limits;
    public string Source { get; }
    public ReadOnlyMemory<uint> DecodePalette => palette;
    public byte DecodeTransparentIndex => transparent;
    public Acs15StreamBudget StreamBudget => budget;

    public Acs15StreamStatistics Statistics { get { lock (gate) return new(openDecompressions, decompressions, hits, evictions, cachedBytes, cache.Count); } }

    /// <summary>The decoded payload of a legacy animation stream (from the bounded cache, expanded again when evicted). Read-only by contract.</summary>
    public ReadOnlyMemory<byte> DecodedStream(int legacyAnimation)
    {
        if ((uint)legacyAnimation >= (uint)layouts.Length || layouts[legacyAnimation] == null) throw new AcsFormatException("animation-index", "Missing or unavailable legacy animation.");
        CachedStream entry;
        lock (gate)
        {
            if (cache.TryGetValue(legacyAnimation, out var node)) { hits++; lru.Remove(node); lru.AddFirst(node); entry = node.Value; }
            else
            {
                entry = new(legacyAnimation);
                entry.Data = new(() => { var c = Acs15Reader.LoadAnimation(file, legacyAnimation); return c.Decoded; }, LazyThreadSafetyMode.ExecutionAndPublication);
                cache.Add(legacyAnimation, lru.AddFirst(entry));
            }
        }
        bool created = !entry.Data!.IsValueCreated;
        byte[] data = entry.Data.Value;
        lock (gate)
        {
            if (created && entry.Bytes == 0) { decompressions++; entry.Bytes = data.Length; cachedBytes += data.Length; }
            // Evict least recently used streams beyond the budget (the stream just used stays, even when it alone exceeds the budget).
            while (cachedBytes > budget.DecodedStreamBytes && lru.Last is { } last && !ReferenceEquals(last.Value, entry))
            {
                lru.RemoveLast(); cache.Remove(last.Value.Animation); cachedBytes -= last.Value.Bytes; evictions++;
            }
        }
        return data;
    }

    /// <summary>Loads the full content (layout and decoded payload) of a legacy animation, bypassing the cache (for import).</summary>
    public Acs15AnimationContent LoadAnimation(int legacyAnimation, CancellationToken cancellation = default) => Acs15Reader.LoadAnimation(file, legacyAnimation, cancellation);

    /// <summary>Drops every cached decoded stream.</summary>
    public void ClearStreamCache() { lock (gate) { cache.Clear(); lru.Clear(); cachedBytes = 0; } }

    public IndexedImage DecodeIndexedImage(uint index, ISet<string>? warnings = null)
    {
        if (index >= images.Length) throw new AcsFormatException("image-index", "Missing image reference.");
        var o = images[index];
        if (o.Width < 1 || o.Height < 1 || o.Width > limits.MaxDimension || o.Height > limits.MaxDimension || (long)o.Width * o.Height * 4 > limits.MaxBitmapBytes)
            throw new AcsFormatException("image-limit", $"Dimensions {o.Width}x{o.Height} exceed decode policy or are empty.");
        var data = DecodedStream(o.LegacyAnimation).Span.Slice(o.PixelOffset, o.PixelLength);
        AcsDocument.ValidateIndexed(data, o.Width, o.Height, palette, transparent, limits);
        if (o.RegionLength > 0) warnings?.Add(RegionWarning);
        return IndexedImage.Adopt(o.Width, o.Height, data.ToArray());
    }
    public RgbaBitmap DecodeImage(uint index, ISet<string>? warnings = null)
    {
        var image = DecodeIndexedImage(index, warnings);
        return AcsDocument.DecodeIndexed(image.Indices, image.Width, image.Height, palette, transparent, limits);
    }
    /// <summary>The stored legacy region (uncompressed RGNDATA) of a frame image; empty for a mouth bitmap.</summary>
    public byte[] ReadRegion(uint index)
    {
        if (index >= images.Length) throw new AcsFormatException("image-index", "Missing image reference.");
        var o = images[index];
        return o.RegionLength == 0 ? [] : DecodedStream(o.LegacyAnimation).Span.Slice(o.RegionOffset, o.RegionLength).ToArray();
    }
    /// <summary>The original sound bytes (byte-exact).</summary>
    public byte[] ReadSoundBytes(int index)
    {
        if ((uint)index >= (uint)sounds.Length) throw new ArgumentOutOfRangeException(nameof(index));
        var o = sounds[index];
        return DecodedStream(o.LegacyAnimation).Span.Slice(o.DataOffset, o.Length).ToArray();
    }
    public WaveAudio ReadSound(int index) => WaveAudio.Read(ReadSoundBytes(index));

    /// <summary>Same warning text as the ACS 2.x decoder: stored regions are not applied by the preview.</summary>
    internal const string RegionWarning = "Auxiliary image regions/masks are not applied; preview uses palette color-key transparency only (fidelity unverified).";
}
