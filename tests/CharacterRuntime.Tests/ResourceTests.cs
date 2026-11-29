using System.Security.Cryptography;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Tests.Baseline;
using Xunit;

namespace CharacterRuntime.Tests;

/// <summary>Lazy indexed images, per-frame composition, content-keyed byte-bounded caches, invalidation and presentation.</summary>
public sealed class ResourceTests
{
    static AcsCharacterSource Open(byte[]? bytes = null, DecodeLimits? limits = null) => new(AcsDocument.Open(bytes ?? SyntheticAcs.Character(), "Baseline.acs", limits));
    static string H(RgbaBitmap b) => Convert.ToHexString(SHA256.HashData(b.ToArray()))[..16];
    static int Index(ICharacterSource s, string name) => Array.FindIndex(s.Character.Animations, a => a.Name == name);
    const int Frame24x20 = 24 * 20 * 4;

    /// <summary>A source whose content revision can be replaced (stands for an edited project) and whose image reads can be held.</summary>
    sealed class SwitchableSource(AcsCharacterSource first) : ICharacterSource
    {
        public AcsCharacterSource Current = first;
        public CharacterContent? Override;
        public Character Character => Content.Character;
        public string Source => Current.Source;
        public CharacterContent Content => Override ?? Current.Content;
        public DecodedAnimation DecodeAnimation(int index, CancellationToken cancellation = default) => Current.DecodeAnimation(index, cancellation);
        public WaveAudio ReadSound(int index) => Current.ReadSound(index);
        public MouthFrame DecodeMouthFrame(int animation, int frame, MouthShape shape, CancellationToken cancellation = default) => Current.DecodeMouthFrame(animation, frame, shape, cancellation);
    }
    sealed class HeldContent(CharacterContent inner, ManualResetEventSlim gate, ManualResetEventSlim entered)
        : CharacterContent(inner.Character, inner.Revision + 1, inner.Palette, inner.TransparentIndex, inner.MaxBitmapBytes)
    {
        public override IndexedImage? ReadImage(uint image) { entered.Set(); gate.Wait(TimeSpan.FromSeconds(10)); return inner.ReadImage(image); }
        public override IReadOnlyList<string> CheckAnimation(int animation, Action<uint, IndexedImage>? decoded, CancellationToken cancellation) => inner.CheckAnimation(animation, decoded, cancellation);
        public override MouthOverlayRecord SelectMouth(int animation, int frame, MouthShape shape) => inner.SelectMouth(animation, frame, shape);
    }

    [Fact]
    public void LazyFramesArePixelIdenticalToTheBulkDecodeWithTheSameWarnings()
    {
        var source = Open(); using var resources = new CharacterResources(source);
        for (int a = 0; a < source.Character.Animations.Length; a++)
        {
            var bulk = source.DecodeAnimation(a); var lazy = resources.OpenAnimation(a);
            Assert.Equal(bulk.Name, lazy.Name); Assert.Equal(bulk.DurationsMs, lazy.DurationsMs); Assert.Equal(bulk.Warnings, lazy.Warnings);
            Assert.Equal(bulk.Frames.Select(H), lazy.Frames.Select(H));
        }
        // Undecodable layers keep their rule (image 2 and the layers in front of it are not drawn) and their warning.
        Assert.Contains(resources.CheckAnimation(Index(source, "Layers")), w => w.StartsWith("Image 2 cannot be decoded"));
    }

    [Fact]
    public void IndexedDecodeAcceptsAndRefusesExactlyLikeTheRgbaDecode()
    {
        uint[] palette = [0x112233, 0x445566, 0x778899];
        byte[] good = SyntheticAcs.Image(5, 3, [0, 1, 2, 1, 0, 2, 2, 1, 1, 0, 1, 2, 0, 0, 1], 0, compressed: true, region: true);
        byte[] outside = SyntheticAcs.Image(4, 2, [0, 1, 7, 1, 0, 2, 9, 1], 0, compressed: false, region: false);
        byte[][] records = [good, outside, SyntheticAcs.UndecodableImage(), good[..5], [1, 0, 1, 1, 0, 9, 0, 0, 0, 0]];
        foreach (var record in records)
        {
            var bytes = SyntheticAcs.Build(8, 8, 0, palette, [], [new("A", 2, "", [new(1, [(0, 0, 0)])])], [record], [], Guid.Empty);
            var doc = AcsDocument.Open(bytes, "x.acs");
            string Outcome(Func<object> decode) { try { decode(); return "ok"; } catch (AcsFormatException ex) { return ex.Code + ": " + ex.Message; } }
            var rgbaWarnings = new HashSet<string>(); var indexedWarnings = new HashSet<string>();
            Assert.Equal(Outcome(() => doc.DecodeImage(0, rgbaWarnings)), Outcome(() => doc.DecodeIndexedImage(0, indexedWarnings)));
            Assert.Equal(rgbaWarnings, indexedWarnings);
        }
        var ok = AcsDocument.Open(SyntheticAcs.Build(8, 8, 0, palette, [], [new("A", 2, "", [new(1, [(0, 1, 2)])])], [good], [], Guid.Empty), "x.acs");
        var composed = Compositor.ComposeIndexedFrame(8, 8, [new IndexedLayer(ok.DecodeIndexedImage(0), 1, 2)], palette, 0);
        Assert.Equal(H(Compositor.ComposeFrame(8, 8, [new BitmapLayer(ok.DecodeImage(0), 1, 2)])), H(composed));
    }

    [Fact]
    public void CheckingAnAnimationRefusesWithTheBulkDecodeMessagesButWithoutItsByteLimits()
    {
        var limits = new DecodeLimits(MaxLayersPerFrame: 2);
        var source = Open(limits: limits); using var resources = new CharacterResources(source);
        int layers = Index(source, "Layers");
        var bulk = Assert.Throws<AcsFormatException>(() => source.DecodeAnimation(layers));
        var lazy = Assert.Throws<AcsFormatException>(() => resources.CheckAnimation(layers));
        Assert.Equal((bulk.Code, bulk.Message), (lazy.Code, lazy.Message));
        Assert.Same(lazy, Assert.Throws<AcsFormatException>(() => resources.CheckAnimation(layers))); // memoized refusal
        // An image beyond the decode policy is a hard error with the layer/frame context of the bulk decode.
        var large = SyntheticAcs.Build(8, 8, 0, [0x112233, 0x445566], [], [new("A", 2, "", [new(1, [(0, 0, 0)]), new(1, [(0, 0, 0), (1, 1, 1)])])],
            [SyntheticAcs.Image(2, 2, [1, 1, 1, 1], 0, false, false), SyntheticAcs.Image(12, 2, Enumerable.Repeat((byte)1, 24).ToArray(), 0, false, false)], [], Guid.Empty);
        var m = Open(large, new DecodeLimits(MaxDimension: 10)); using var mr = new CharacterResources(m);
        var b2 = Assert.Throws<AcsFormatException>(() => m.DecodeAnimation(0)); var l2 = Assert.Throws<AcsFormatException>(() => mr.CheckAnimation(0));
        Assert.Equal((b2.Code, b2.Message), (l2.Code, l2.Message));
        // The bulk whole-animation byte limit refuses; the lazy path accepts and composes the same pixels.
        var tight = Open(limits: new DecodeLimits(MaxAnimationBytes: 2 * Frame24x20)); using var tr = new CharacterResources(tight);
        Assert.Equal("animation-limit", Assert.Throws<AcsFormatException>(() => tight.DecodeAnimation(layers)).Code);
        Assert.Equal(Open().DecodeAnimation(layers).Frames.Select(H), tr.OpenAnimation(layers).Frames.Select(H));
    }

    [Fact]
    public void IdenticalLayerSetsShareOneBitmapAcrossAnimationsAndImagesAreDecodedOnce()
    {
        var source = Open(); using var resources = new CharacterResources(source);
        int looping = Index(source, "Looping"), sounds = Index(source, "Sounds"), hold = Index(source, "Hold");
        // Looping[0], Sounds[0] and Hold[4] all draw image 0 at (0,0).
        var a = resources.ComposeFrame(looping, 0); var b = resources.ComposeFrame(sounds, 0); var c = resources.ComposeFrame(hold, 4);
        Assert.Same(a, b); Assert.Same(a, c);
        Assert.Equal(resources.FrameKey(looping, 0), resources.FrameKey(hold, 4));
        var stats = resources.Statistics;
        Assert.Equal(1, stats.Compositions); Assert.Equal(2, stats.Frames.Hits); Assert.Equal(1, stats.ImageDecodes);
        // Different offsets are different content.
        Assert.NotEqual(resources.FrameKey(sounds, 0), resources.FrameKey(sounds, 3));
        Assert.NotEqual(H(resources.ComposeFrame(sounds, 0)), H(resources.ComposeFrame(sounds, 3)));
        Assert.Equal(1, resources.Statistics.ImageDecodes); // image 0 is reused from the image cache
        // Checking warms the image cache: composing a checked animation decodes nothing new.
        int layers = Index(source, "Layers"); resources.CheckAnimation(layers); long decodes = resources.Statistics.ImageDecodes;
        for (int f = 0; f < source.Character.Animations[layers].Frames.Length; f++) resources.ComposeFrame(layers, f);
        Assert.Equal(decodes + 1, resources.Statistics.ImageDecodes); // + the undecodable image 2, recorded once when first composed
        for (int f = 0; f < source.Character.Animations[layers].Frames.Length; f++) resources.ComposeFrame(layers, f);
        Assert.Equal(decodes + 1, resources.Statistics.ImageDecodes);
    }

    [Fact]
    public void MouthFramesHaveTheirOwnIdentity()
    {
        var source = Open(); using var resources = new CharacterResources(source); int rest = Index(source, "Rest");
        var plain = resources.FrameKey(rest, 0);
        var keys = Enum.GetValues<MouthShape>().Select(s => resources.MouthKey(rest, 0, s)).ToArray();
        Assert.All(keys, k => Assert.NotEqual(plain, k));
        Assert.Equal(keys.Length, keys.Distinct().Count());
        foreach (var shape in Enum.GetValues<MouthShape>())
            Assert.Equal(H(source.DecodeMouthFrame(rest, 0, shape).Bitmap), H(resources.ComposeMouthFrame(rest, 0, shape)));
        // Replace Body (frame 1, shape 0) and the refusal wording of the ACS path are unchanged.
        Assert.True(resources.MouthKey(rest, 1, (MouthShape)0).ReplaceBody);
        Assert.Equal(Assert.Throws<NotSupportedException>(() => source.DecodeMouthFrame(rest, 2, (MouthShape)0)).Message,
            Assert.Throws<NotSupportedException>(() => resources.ComposeMouthFrame(rest, 2, (MouthShape)0)).Message);
        Assert.Equal(H(resources.ComposeFrame(rest, 0)), H(source.DecodeAnimation(rest).Frames[0])); // the plain frame is not affected
    }

    [Fact]
    public void HoldFramesAreResolvedByIndexAndNeverCachedUnderTheImageLessKey()
    {
        var source = Open(); using var resources = new CharacterResources(source); int hold = Index(source, "Hold");
        // Hold: frame 0 image-less (first), 1 drawn, 2 and 3 image-less, 4 drawn.
        Assert.Equal(new[] { 0, 1, 1, 1, 4 }, Enumerable.Range(0, 5).Select(f => resources.SequentialSource(hold, f)));
        var sequential = resources.OpenAnimation(hold).Frames;
        Assert.Same(sequential[1], sequential[2]); // the preview repeats frame 1
        // The image-less frame itself composes to a blank canvas (context-free), not to the held image.
        var blank = resources.ComposeFrame(hold, 2);
        Assert.True(blank.Pixels.ToArray().All(b => b == 0)); Assert.NotEqual(H(sequential[2]), H(blank));
        Assert.Equal(resources.FrameKey(hold, 0), resources.FrameKey(hold, 2));
    }

    [Fact]
    public void CacheRetentionIsBoundedByBytesAndEvictionKeepsFramesInUseValid()
    {
        var source = Open(); using var resources = new CharacterResources(source, new ResourceBudget(ImageCacheBytes: 64, FrameCacheBytes: 2 * Frame24x20));
        int layers = Index(source, "Layers"); var first = resources.ComposeFrame(layers, 0); string before = H(first);
        for (int f = 2; f < 6; f++) resources.ComposeFrame(layers, f);
        var stats = resources.Statistics;
        Assert.True(stats.Frames.Bytes <= 2 * Frame24x20); Assert.Equal(2, stats.Frames.Entries); Assert.True(stats.Frames.Evictions >= 2);
        Assert.True(stats.Frames.PeakBytes <= stats.Frames.BudgetBytes); Assert.True(stats.Images.Bytes <= 64);
        Assert.Equal(before, H(first)); // an evicted frame still held by a presenter is unchanged
        Assert.NotSame(first, resources.ComposeFrame(layers, 0)); Assert.Equal(before, H(resources.ComposeFrame(layers, 0))); // recomposed identically
        // An entry larger than the whole budget is used once and never stored.
        using var tiny = new CharacterResources(source, new ResourceBudget(FrameCacheBytes: 100));
        Assert.Equal(before, H(tiny.ComposeFrame(layers, 0)));
        Assert.Equal((0L, 0, 1L), (tiny.Statistics.Frames.Bytes, tiny.Statistics.Frames.Entries, tiny.Statistics.Frames.Bypassed));
    }

    [Fact]
    public void ANewContentRevisionInvalidatesEverythingIncludingThePalette()
    {
        var recolored = SyntheticAcs.Character().ToArray();
        var original = Open(); var source = new SwitchableSource(original); using var resources = new CharacterResources(source);
        int layers = Index(original, "Layers"); var key = resources.FrameKey(layers, 0); var before = resources.ComposeFrame(layers, 0);
        // Another revision whose palette differs (a palette edit): same layer set, different pixels.
        var palette = original.Character.Palette.ToArray(); palette[1] = 0x00ABCDEF;
        var edited = new AcsCharacterSource(AcsDocument.Open(SyntheticAcsPalette(palette), "Edited.acs"));
        source.Current = edited;
        var after = resources.ComposeFrame(layers, 0);
        Assert.NotEqual(H(before), H(after)); Assert.Equal(H(edited.DecodeAnimation(layers).Frames[0]), H(after));
        Assert.NotEqual(key, resources.FrameKey(layers, 0)); Assert.True(resources.Statistics.Generations >= 2);
        Assert.Equal(1, resources.Statistics.Frames.Entries); // the old revision's entries were dropped
        // Explicit invalidation also starts a new generation.
        long g = resources.Generation; resources.Invalidate(); Assert.Equal(g + 1, resources.Generation); Assert.Equal(0, resources.Statistics.Frames.Entries);
    }
    static byte[] SyntheticAcsPalette(uint[] palette)
    {
        // Rebuild the synthetic character with another palette by patching the palette table in its header (same layout as SyntheticAcs.Build).
        var bytes = SyntheticAcs.Character(); var doc = AcsDocument.Open(bytes, "x.acs");
        var old = doc.Character.Palette; int at = -1;
        for (int i = 0; i + old.Length * 4 <= bytes.Length && at < 0; i++)
            if (Enumerable.Range(0, old.Length).All(k => BitConverter.ToUInt32(bytes, i + k * 4) == old[k])) at = i;
        Assert.True(at > 0);
        for (int k = 0; k < palette.Length; k++) BitConverter.TryWriteBytes(bytes.AsSpan(at + k * 4), palette[k]);
        return bytes;
    }

    [Fact]
    public async Task WorkFromAnEarlierRevisionIsNeverPublished()
    {
        var original = Open(); var source = new SwitchableSource(original); using var resources = new CharacterResources(source);
        using var gate = new ManualResetEventSlim(false); using var entered = new ManualResetEventSlim(false);
        source.Override = new HeldContent(original.Content, gate, entered);
        int layers = Index(original, "Layers");
        var pending = Task.Run(() => resources.ComposeFrame(layers, 0));
        Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
        source.Override = null; _ = resources.Current(); // the source moved to another revision while the old work is running
        gate.Set(); var stale = await pending;
        Assert.Equal(H(original.DecodeAnimation(layers).Frames[0]), H(stale)); // the caller still gets its revision's pixels
        var stats = resources.Statistics;
        Assert.True(stats.StalePublishesDiscarded >= 1); Assert.Equal(0, stats.Frames.Entries); Assert.Equal(0, stats.Images.Entries);
    }

    [Fact]
    public void CancellationStopsWorkAndIsNotRemembered()
    {
        var source = Open(); using var resources = new CharacterResources(source); int layers = Index(source, "Layers");
        Assert.ThrowsAny<OperationCanceledException>(() => resources.ComposeFrame(layers, 0, new CancellationToken(true)));
        Assert.ThrowsAny<OperationCanceledException>(() => resources.CheckAnimation(layers, new CancellationToken(true)));
        Assert.NotEmpty(resources.CheckAnimation(layers)); // a cancelled check is not memoized
        Assert.Equal(0, resources.Statistics.Frames.Entries);
    }

    [Fact]
    public async Task PresenterPreparesAheadAndCancelledPreparationIsDiscarded()
    {
        var source = Open(); using var resources = new CharacterResources(source);
        using var presenter = new FramePresenter<RgbaBitmap>(resources, b => b, new PresentationBudget(Lookahead: 3));
        int layers = Index(source, "Layers");
        presenter.Frame(layers, 0); presenter.Prefetch(layers, 2);
        await WaitIdle(presenter);
        Assert.True(presenter.TryGetFrame(layers, 2, out _) && presenter.TryGetFrame(layers, 3, out _) && presenter.TryGetFrame(layers, 4, out _));
        Assert.False(presenter.TryGetFrame(layers, 5, out _)); // bounded lookahead (3 frames)
        Assert.Equal(1, presenter.Statistics.SynchronousMisses); Assert.True(presenter.Statistics.Prefetched >= 3);
        presenter.Clear(); Assert.Equal(0, presenter.Statistics.Frames.Entries);
        presenter.Prefetch(layers, 0); presenter.CancelPrefetch(); int published = presenter.Statistics.Frames.Entries; await WaitIdle(presenter);
        Assert.Equal(published, presenter.Statistics.Frames.Entries); // nothing is published after the cancellation returned
    }
    static async Task WaitIdle<T>(FramePresenter<T> presenter) where T : class
    { for (int i = 0; i < 500 && presenter.IsPrefetching; i++) await Task.Delay(10); Assert.False(presenter.IsPrefetching); }

    [Fact]
    public void DisposalReleasesCachedResources()
    {
        var source = Open(); var resources = new CharacterResources(source); var presenter = new FramePresenter<RgbaBitmap>(resources, b => b);
        for (int a = 0; a < source.Character.Animations.Length; a++) presenter.Frame(a, 0);
        Assert.True(resources.Statistics.Frames.Bytes > 0 && presenter.Statistics.Frames.Bytes > 0);
        presenter.Dispose(); resources.Dispose();
        Assert.Equal(0, resources.Statistics.Frames.Bytes); Assert.Equal(0, resources.Statistics.Images.Bytes); Assert.Equal(0, presenter.Statistics.Frames.Bytes);
        Assert.Equal(H(source.DecodeAnimation(0).Frames[0]), H(resources.ComposeFrame(0, 0))); // still usable, nothing cached
        Assert.Equal(0, resources.Statistics.Frames.Entries);
    }

    [Fact]
    public async Task ALongAnimationPlaysRepeatedlyWithinItsBudgetsAndTheSameTrace()
    {
        var source = Open(StressAcs.Build(64, 48, frames: 1200, distinct: 150));
        var budget = new ResourceBudget(ImageCacheBytes: 40 * 64 * 48, FrameCacheBytes: 24L * 64 * 48 * 4);
        using var audio = new AgentAudio(() => throw new InvalidOperationException(), false, () => source.Character);
        using var agent = Agent.Rgba(source, audio, resources: budget, presentation: new PresentationBudget(FrameBytes: 8L * 64 * 48 * 4, Lookahead: 0));
        var engine = AcsScheduler.Create(source.Character); var trace = new List<string>(); var expected = new List<string>();
        int shown = 0; string? hashAt777 = null;
        for (int round = 0; round < 3; round++)
        {
            double start = round * 20_000;
            Assert.True(await agent.PrepareFramesAsync(agent.RequiredAnimations(0), () => true, CancellationToken.None));
            agent.Request("Long", start); engine.Request("Long", start);
            for (double t = start; t < start + 19_000; t += 16)
            {
                foreach (var e in agent.Advance(t))
                {
                    trace.Add($"{e.TimeMs} {e.Kind} {e.AnimationIndex}/{e.FrameIndex} {e.Detail}");
                    if (agent.TryPresent(e, out var f) && f != null) { shown++; if (e.FrameIndex == 777) hashAt777 ??= H(f); else if (e.FrameIndex == 777) Assert.Equal(hashAt777, H(f)); }
                }
                engine.Update(t); expected.AddRange(engine.DrainEvents().Select(e => $"{e.TimeMs} {e.Kind} {e.AnimationIndex}/{e.FrameIndex} {e.Detail}"));
                var s = agent.Resources.Statistics;
                Assert.True(s.Frames.Bytes <= budget.FrameCacheBytes && s.Images.Bytes <= budget.ImageCacheBytes);
            }
        }
        Assert.Equal(expected, trace);
        var stats = agent.Resources.Statistics;
        Assert.True(shown > 500); Assert.True(stats.Frames.Evictions > 0 && stats.Images.Evictions > 0); Assert.True(stats.Frames.Hits > 0);
        Assert.True(stats.Frames.PeakBytes <= budget.FrameCacheBytes); Assert.True(agent.Presenter.Statistics.Frames.PeakBytes <= 8L * 64 * 48 * 4);
        // The lazy frames equal the bulk decode wherever it is allowed.
        var bulk = source.DecodeAnimation(0); using var check = new CharacterResources(source);
        Assert.Equal(bulk.Frames.Select(H), check.OpenAnimation(0).Frames.Select(H));
        foreach (var shape in Enum.GetValues<MouthShape>()) Assert.Equal(H(source.DecodeMouthFrame(0, 0, shape).Bitmap), H(check.ComposeMouthFrame(0, 0, shape)));
    }
}
