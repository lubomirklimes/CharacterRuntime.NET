using CharacterRuntime.Pack;
using CharacterRuntime.ScriptPack;

namespace CharacterPlayer.Blazor.Services;

/// <summary>One diagnostic row of the Package view (open, validation or a single entry).</summary>
public sealed record PackageDiagnosticRow(string Source, PackDiagnostic Diagnostic)
{
    public string Position => Diagnostic.Line > 0 ? $"{Diagnostic.Line}:{Diagnostic.Column}" : "";
}

/// <summary>
/// The player's one active Package: opened from bytes with <see cref="CharacterPack.Open(byte[], PackOptions?)"/> (structure level,
/// what opening checks), validated on request, its characters loaded on request and its scripts read into the Script panel. Nothing is
/// unzipped or parsed here; the SDK reports every problem. Opening another package replaces this one; closing first ends a script
/// instance that runs from the package (it reads resources lazily through the package) — <see cref="PlayerRuntime"/> wires that.
/// </summary>
public sealed class PackageSession
{
    readonly List<PackageDiagnosticRow> entryDiagnostics = [];

    /// <summary>The file name of the opened (or refused) package.</summary>
    public string? FileName { get; private set; }
    public long Bytes { get; private set; }
    /// <summary>The open result: the pack, or the error that refused it (with warnings).</summary>
    public PackOpenResult? Opened { get; private set; }
    public CharacterPack? Pack => Opened?.Pack;
    /// <summary>The latest explicit validation, or null.</summary>
    public PackValidationReport? Report { get; private set; }
    public PackValidationLevel? ReportLevel { get; private set; }
    /// <summary>The Resource language: null = "Package default" (the package's languages), else that language first (CP §9 by the SDK).</summary>
    public string? Language { get; set; }
    public IReadOnlyList<string>? Languages => Language == null ? null : [Language];
    /// <summary>Called before the current pack is closed or replaced (the runtime ends the script instance that depends on it).</summary>
    public Action<CharacterPack, string>? Closing { get; set; }

    /// <summary>Open-time diagnostics (Error and Warnings), validation diagnostics and per-entry errors, in that order.</summary>
    public IEnumerable<PackageDiagnosticRow> Diagnostics =>
        (Opened?.Diagnostics ?? []).Select(d => new PackageDiagnosticRow("open", d))
        .Concat((Report?.Diagnostics ?? []).Select(d => new PackageDiagnosticRow($"validate ({ReportLevel})", d)))
        .Concat(entryDiagnostics);

    /// <summary>"Valid", "Invalid", "Valid (unchecked parts)", "Opened (structure)", "Refused" or "No package".</summary>
    public string Status => Opened == null ? "No package" : Pack == null ? "Refused" : Report?.Result switch
    {
        PackValidationResult.Valid => $"Valid ({ReportLevel})",
        PackValidationResult.Invalid => $"Invalid ({ReportLevel})",
        PackValidationResult.ValidUnchecked => $"Valid, unchecked parts ({ReportLevel})",
        _ => "Opened (structure checked)",
    };

    /// <summary>The package name for the language selection (CP §9 by the SDK).</summary>
    public string Name => Pack?.Manifest.Name.Resolve(Languages) ?? FileName ?? "";

    /// <summary>Opens a package from its bytes (the previous one is closed first). Returns the open result.</summary>
    public PackOpenResult Open(byte[] bytes, string fileName)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        Close("replaced by " + fileName);
        FileName = fileName; Bytes = bytes.LongLength; Language = null;
        Opened = CharacterPack.Open(bytes);
        return Opened;
    }

    /// <summary>Validates the open package (<see cref="PackValidationLevel.Deep"/> checks the scripts with the CharacterScript checker).</summary>
    public PackValidationReport? Validate(PackValidationLevel level = PackValidationLevel.Deep)
    {
        if (Pack is not { } pack) return null;
        Report = pack.Validate(level, new ScriptPackChecker());
        ReportLevel = level;
        return Report;
    }

    /// <summary><c>pack.OpenCharacter(id)</c>; an error is kept as that entry's diagnostic (the package stays usable).</summary>
    public PackCharacterResult? OpenCharacter(string id)
    {
        if (Pack is not { } pack) return null;
        var result = pack.OpenCharacter(id);
        Note($"character {id}", result.Error);
        return result;
    }

    /// <summary><c>pack.ReadScript(id, languages)</c>; an error is kept as that entry's diagnostic.</summary>
    public PackScriptResult? ReadScript(string id)
    {
        if (Pack is not { } pack) return null;
        var result = pack.ReadScript(id, Languages);
        Note($"script {id}", result.Error);
        return result;
    }

    void Note(string source, PackDiagnostic? error)
    {
        entryDiagnostics.RemoveAll(r => r.Source == source);
        if (error != null) entryDiagnostics.Add(new(source, error));
    }

    /// <summary>Closes the package (characters already loaded keep their bytes; a dependent script instance is ended first).</summary>
    public void Close(string reason = "closed")
    {
        if (Pack is { } pack) { Closing?.Invoke(pack, reason); pack.Close(); }
        Opened = null; Report = null; ReportLevel = null; FileName = null; Bytes = 0; Language = null;
        entryDiagnostics.Clear();
    }
}
