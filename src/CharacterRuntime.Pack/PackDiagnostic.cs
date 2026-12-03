namespace CharacterRuntime.Pack;

/// <summary>Severity of a <see cref="PackDiagnostic"/> (CharacterPack.md §15: fixed by the code).</summary>
public enum PackSeverity { Error, Warning }

/// <summary>One CharacterPack diagnostic (CharacterPack.md §15): a code, its fixed severity, the entry path or manifest JSON pointer it
/// concerns and a non-normative message.</summary>
/// <param name="Code">A code of <see cref="PackCodes"/>, or, for a CharacterScript warning passed through by validation, the
/// CharacterScript code.</param>
/// <param name="Path">An archive entry path (no leading <c>/</c>), a manifest JSON pointer (RFC 6901, <c>""</c> or starting with
/// <c>/</c>), or <c>""</c> for the archive as a whole.</param>
/// <param name="Detail">The code of the component that refused the content: the ACS reader's code for <c>character-invalid</c>, the
/// CharacterScript code for <c>script-invalid</c> and passed-through script warnings; otherwise null.</param>
/// <param name="Line">1-based line of a script diagnostic (CharacterScript.md §16.3), otherwise 0.</param>
/// <param name="Column">1-based column of a script diagnostic, otherwise 0.</param>
public sealed record PackDiagnostic(string Code, PackSeverity Severity, string Path, string Message, string? Detail = null, int Line = 0, int Column = 0)
{
    /// <summary>A diagnostic with the severity fixed by <paramref name="code"/> (CharacterPack.md §15).</summary>
    internal static PackDiagnostic Create(string code, string path, string message, string? detail = null, int line = 0, int column = 0)
        => new(code, PackCodes.SeverityOf(code), path, message, detail, line, column);
    public bool IsError => Severity == PackSeverity.Error;
    public override string ToString() => $"{Code} ({(IsError ? "error" : "warning")}) at '{Path}': {Message}";
}

/// <summary>The diagnostic codes of CharacterPack.md §15 and their fixed severities.</summary>
public static class PackCodes
{
    public const string ArchiveStructure = "archive-structure";
    public const string UnsupportedArchiveFeature = "unsupported-archive-feature";
    public const string EntryLimit = "entry-limit";
    public const string SizeLimit = "size-limit";
    public const string InvalidPath = "invalid-path";
    public const string InvalidEntry = "invalid-entry";
    public const string Symlink = "symlink";
    public const string DuplicateEntry = "duplicate-entry";
    public const string OverlappingEntries = "overlapping-entries";
    public const string Decompression = "decompression";
    public const string Integrity = "integrity";
    public const string MissingManifest = "missing-manifest";
    public const string ManifestSyntax = "manifest-syntax";
    public const string UnsupportedVersion = "unsupported-version";
    public const string ManifestInvalid = "manifest-invalid";
    public const string UnknownMember = "unknown-member";
    public const string DuplicateId = "duplicate-id";
    public const string DuplicatePath = "duplicate-path";
    public const string MissingEntry = "missing-entry";
    public const string SizeMismatch = "size-mismatch";
    public const string UndeclaredEntry = "undeclared-entry";
    public const string UnknownId = "unknown-id";
    public const string InvalidReference = "invalid-reference";
    public const string UnsupportedMediaType = "unsupported-media-type";
    public const string ContentTypeMismatch = "content-type-mismatch";
    public const string EmptyPackage = "empty-package";
    public const string CharacterInvalid = "character-invalid";
    public const string CharacterMismatch = "character-mismatch";
    public const string ScriptInvalid = "script-invalid";
    public const string ScriptReference = "script-reference";
    public const string ScriptEntries = "script-entries";
    public const string ScriptVersion = "script-version";
    public const string ScriptRequirements = "script-requirements";
    public const string ScriptVariantMismatch = "script-variant-mismatch";
    public const string ScriptUnsupported = "script-unsupported";
    public const string ScriptUnchecked = "script-unchecked";
    public const string PathCollision = "path-collision";
    public const string ReservedPath = "reserved-path";
    public const string AudioDurationMismatch = "audio-duration-mismatch";

    /// <summary>Every code of CharacterPack.md §15, in the order the section lists them.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        ArchiveStructure, UnsupportedArchiveFeature, EntryLimit, SizeLimit, InvalidPath, InvalidEntry, Symlink, DuplicateEntry,
        OverlappingEntries, Decompression, Integrity, MissingManifest, ManifestSyntax, UnsupportedVersion, ManifestInvalid, UnknownMember,
        DuplicateId, DuplicatePath, MissingEntry, SizeMismatch, UndeclaredEntry, UnknownId, InvalidReference, UnsupportedMediaType,
        ContentTypeMismatch, EmptyPackage, CharacterInvalid, CharacterMismatch, ScriptInvalid, ScriptReference, ScriptEntries,
        ScriptVersion, ScriptRequirements, ScriptVariantMismatch, ScriptUnsupported, ScriptUnchecked, PathCollision, ReservedPath,
        AudioDurationMismatch,
    ];

    /// <summary>The fixed severity of a code (§15): the warnings are <c>unknown-member</c>, <c>script-variant-mismatch</c>,
    /// <c>script-unchecked</c> and <c>audio-duration-mismatch</c>; every other pack code is an error. <c>undeclared-entry</c> and
    /// <c>unsupported-media-type</c> are warnings only under the newer-minor rule of §14 (see <see cref="Warning"/>). Codes that are not
    /// pack codes (passed-through CharacterScript warnings) are warnings.</summary>
    public static PackSeverity SeverityOf(string code) => code switch
    {
        UnknownMember or ScriptVariantMismatch or ScriptUnchecked or AudioDurationMismatch => PackSeverity.Warning,
        _ when All.Contains(code) => PackSeverity.Error,
        _ => PackSeverity.Warning,
    };

    /// <summary>A diagnostic of <paramref name="code"/> as a warning: the newer-minor forms of <c>undeclared-entry</c> and
    /// <c>unsupported-media-type</c> (CharacterPack.md §14).</summary>
    internal static PackDiagnostic Warning(string code, string path, string message) => new(code, PackSeverity.Warning, path, message);
}
