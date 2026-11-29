using CharacterRuntime.Acs;

namespace CharacterRuntime.Core;

/// <summary>
/// The narrow character input of the runtime: playback metadata plus on-demand composed frames, sounds and mouth frames. Implemented by
/// <see cref="AcsCharacterSource"/> for a compiled ACS and <see cref="Acs15CharacterSource"/> for ACS 1.5; an editor can implement it
/// for an editable (possibly unsaved) project, so the same runtime plays it without compiling a temporary ACS.
/// </summary>
/// <remarks>Runtime playback and previews read pixels through <see cref="Content"/> and <see cref="CharacterResources"/> (one decoded
/// image at a time, frames composed on demand, byte-bounded caches). <see cref="DecodeAnimation"/> and <see cref="DecodeMouthFrame"/> are
/// the explicit bulk operations (exports, comparisons, fixtures); each implementation keeps its own bulk limits and diagnostics
/// there (the ACS path honours <see cref="DecodeLimits"/>).</remarks>
public interface ICharacterSource
{
    /// <summary>Playback metadata in the ACS record model (animations, frames, branches, exits, returns, states, sounds, mouth records).</summary>
    Character Character { get; }
    /// <summary>Where the character came from (a file path or a caller-supplied name); used in diagnostics only.</summary>
    string Source { get; }
    /// <summary>The current immutable content revision: metadata, palette and images as one snapshot. A source whose content changes
    /// (an edited project) publishes a NEW object; an object is never mutated, so caches keyed by it can never show stale pixels.</summary>
    CharacterContent Content { get; }
    /// <summary>Explicit bulk operation: every frame of one animation composed to canvas-sized RGBA (hold frames repeat the previous
    /// composed frame).</summary>
    DecodedAnimation DecodeAnimation(int index, CancellationToken cancellation = default);
    /// <summary>Sound <paramref name="index"/> as playable data (<see cref="WaveAudio.PlayableFormat"/>: PCM, or ADPCM/G.711/float decoded to 16-bit PCM, or the MPEG Layer-3 stream).</summary>
    WaveAudio ReadSound(int index);
    /// <summary>One frame with one mouth overlay applied (explicit single-frame decode with the path's warnings).</summary>
    MouthFrame DecodeMouthFrame(int animation, int frame, MouthShape shape, CancellationToken cancellation = default);
    /// <summary>Animations the source names but cannot provide (for example damaged ACS 1.5 streams), by name, with the reason. Requests
    /// for them fail with that reason instead of "unknown animation"; they are never redirected. Empty for ACS 2.x and projects.</summary>
    IReadOnlyDictionary<string, string> UnavailableAnimations => NoUnavailableAnimations;
    internal static readonly IReadOnlyDictionary<string, string> NoUnavailableAnimations = new Dictionary<string, string>();
}

/// <summary>
/// One immutable revision of a character's drawable content: the playback metadata, the palette and color key, the canvas and the
/// per-image decoder. <see cref="CharacterResources"/> composes frames from it; it never caches anything itself.
/// </summary>
/// <remarks>Identity: an instance is one revision. Implementations must not change what any member returns after construction (an
/// edited project creates a new instance). All members are safe to call from several threads.</remarks>
public abstract class CharacterContent
{
    protected CharacterContent(Character character, long revision, ReadOnlyMemory<uint> palette, byte transparentIndex, int maxBitmapBytes)
    {
        Character = character ?? throw new ArgumentNullException(nameof(character));
        if (palette.Length > 256) throw new ArgumentException("Palette has more than 256 entries.", nameof(palette));
        Revision = revision; Palette = palette; TransparentIndex = transparentIndex; MaxBitmapBytes = maxBitmapBytes;
    }
    /// <summary>Playback metadata of this revision (read-only by contract).</summary>
    public Character Character { get; }
    /// <summary>Source-defined revision number (diagnostics; identity is the object itself).</summary>
    public long Revision { get; }
    public int Width => Character.Width;
    public int Height => Character.Height;
    /// <summary>The palette pixels are composed with (0x00RRGGBB).</summary>
    public ReadOnlyMemory<uint> Palette { get; }
    public byte TransparentIndex { get; }
    /// <summary>Largest composed canvas this source allows (the canvas policy of its composition path).</summary>
    public int MaxBitmapBytes { get; }
    /// <summary>Image <paramref name="image"/> as palette indices, or null when this source's rule says it cannot be decoded (it and the
    /// layers in front of it are then not drawn). Throws for failures that are not an undecodable image (for example a missing image).</summary>
    public abstract IndexedImage? ReadImage(uint image);
    /// <summary>Checks one animation exactly as the source's bulk <see cref="ICharacterSource.DecodeAnimation"/> would refuse it (same
    /// exceptions and messages) and returns the same preview warnings, without composing frames and without the bulk whole-animation byte
    /// limits. <paramref name="decoded"/>, when given, receives images decoded on the way.</summary>
    public abstract IReadOnlyList<string> CheckAnimation(int animation, Action<uint, IndexedImage>? decoded, CancellationToken cancellation);
    /// <summary>The mouth record <paramref name="frame"/> shows for <paramref name="shape"/>, with the source's own refusals.</summary>
    public abstract MouthOverlayRecord SelectMouth(int animation, int frame, MouthShape shape);
    /// <summary>True when <paramref name="previous"/> draws every image index with exactly the same pixels, palette, color key and canvas
    /// policy as this revision (only metadata such as durations, layer lists or branches differ). Composed frames are a function of
    /// (image pixels, palette, key, canvas, layer list), so caches of the previous revision stay valid. The default is false (every new
    /// revision invalidates); a source overrides it only where it can prove the equality, never by hashing pixels.</summary>
    public virtual bool DrawsLike(CharacterContent previous) => false;
}

/// <summary>A compiled ACS as a runtime character source (opened from a path, bytes or a stream through <see cref="AcsDocument"/>).</summary>
public sealed class AcsCharacterSource : ICharacterSource
{
    public AcsCharacterSource(AcsDocument document)
    {
        Document = document ?? throw new ArgumentNullException(nameof(document));
        Content = new AcsContent(document);
    }
    public AcsDocument Document { get; }
    public Character Character => Document.Character;
    public string Source => Document.Source;
    /// <summary>An ACS never changes: one content revision for the document's lifetime.</summary>
    public CharacterContent Content { get; }
    public DecodedAnimation DecodeAnimation(int index, CancellationToken cancellation = default) => Document.DecodeAnimation(index, cancellation);
    public WaveAudio ReadSound(int index) => Document.ReadSound(index);
    public MouthFrame DecodeMouthFrame(int animation, int frame, MouthShape shape, CancellationToken cancellation = default)
    { cancellation.ThrowIfCancellationRequested(); return Document.DecodeMouthFrame(animation, frame, shape, cancellation); }

    sealed class AcsContent(AcsDocument document) : CharacterContent(document.Character, 0, document.DecodePalette, document.DecodeTransparentIndex, document.Limits.MaxBitmapBytes)
    {
        public override IndexedImage? ReadImage(uint image)
        {
            try { return document.DecodeIndexedImage(image); }
            catch (AcsFormatException ex) when (ex.IsUndecodableImage) { return null; }
        }
        public override IReadOnlyList<string> CheckAnimation(int animation, Action<uint, IndexedImage>? decoded, CancellationToken cancellation)
            => document.CheckAnimation(animation, decoded, cancellation);
        public override MouthOverlayRecord SelectMouth(int animation, int frame, MouthShape shape) => document.SelectMouthRecord(animation, frame, shape);
    }
}

/// <summary>An ACS 1.5 character as a runtime character source (<see cref="Acs15Document"/>): played directly through the same scheduler,
/// composition, resources and audio as ACS 2.x, without compiling it. Damaged animations are reported through
/// <see cref="UnavailableAnimations"/>.</summary>
public sealed class Acs15CharacterSource : ICharacterSource
{
    public Acs15CharacterSource(Acs15Document document)
    {
        Document = document ?? throw new ArgumentNullException(nameof(document));
        Content = new LegacyContent(document);
        UnavailableAnimations = document.Unavailable.ToDictionary(u => u.Name, u => $"Animation '{u.Name}' is unavailable: stream {u.StreamName} is damaged ({u.Category}: {u.Message})", StringComparer.OrdinalIgnoreCase);
    }
    public Acs15Document Document { get; }
    public Character Character => Document.Character;
    public string Source => Document.Source;
    /// <summary>A legacy file never changes: one content revision for the document's lifetime.</summary>
    public CharacterContent Content { get; }
    public IReadOnlyDictionary<string, string> UnavailableAnimations { get; }
    public DecodedAnimation DecodeAnimation(int index, CancellationToken cancellation = default) => Document.DecodeAnimation(index, cancellation);
    public WaveAudio ReadSound(int index) => Document.ReadSound(index);
    public MouthFrame DecodeMouthFrame(int animation, int frame, MouthShape shape, CancellationToken cancellation = default)
    { cancellation.ThrowIfCancellationRequested(); return Document.DecodeMouthFrame(animation, frame, shape, cancellation); }

    sealed class LegacyContent(Acs15Document document) : CharacterContent(document.Character, 0, document.DecodePalette, document.DecodeTransparentIndex, document.Limits.MaxBitmapBytes)
    {
        public override IndexedImage? ReadImage(uint image)
        {
            try { return document.DecodeIndexedImage(image); }
            catch (AcsFormatException ex) when (ex.IsUndecodableImage) { return null; }
        }
        public override IReadOnlyList<string> CheckAnimation(int animation, Action<uint, IndexedImage>? decoded, CancellationToken cancellation)
            => document.CheckAnimation(animation, decoded, cancellation);
        public override MouthOverlayRecord SelectMouth(int animation, int frame, MouthShape shape) => document.SelectMouthRecord(animation, frame, shape);
    }
}

/// <summary>The character file formats CharacterRuntime reads.</summary>
public enum CharacterFormat { Unknown, Acs2, Acs15 }

/// <summary>Opens a character file of either supported format from a path, bytes or a stream and returns the matching runtime source:
/// <see cref="AcsCharacterSource"/> for ACS 2.x (unchanged behavior of <see cref="AcsDocument"/>) and <see cref="Acs15CharacterSource"/>
/// for ACS 1.5 compound files. Detection uses only the leading signature bytes.</summary>
public static class CharacterFile
{
    /// <summary>The format suggested by the first bytes: the ACS 2.x signature C3 AB CD AB, or the compound-file signature of ACS 1.5
    /// (an unrelated OLE document is recognized only when it is opened: it has no ACS 1.5 header stream).</summary>
    public static CharacterFormat Detect(ReadOnlySpan<byte> head)
    {
        if (Acs15Reader.IsCandidate(head)) return CharacterFormat.Acs15;
        if (AcsReader.HasSignature(head)) return CharacterFormat.Acs2;
        return CharacterFormat.Unknown;
    }
    public static ICharacterSource Open(string path, DecodeLimits? limits = null, Acs15StreamBudget? legacy = null)
    {
        Span<byte> head = stackalloc byte[8]; int read;
        using (var stream = File.OpenRead(path)) read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        return Detect(head[..read]) == CharacterFormat.Acs15 ? new Acs15CharacterSource(Acs15Document.Open(path, limits, legacy))
            : new AcsCharacterSource(AcsDocument.Open(path, limits));
    }
    public static ICharacterSource Open(ReadOnlySpan<byte> bytes, string sourceName, DecodeLimits? limits = null, Acs15StreamBudget? legacy = null)
        => Detect(bytes) == CharacterFormat.Acs15 ? new Acs15CharacterSource(Acs15Document.Open(bytes, sourceName, limits, legacy))
            : new AcsCharacterSource(AcsDocument.Open(bytes, sourceName, limits));
    /// <summary>Reads <paramref name="stream"/> to its end (bounded by the 256 MiB policy) and opens it. The stream is not closed.</summary>
    public static ICharacterSource Open(Stream stream, string sourceName, DecodeLimits? limits = null, Acs15StreamBudget? legacy = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var copy = new MemoryStream();
        var buffer = new byte[81920]; int read;
        while ((read = stream.Read(buffer)) > 0)
        {
            if (copy.Length + read > AcsReader.MaxFileBytes) throw new AcsFormatException("limit", "File exceeds 256 MiB policy.");
            copy.Write(buffer, 0, read);
        }
        return Open(copy.GetBuffer().AsSpan(0, (int)copy.Length), sourceName, limits, legacy);
    }
}
