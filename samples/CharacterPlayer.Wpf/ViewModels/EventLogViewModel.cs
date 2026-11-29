using System.Collections.ObjectModel;
using CharacterPlayer.Wpf.Models;
using CharacterPlayer.Wpf.Services;

namespace CharacterPlayer.Wpf.ViewModels;

/// <summary>A category checkbox of the event log.</summary>
public sealed class CategoryFilter(EventCategory category, bool shown, Action changed) : ObservableObject
{
    bool shown = shown;
    public EventCategory Category { get; } = category;
    public string Label => Category == EventCategory.SpeechDetail ? "Words/mouth" : Category.ToString();
    public bool Shown { get => shown; set { if (Set(ref shown, value)) changed(); } }
}

/// <summary>
/// The bounded event log: keeps the newest <see cref="Kept"/> rows of every character and shows the newest <see cref="Displayed"/> rows that
/// pass the character and category filters. Pausing the log stops display updates only (the runtime keeps running, rows keep being kept).
/// </summary>
public sealed class EventLogViewModel : ObservableObject
{
    readonly List<EventRow> rows = [];
    string characterFilter = AllCharacters;
    bool paused, follow = true;
    public const string AllCharacters = "All characters";

    public EventLogViewModel(int kept = 20_000, int displayed = 2_000, bool frames = false, bool sounds = false, bool speechDetail = false)
    {
        Kept = kept; Displayed = displayed;
        foreach (var c in Enum.GetValues<EventCategory>())
            Categories.Add(new(c, c switch { EventCategory.Frame => frames, EventCategory.Sound => sounds, EventCategory.SpeechDetail or EventCategory.Balloon => speechDetail, _ => true }, Rebuild));
        CharacterNames.Add(AllCharacters);
    }
    public int Kept { get; }
    public int Displayed { get; }
    public ObservableCollection<EventRow> Shown { get; } = [];
    public IReadOnlyList<EventRow> All => rows;
    public ObservableCollection<CategoryFilter> Categories { get; } = [];
    public ObservableCollection<string> CharacterNames { get; } = [];
    public string CharacterFilter { get => characterFilter; set { if (Set(ref characterFilter, value ?? AllCharacters)) Rebuild(); } }
    /// <summary>Stops display updates (not the runtime); resuming shows what was kept meanwhile.</summary>
    public bool Paused { get => paused; set { if (Set(ref paused, value) && !value) Rebuild(); } }
    public bool Follow { get => follow; set => Set(ref follow, value); }
    public bool IsShown(EventCategory c) => Categories.First(x => x.Category == c).Shown;
    public void SetShown(EventCategory c, bool shown) => Categories.First(x => x.Category == c).Shown = shown;
    /// <summary>Raised after rows were appended to <see cref="Shown"/> (the view scrolls to the end when following).</summary>
    public event EventHandler? Appended;

    bool Passes(EventRow r) => (characterFilter == AllCharacters || r.Character == characterFilter) && IsShown(r.Category);

    public void Add(EventRow row) => AddRange([row]);
    public void AddRange(IReadOnlyList<EventRow> batch)
    {
        if (batch.Count == 0) return;
        rows.AddRange(batch);
        if (rows.Count > Kept) rows.RemoveRange(0, rows.Count - Kept);
        if (paused) return;
        bool any = false;
        foreach (var r in batch) if (Passes(r)) { Shown.Add(r); any = true; }
        while (Shown.Count > Displayed) Shown.RemoveAt(0);
        if (any) Appended?.Invoke(this, EventArgs.Empty);
    }
    public void Rebuild()
    {
        Shown.Clear();
        foreach (var r in rows.Where(Passes).TakeLast(Displayed)) Shown.Add(r);
        Appended?.Invoke(this, EventArgs.Empty);
    }
    public void Clear() { rows.Clear(); Shown.Clear(); }
    public void AddCharacter(string name) { if (!CharacterNames.Contains(name)) CharacterNames.Add(name); }
    public void RemoveCharacter(string name) { if (CharacterFilter == name) CharacterFilter = AllCharacters; CharacterNames.Remove(name); }

    /// <summary>The shown rows (or all kept rows) as text.</summary>
    public string Text(bool all = false) => string.Join(Environment.NewLine, (all ? rows : (IEnumerable<EventRow>)Shown).Select(r => r.ToString()));
    /// <summary>Writes the kept rows that pass the filters (or all) as JSON Lines.</summary>
    public void Export(string path, bool all = false) => TraceExport.Write(path, all ? rows : rows.Where(Passes));
}
