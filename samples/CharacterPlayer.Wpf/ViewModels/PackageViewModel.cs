using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CharacterPlayer.Wpf.Models;
using CharacterRuntime.Pack;
using CharacterRuntime.ScriptPack;

namespace CharacterPlayer.Wpf.ViewModels;

/// <summary>
/// The open Package (one per player session): its manifest summary, characters, scripts, resources and languages, the open-time diagnostics,
/// deep validation on request, and the Resource language. Everything comes from <see cref="CharacterPack"/>; the sample never unzips or
/// parses a manifest. Opening another package replaces this one; closing first Ends a script instance that runs from the package.
/// </summary>
public sealed class PackageViewModel : ObservableObject
{
    public const string PackageDefault = "Package default";
    readonly MainViewModel main;
    CharacterPack? pack;
    string? filePath, openError;
    string validation = "", language = PackageDefault;
    PackValidationLevel level = PackValidationLevel.Deep;
    bool validating;

    public PackageViewModel(MainViewModel main)
    {
        this.main = main;
        ValidateCommand = new(() => _ = ValidateAsync(), () => pack != null && !validating);
        CloseCommand = new(Close, () => pack != null || openError != null);
        LoadCharacterCommand = new(p => { if (p is PackageCharacterRow row) main.LoadPackageCharacter(row.Id); }, p => pack != null && p is PackageCharacterRow);
        OpenScriptCommand = new(p => { if (p is PackageScriptRow row) OpenScript(row); }, p => pack != null && p is PackageScriptRow);
    }

    public CharacterPack? Pack => pack;
    public bool IsOpen => pack != null;
    public string? FilePath => filePath;
    /// <summary>Why the last package could not be opened (no pack then), or null.</summary>
    public string? OpenError { get => openError; private set { if (Set(ref openError, value)) Raise(nameof(HasOpenError)); } }
    public bool HasOpenError => openError != null;
    public string Name => pack?.Manifest.Name.Resolve(Languages) ?? "";
    public string Id => pack?.Manifest.Id ?? "";
    public string Version => pack?.Manifest.Version ?? "";
    public string FormatVersion => pack is { } p ? $"{p.Manifest.FormatVersion.Major}.{p.Manifest.FormatVersion.Minor}" : "";
    public string Description => pack?.Manifest.Description?.Resolve(Languages) ?? "";
    public string LanguageList => pack == null ? "" : string.Join(", ", pack.Manifest.Languages);
    public ObservableCollection<PackageCharacterRow> Characters { get; } = [];
    public ObservableCollection<PackageScriptRow> Scripts { get; } = [];
    public ObservableCollection<PackageResourceRow> Resources { get; } = [];
    public ObservableCollection<PackageDiagnosticRow> Diagnostics { get; } = [];
    public ObservableCollection<string> ResourceLanguages { get; } = [PackageDefault];
    /// <summary>"Package default" or one of the manifest languages: the preference list given to <c>ReadScript</c>/<c>LoadScript</c> (the
    /// SDK applies the fallback of CharacterPack.md §9).</summary>
    public string ResourceLanguage
    {
        get => language;
        set { if (Set(ref language, value ?? PackageDefault)) { Raise(nameof(Name)); Raise(nameof(Description)); main.Script.OnResourceLanguageChanged(); } }
    }
    /// <summary>The language preference list of <see cref="ResourceLanguage"/> (null: the package's own languages).</summary>
    public IReadOnlyList<string>? Languages => language == PackageDefault ? null : [language];
    public IReadOnlyList<PackValidationLevel> Levels { get; } = [PackValidationLevel.Structure, PackValidationLevel.Content, PackValidationLevel.Deep];
    public PackValidationLevel Level { get => level; set => Set(ref level, value); }
    /// <summary>The validation result ("Structure checked on open", "Valid (Deep)", …).</summary>
    public string Validation { get => validation; private set => Set(ref validation, value); }
    public bool IsValidating { get => validating; private set { if (Set(ref validating, value)) RelayCommand.Refresh(); } }

    public RelayCommand ValidateCommand { get; }
    public RelayCommand CloseCommand { get; }
    public RelayCommand LoadCharacterCommand { get; }
    public RelayCommand OpenScriptCommand { get; }
    /// <summary>Raised after an open attempt (valid or invalid package): the window shows the Package tab.</summary>
    public event EventHandler? Opened;

    /// <summary>Opens a package file, replacing the open package. Open does structure-level checks only; problems are diagnostics.</summary>
    public bool Open(string path)
    {
        PackOpenResult opened;
        try { opened = CharacterPack.Open(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Close();
            OpenError = $"Cannot open {Path.GetFileName(path)}: {ex.Message}";
            main.Status = OpenError;
            return false;
        }
        return Accept(opened, Path.GetFullPath(path));
    }

    bool Accept(PackOpenResult opened, string path)
    {
        Close();
        filePath = path;
        foreach (var w in opened.Warnings) Diagnostics.Add(PackageDiagnosticRow.Of("open", w));
        if (opened.Pack is not { } p)
        {
            if (opened.Error is { } error) Diagnostics.Add(PackageDiagnosticRow.Of("open", error));
            OpenError = $"Invalid package {Path.GetFileName(path)}: {opened.Error?.Code} — {opened.Error?.Message}";
            main.Status = OpenError; main.Note(null, OpenError, EventCategory.Error);
            RaiseAll(); Opened?.Invoke(this, EventArgs.Empty);
            return false;
        }
        pack = p; OpenError = null;
        foreach (string l in p.Manifest.Languages) ResourceLanguages.Add(l);
        foreach (var c in p.Characters) Characters.Add(new(c.Id, c.Name?.Resolve() ?? c.Id, string.Join(", ", c.Languages)));
        foreach (var s in p.Scripts)
            Scripts.Add(new(s.Id, s.Title?.Resolve() ?? "", s.Language ?? "neutral", string.Join(", ", s.Entries),
                string.Join(", ", s.HostCharacters.Select(h => "host character " + h).Concat(s.HostObjects.Select(o => $"host object {o.Name} ({o.Interface})"))), s));
        foreach (var r in p.Resources) Resources.Add(new(r.Id, r.Type, r.Language ?? "neutral", r.Size.ToString("N0", CultureInfo.InvariantCulture) + " B"));
        Validation = opened.Warnings.Count == 0 ? "Structure checked on open" : $"Structure checked on open: {opened.Warnings.Count} warning(s)";
        main.Note(null, $"Opened package {p.Manifest.Id} {p.Manifest.Version} ({p.Characters.Count} characters, {p.Scripts.Count} scripts, {p.Resources.Count} resources).");
        main.Status = $"Package {Name}: {p.Characters.Count} character(s), {p.Scripts.Count} script(s).";
        RaiseAll(); Opened?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Validates at <see cref="Level"/> with the CharacterScript checker (off the UI thread; a pack is safe to use from several threads).</summary>
    public async Task ValidateAsync()
    {
        if (pack is not { } p || validating) return;
        IsValidating = true; Validation = $"Validating ({level})…";
        var chosen = level;
        try
        {
            var report = await Task.Run(() => p.Validate(chosen, new ScriptPackChecker()));
            if (!ReferenceEquals(p, pack)) return;          // closed or replaced meanwhile
            foreach (var row in Diagnostics.Where(d => d.From == "validation").ToArray()) Diagnostics.Remove(row);
            foreach (var d in report.Diagnostics) Diagnostics.Add(PackageDiagnosticRow.Of("validation", d));
            Validation = $"{report.Result} ({chosen}){(report.IsTruncated ? $", {report.TotalDiagnostics} diagnostics (list truncated)" : report.Diagnostics.Count > 0 ? $", {report.Diagnostics.Count} diagnostic(s)" : "")}";
        }
        catch (ObjectDisposedException) { Validation = "Closed during validation"; }
        finally { IsValidating = false; }
    }

    /// <summary>A problem of one entry (character or script): the package stays usable.</summary>
    public void ReportEntry(PackDiagnostic error)
    {
        Diagnostics.Add(PackageDiagnosticRow.Of("entry", error));
        main.Status = $"Package entry unavailable: {error}"; main.Note(null, main.Status, EventCategory.Error);
    }

    void OpenScript(PackageScriptRow row)
    {
        if (pack == null) return;
        // A variant in a language: read with that language first and make it the Resource language, so Run uses the same variant.
        if (row.Entry.Language is { } l && ResourceLanguages.Contains(l)) { language = l; Raise(nameof(ResourceLanguage)); Raise(nameof(Name)); Raise(nameof(Description)); }
        main.Script.OpenFromPackage(pack, row.Id);
    }

    /// <summary>Closes the package: a script instance created from it is Ended first (it reads resources lazily through the package).
    /// Characters already loaded from it stay (they own their bytes).</summary>
    public void Close()
    {
        if (pack is { } p)
        {
            main.Script.ReleasePackage(p);
            p.Close();
            main.Note(null, $"Closed package {p.Manifest.Id}.");
        }
        pack = null; filePath = null; OpenError = null; language = PackageDefault;
        Characters.Clear(); Scripts.Clear(); Resources.Clear(); Diagnostics.Clear(); Validation = "";
        while (ResourceLanguages.Count > 1) ResourceLanguages.RemoveAt(1);
        RaiseAll();
    }

    void RaiseAll()
    {
        foreach (string p in new[] { nameof(Pack), nameof(IsOpen), nameof(FilePath), nameof(Name), nameof(Id), nameof(Version), nameof(FormatVersion), nameof(Description), nameof(LanguageList), nameof(ResourceLanguage) }) Raise(p);
        RelayCommand.Refresh();
    }
}
