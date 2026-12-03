using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterRuntime.Pack;

/// <summary>
/// An opened CharacterPack package (CharacterPack.md §12): the verified archive structure and manifest, with lazy, verified reads of its
/// characters, scripts and resources.
/// </summary>
/// <remarks>
/// <para>Opening reads the end record, the central directory, the local headers and data descriptors, and inflates the manifest only
/// (§10.1, §10.3); nothing else is inflated or decoded until it is requested. Nothing is ever written to a file system.</para>
/// <para>Every entry read inflates with bounds on both sides and verifies size, CRC-32, SHA-256 and the content check of its media type
/// (§10.2). A failed read makes only that entry unavailable; the package stays usable. Problems in the package are values
/// (<see cref="PackDiagnostic"/>); only misuse (a null argument, a read after <see cref="Close"/>) and failures of the input itself (a
/// package file that cannot be opened or read, a stream that fails) throw.</para>
/// <para>A pack is immutable and safe to use from several threads. <see cref="Close"/> releases the input; characters, scripts and
/// resources already returned stay valid (they own their bytes).</para>
/// </remarks>
public sealed class CharacterPack : IDisposable
{
    readonly PackInput input;
    readonly ZipDirectory directory;
    readonly PackOptions options;
    readonly IReadOnlyList<PackResourceEntry> unavailableResources;
    readonly IReadOnlyList<ZipEntry> undeclaredEntries;
    long inflatedEntries;
    volatile bool closed;

    CharacterPack(PackInput input, ZipDirectory directory, PackOptions options, PackManifest manifest, string digest, IReadOnlyList<PackDiagnostic> warnings,
        IReadOnlyList<PackResourceEntry> unavailableResources, IReadOnlyList<ZipEntry> undeclaredEntries)
    {
        this.input = input; this.directory = directory; this.options = options; Manifest = manifest; Digest = digest; Warnings = warnings;
        this.unavailableResources = unavailableResources; this.undeclaredEntries = undeclaredEntries;
    }

    /// <summary>The parsed manifest.</summary>
    public PackManifest Manifest { get; }
    /// <summary>The package digest (§11.2): SHA-256 of the manifest's canonical serialization (Conformance.md §3.2), lowercase hex.</summary>
    public string Digest { get; }
    /// <summary>Warnings found by opening (§14).</summary>
    public IReadOnlyList<PackDiagnostic> Warnings { get; }
    public IReadOnlyList<PackCharacterEntry> Characters => Manifest.Characters;
    public IReadOnlyList<PackScriptEntry> Scripts => Manifest.Scripts;
    public IReadOnlyList<PackResourceEntry> Resources => Manifest.Resources;
    internal PackOptions Options => options;
    internal ZipDirectory Directory => directory;
    internal IReadOnlyList<PackResourceEntry> UnavailableResources => unavailableResources;
    internal IReadOnlyList<ZipEntry> UndeclaredEntries => undeclaredEntries;
    /// <summary>Number of entries inflated so far (the manifest included); lets tests prove lazy loading.</summary>
    internal long InflatedEntries => Interlocked.Read(ref inflatedEntries);

    /// <summary>Opens a package file. The file stays open (read-only) until <see cref="Close"/>.</summary>
    /// <remarks>Problems in the package are diagnostics in the result; a file that cannot be opened throws the file system's exception
    /// (for example <see cref="FileNotFoundException"/>, <see cref="DirectoryNotFoundException"/>, <see cref="UnauthorizedAccessException"/>
    /// or another <see cref="IOException"/>), as <see cref="File.OpenHandle"/> does.</remarks>
    public static PackOpenResult Open(string path, PackOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        options ??= PackOptions.Default;
        options.Limits.Validate();
        return Open(PackInput.FileInput.Open(path), options);
    }

    /// <summary>Opens a package held in memory. The memory is not copied: the caller must not change it while the pack is open.</summary>
    public static PackOpenResult Open(ReadOnlyMemory<byte> bytes, PackOptions? options = null)
    {
        options ??= PackOptions.Default;
        options.Limits.Validate();
        return Open(PackInput.FromMemory(bytes), options);
    }

    /// <summary>Opens a package held in an array (not copied; see <see cref="Open(ReadOnlyMemory{byte}, PackOptions?)"/>).</summary>
    public static PackOpenResult Open(byte[] bytes, PackOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return Open(bytes.AsMemory(), options);
    }

    /// <summary>Opens a package from a stream. A seekable stream is read with random access from its current position to its end; a
    /// non-seekable stream is buffered in memory up to the package size limit (<c>size-limit</c> beyond it). The stream is disposed with the
    /// pack (or at once when opening fails) unless <paramref name="leaveOpen"/>.</summary>
    public static PackOpenResult Open(Stream stream, PackOptions? options = null, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead) throw new ArgumentException("The stream is not readable.", nameof(stream));
        options ??= PackOptions.Default;
        options.Limits.Validate();
        if (stream.CanSeek) return Open(new PackInput.StreamInput(stream, leaveOpen), options);
        var buffered = PackInput.BufferedInput.Read(stream, options.Limits.MaxPackageBytes, leaveOpen);
        if (buffered == null)
        {
            if (!leaveOpen) stream.Dispose();
            return new PackOpenResult(null, [PackDiagnostic.Create(PackCodes.SizeLimit, "", string.Create(CultureInfo.InvariantCulture, $"The stream holds more than the package limit of {options.Limits.MaxPackageBytes} bytes."))]);
        }
        return Open(buffered, options);
    }

    static PackOpenResult Open(PackInput input, PackOptions options)
    {
        bool success = false;
        try
        {
            var result = Load(input, options);
            success = result.Succeeded;
            return result;
        }
        finally { if (!success) input.Dispose(); }
    }

    static PackOpenResult Load(PackInput input, PackOptions options)
    {
        var limits = options.Limits;
        var directory = ZipReader.Read(input, limits, out var structureError);
        if (directory == null) return new PackOpenResult(null, [structureError!]);
        var manifestEntry = directory.Find(PackPaths.Manifest);
        if (manifestEntry == null)
            return new PackOpenResult(null, [PackDiagnostic.Create(PackCodes.MissingManifest, PackPaths.Manifest, "The archive has no characterpack.json at its root.")]);
        if (manifestEntry.UncompressedSize > limits.MaxManifestBytes)
            return new PackOpenResult(null, [PackDiagnostic.Create(PackCodes.ManifestSyntax, PackPaths.Manifest, string.Create(CultureInfo.InvariantCulture, $"The manifest's declared size {manifestEntry.UncompressedSize} exceeds {limits.MaxManifestBytes} bytes."))]);
        byte[]? manifestBytes = EntryInflater.Read(input, manifestEntry, out var readError);
        if (manifestBytes == null) return new PackOpenResult(null, [readError!]);
        JValue root;
        try { root = StrictJson.Parse(manifestBytes, limits.MaxJsonDepth); }
        catch (JsonSyntaxException ex) { return new PackOpenResult(null, [PackDiagnostic.Create(PackCodes.ManifestSyntax, PackPaths.Manifest, ex.Message)]); }
        var read = ManifestReader.Read(root, directory, limits);
        if (read.FirstError != null || read.Manifest == null) return new PackOpenResult(null, read.Diagnostics);
        var pack = new CharacterPack(input, directory, options, read.Manifest, CanonicalJson.Digest(root), read.Diagnostics,
            read.UnavailableResources, read.UndeclaredEntries) { inflatedEntries = 1 };
        return new PackOpenResult(pack, read.Diagnostics);
    }

    /// <summary>The variant of script <paramref name="id"/> that §9 selects for <paramref name="languages"/> (default: the package's
    /// languages), or null when no script has the id.</summary>
    public PackScriptEntry? SelectScript(string id, IReadOnlyList<string>? languages = null)
    {
        ArgumentNullException.ThrowIfNull(id);
        return Select(Scripts.Where(s => s.Id == id).ToArray(), s => s.Language, languages);
    }

    /// <summary>The variant of resource <paramref name="id"/> that §9 selects for <paramref name="languages"/>, or null.</summary>
    public PackResourceEntry? SelectResource(string id, IReadOnlyList<string>? languages = null)
    {
        ArgumentNullException.ThrowIfNull(id);
        return Select(Resources.Where(r => r.Id == id).ToArray(), r => r.Language, languages);
    }

    /// <summary>Language selection (§9): RFC 4647 lookup of each preferred tag in order; the language-neutral variant; the variant whose
    /// language comes first in the package's <c>languages</c>; otherwise none.</summary>
    T? Select<T>(T[] variants, Func<T, string?> language, IReadOnlyList<string>? languages) where T : class
    {
        if (variants.Length == 0) return null;
        var tags = variants.Select(v => language(v) ?? "").ToArray();
        foreach (string preferred in languages ?? Manifest.Languages)
        {
            if (preferred == null) continue;
            int k = LanguageTags.Lookup(preferred, tags);
            if (k >= 0) return variants[k];
        }
        var neutral = variants.FirstOrDefault(v => language(v) == null);
        if (neutral != null) return neutral;
        foreach (string packageLanguage in Manifest.Languages)
            foreach (var v in variants)
                if (LanguageTags.AreEqual(language(v), packageLanguage)) return v;
        return null;
    }

    /// <summary>Reads and verifies character <paramref name="id"/> (§10.2), then opens it with the existing ACS readers (ACS 2.x or ACS
    /// 1.5 by signature, §7). Errors: <c>unknown-id</c>, <c>decompression</c>, <c>integrity</c>, <c>character-invalid</c> (with the
    /// reader's code in <see cref="PackDiagnostic.Detail"/>), <c>character-mismatch</c> (the ACS GUID differs from <c>guid</c>).</summary>
    public PackCharacterResult OpenCharacter(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        ObjectDisposedException.ThrowIf(closed, this);
        var entry = Characters.FirstOrDefault(c => c.Id == id);
        if (entry == null) return new(null, null, CharacterFormat.Unknown, PackDiagnostic.Create(PackCodes.UnknownId, "", $"No character has the id \"{id}\"."));
        return OpenCharacterEntry(entry);
    }

    internal PackCharacterResult OpenCharacterEntry(PackCharacterEntry entry)
    {
        byte[]? bytes = ReadEntry(entry, null, out var error);
        if (bytes == null) return new(entry, null, CharacterFormat.Unknown, error);
        var format = CharacterFile.Detect(bytes);
        var (source, failure) = OpenSource(bytes, format, SourceName(entry));
        if (source == null) return new(entry, null, format, CharacterFailure(entry, failure!));
        if (entry.Guid != null && source.Character.Id.ToString("D") != entry.Guid)
            return new(entry, null, format, PackDiagnostic.Create(PackCodes.CharacterMismatch, entry.Path,
                $"The ACS GUID {source.Character.Id:D} differs from the manifest's guid {entry.Guid}."));
        return new(entry, source, format, null);
    }

    internal string SourceName(PackCharacterEntry entry) => Manifest.Id + "/" + entry.Id;

    internal static PackDiagnostic CharacterFailure(PackCharacterEntry entry, AcsFormatException failure)
        => PackDiagnostic.Create(PackCodes.CharacterInvalid, entry.Path, $"The ACS reader refuses the character ({failure.Code}): {failure.Message}", failure.Code);

    /// <summary>Opens a verified character with the existing readers. The readers face untrusted bytes: a refusal is their
    /// <see cref="AcsFormatException"/>; any other failure of theirs is reported with the code <c>malformed</c>.</summary>
    internal (ICharacterSource?, AcsFormatException?) OpenSource(byte[] bytes, CharacterFormat format, string name)
    {
        try
        {
            return format switch
            {
                CharacterFormat.Acs15 => (new Acs15CharacterSource(Acs15Document.Open(bytes, name, options.CharacterLimits)), null),
                CharacterFormat.Acs2 => (new AcsCharacterSource(AcsDocument.Open(bytes, name, options.CharacterLimits)), null),
                _ => (null, new AcsFormatException("signature", "The entry is neither an ACS 2.x file (C3 AB CD AB) nor an ACS 1.5 compound file.")),
            };
        }
        catch (AcsFormatException ex) { return (null, ex); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return (null, new AcsFormatException("malformed", ex.Message)); }
    }

    /// <summary>Reads and verifies the variant of script <paramref name="id"/> that §9 selects for <paramref name="languages"/>.
    /// Errors: <c>unknown-id</c>, <c>decompression</c>, <c>integrity</c>. Parsing is the CharacterScript module's job (§12).</summary>
    public PackScriptResult ReadScript(string id, IReadOnlyList<string>? languages = null)
    {
        ArgumentNullException.ThrowIfNull(id);
        ObjectDisposedException.ThrowIf(closed, this);
        var entry = SelectScript(id, languages);
        if (entry == null) return new(null, null, null, default, PackDiagnostic.Create(PackCodes.UnknownId, "", $"No script has the id \"{id}\"."));
        byte[]? bytes = ReadEntry(entry, null, out var error);
        if (bytes == null) return new(entry, entry.Language, null, default, error);
        return new(entry, entry.Language, DecodeText(bytes), bytes, null);
    }

    /// <summary>Reads and verifies the variant of resource <paramref name="id"/> that §9 selects for <paramref name="languages"/>,
    /// including the content check of its media type (§8). Errors: <c>unknown-id</c>, <c>unsupported-media-type</c> (a media type of a
    /// newer minor version, §14), <c>decompression</c>, <c>integrity</c>, <c>content-type-mismatch</c>.</summary>
    public PackResourceResult ReadResource(string id, IReadOnlyList<string>? languages = null)
    {
        ArgumentNullException.ThrowIfNull(id);
        ObjectDisposedException.ThrowIf(closed, this);
        var entry = SelectResource(id, languages);
        if (entry == null)
        {
            var unavailable = unavailableResources.FirstOrDefault(r => r.Id == id);
            return new(null, null, null, default, unavailable != null
                ? PackDiagnostic.Create(PackCodes.UnsupportedMediaType, unavailable.Pointer + "/type", $"Resource \"{id}\" has the media type \"{unavailable.Type}\", which this reader does not support.")
                : PackDiagnostic.Create(PackCodes.UnknownId, "", $"No resource has the id \"{id}\"."));
        }
        byte[]? bytes = ReadEntry(entry, entry.Type, out var error);
        return bytes == null ? new(entry, entry.Type, entry.Language, default, error) : new(entry, entry.Type, entry.Language, bytes, null);
    }

    /// <summary><c>script-unsupported</c> (§14) when the package requires a CharacterScript level above <paramref name="supported"/>,
    /// otherwise null: what the pack bridge reports, without parsing, when a host asks it to run a script it cannot run.</summary>
    public PackDiagnostic? CheckScriptSupport(PackVersion supported)
    {
        if (Manifest.RequiredScriptVersion is not { } required || required <= supported) return null;
        return PackDiagnostic.Create(PackCodes.ScriptUnsupported, "/requires/characterScript",
            $"The package requires CharacterScript {required}; the installed module supports {supported}.");
    }

    /// <summary>Validates the package at <paramref name="level"/> (§12.1) with an optional script checker (§12.2) and host interface
    /// descriptions (CharacterScript.md §10.2, JSON texts) passed through to it.</summary>
    public PackValidationReport Validate(PackValidationLevel level, IPackScriptChecker? scriptChecker = null, IReadOnlyList<string>? interfaceDescriptions = null)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        return new PackValidator(this, level, scriptChecker, interfaceDescriptions ?? []).Run();
    }

    /// <summary>Steps 1–4 of §10.2 for a declared entry: bounded inflation, size and CRC-32 (<c>decompression</c>), SHA-256
    /// (<c>integrity</c>), and the content check of <paramref name="mediaType"/> when given (<c>content-type-mismatch</c>).</summary>
    internal byte[]? ReadEntry(PackEntry entry, string? mediaType, out PackDiagnostic? error)
    {
        var zip = directory.Find(entry.Path) ?? throw new InvalidOperationException("A declared entry is missing from a verified archive.");
        byte[]? bytes = Inflate(zip, out error);
        if (bytes == null) return null;
        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != entry.Sha256)
        {
            error = PackDiagnostic.Create(PackCodes.Integrity, entry.Path, "The SHA-256 of the entry differs from the manifest's sha256.");
            return null;
        }
        if (mediaType != null && ManifestReader.MediaTypes.Contains(mediaType) && ContentChecks.Check(mediaType, bytes) is { } problem)
        {
            error = PackDiagnostic.Create(PackCodes.ContentTypeMismatch, entry.Path, $"The content is not {mediaType}: {problem}");
            return null;
        }
        return bytes;
    }

    /// <summary>Steps 1–2 of §10.2 for any archive entry.</summary>
    internal byte[]? Inflate(ZipEntry zip, out PackDiagnostic? error)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        Interlocked.Increment(ref inflatedEntries);
        return EntryInflater.Read(input, zip, out error);
    }

    internal static string DecodeText(byte[] bytes)
    {
        ReadOnlySpan<byte> span = bytes;
        if (span.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) span = span[3..];
        return Encoding.UTF8.GetString(span);
    }

    /// <summary>Releases the input (the file, the stream or the memory). Results already returned stay valid; later reads throw
    /// <see cref="ObjectDisposedException"/>; the manifest and metadata stay available.</summary>
    public void Close()
    {
        closed = true;
        input.Dispose();
    }

    public void Dispose() => Close();
}
