using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterRuntime.Pack;

/// <summary>The result of <c>CharacterPack.Open</c>: the pack, or the first error in the order of CharacterPack.md §10 (§15).</summary>
public sealed class PackOpenResult
{
    internal PackOpenResult(CharacterPack? pack, IReadOnlyList<PackDiagnostic> diagnostics)
    {
        Pack = pack; Diagnostics = diagnostics;
        Error = diagnostics.FirstOrDefault(d => d.IsError);
        Warnings = diagnostics.Where(d => !d.IsError).ToArray();
    }
    /// <summary>The opened package, or null when <see cref="Error"/> is set.</summary>
    public CharacterPack? Pack { get; }
    public bool Succeeded => Pack != null;
    /// <summary>The first error (open stops at it), or null.</summary>
    public PackDiagnostic? Error { get; }
    /// <summary>Warnings of opening (<c>unknown-member</c>, and under the newer-minor rule <c>undeclared-entry</c> and
    /// <c>unsupported-media-type</c>, §14).</summary>
    public IReadOnlyList<PackDiagnostic> Warnings { get; }
    /// <summary>Everything opening found: for an archive that passed §10.1, every manifest diagnostic (validation reports them all);
    /// otherwise the one structural error.</summary>
    public IReadOnlyList<PackDiagnostic> Diagnostics { get; }

    /// <summary>Validates at <paramref name="level"/> (§12.1). A package that could not be opened is <c>invalid</c> with the diagnostics
    /// opening found.</summary>
    public PackValidationReport Validate(PackValidationLevel level, IPackScriptChecker? scriptChecker = null, IReadOnlyList<string>? interfaceDescriptions = null)
        => Pack != null ? Pack.Validate(level, scriptChecker, interfaceDescriptions) : PackValidationReport.Create(Diagnostics, uncheckedParts: false);
}

/// <summary>The result of <see cref="CharacterPack.OpenCharacter"/>.</summary>
public sealed record PackCharacterResult
{
    internal PackCharacterResult(PackCharacterEntry? entry, ICharacterSource? source, CharacterFormat format, PackDiagnostic? error)
    { Entry = entry; Source = source; Format = format; Error = error; }
    public PackCharacterEntry? Entry { get; }
    public ICharacterSource? Source { get; }
    public CharacterFormat Format { get; }
    public PackDiagnostic? Error { get; }
    public bool Succeeded => Source != null;
}

/// <summary>The result of <see cref="CharacterPack.ReadScript"/>: the verified script of the selected language variant.</summary>
public sealed record PackScriptResult
{
    internal PackScriptResult(PackScriptEntry? entry, string? language, string? text, ReadOnlyMemory<byte> bytes, PackDiagnostic? error)
    { Entry = entry; Language = language; Text = text; Bytes = bytes; Error = error; }
    public PackScriptEntry? Entry { get; }
    /// <summary>The variant's language, or null for the language-neutral variant.</summary>
    public string? Language { get; }
    /// <summary>The bytes decoded as UTF-8 without a leading BOM (invalid sequences replaced by U+FFFD; the parser checks the encoding on
    /// <see cref="Bytes"/>).</summary>
    public string? Text { get; }
    public ReadOnlyMemory<byte> Bytes { get; }
    public PackDiagnostic? Error { get; }
    public bool Succeeded => Error == null;
}

/// <summary>The result of <see cref="CharacterPack.ReadResource"/>: the verified bytes of the selected language variant.</summary>
public sealed record PackResourceResult
{
    internal PackResourceResult(PackResourceEntry? entry, string? type, string? language, ReadOnlyMemory<byte> bytes, PackDiagnostic? error)
    { Entry = entry; Type = type; Language = language; Bytes = bytes; Error = error; }
    public PackResourceEntry? Entry { get; }
    public string? Type { get; }
    public string? Language { get; }
    public ReadOnlyMemory<byte> Bytes { get; }
    public PackDiagnostic? Error { get; }
    public bool Succeeded => Error == null;
}

/// <summary>The result of a validation (§12.1).</summary>
public enum PackValidationResult
{
    /// <summary>No error and everything was checked.</summary>
    Valid,
    /// <summary>At least one error.</summary>
    Invalid,
    /// <summary>No error, but some part could not be checked (scripts without a usable checker, host members without interfaces).</summary>
    ValidUnchecked,
}

/// <summary>A validation report: the result and at most <see cref="MaxDiagnostics"/> diagnostics (§15).</summary>
public sealed record PackValidationReport
{
    internal PackValidationReport(PackValidationResult result, IReadOnlyList<PackDiagnostic> diagnostics, int totalDiagnostics)
    { Result = result; Diagnostics = diagnostics; TotalDiagnostics = totalDiagnostics; }
    public PackValidationResult Result { get; }
    public IReadOnlyList<PackDiagnostic> Diagnostics { get; }
    /// <summary>The number of diagnostics found, including those beyond <see cref="MaxDiagnostics"/>.</summary>
    public int TotalDiagnostics { get; }
    public const int MaxDiagnostics = 1000;
    /// <summary>True when more diagnostics were found than the report lists.</summary>
    public bool IsTruncated => TotalDiagnostics > Diagnostics.Count;

    internal static PackValidationReport Create(IReadOnlyList<PackDiagnostic> found, bool uncheckedParts)
    {
        var result = found.Any(d => d.IsError) ? PackValidationResult.Invalid
            : uncheckedParts || found.Any(d => d.Code == PackCodes.ScriptUnchecked) ? PackValidationResult.ValidUnchecked : PackValidationResult.Valid;
        return new PackValidationReport(result, found.Take(MaxDiagnostics).ToArray(), found.Count);
    }
}
