using System.Collections.ObjectModel;
using CharacterPlayer.Wpf.Services;

namespace CharacterPlayer.Wpf.ViewModels;

/// <summary>The Code panel: the C# of the operation just performed (with its current parameters) and the example library (compiled
/// <c>Examples/ApiExamples.cs</c>). Nothing here executes code.</summary>
public sealed class CodeViewModel : ObservableObject
{
    CodeExample? selected;
    string generated = "// Perform an action: the C# it corresponds to appears here.";
    public CodeViewModel()
    {
        foreach (var e in CodeExamples.Library) Library.Add(e);
        selected = Library.FirstOrDefault();
    }
    public ObservableCollection<CodeExample> Library { get; } = [];
    public CodeExample? Selected { get => selected; set => Set(ref selected, value); }
    public string Generated { get => generated; private set => Set(ref generated, value); }
    public void Show(string code) { if (code.Length > 0) Generated = code; }
    /// <summary>A C# variable name for a character ("genie", "merlin2").</summary>
    public string Variable(CharacterViewModel vm)
    {
        string name = new string(vm.DisplayName.Where(char.IsLetterOrDigit).ToArray());
        if (name.Length == 0 || char.IsDigit(name[0])) name = "agent" + name;
        return char.ToLowerInvariant(name[0]) + name[1..];
    }
}
