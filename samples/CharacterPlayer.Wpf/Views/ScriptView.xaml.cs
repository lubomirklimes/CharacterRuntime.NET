using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using CharacterPlayer.Wpf.Models;
using CharacterPlayer.Wpf.Services;
using CharacterPlayer.Wpf.ViewModels;
using CharacterRuntime.Script.Syntax;
using Microsoft.Win32;

namespace CharacterPlayer.Wpf.Views;

/// <summary>The Script tab: file dialogs, the New menu, the caret position, selecting a span the workspace asks for, following the event list.</summary>
public partial class ScriptView : UserControl
{
    ScriptViewModel? model;
    public ScriptView()
    {
        InitializeComponent();
        NewItem.Items.Add(Item(ScriptExamples.Template));
        NewItem.Items.Add(new Separator());
        foreach (var example in ScriptExamples.Bundled) NewItem.Items.Add(Item(example));
        DataContextChanged += (_, _) =>
        {
            if (model != null) { model.RevealRequested -= OnReveal; model.Events.CollectionChanged -= OnEvents; }
            model = (DataContext as MainViewModel)?.Script;
            if (model != null) { model.RevealRequested += OnReveal; model.Events.CollectionChanged += OnEvents; }
        };
    }
    MenuItem Item(ScriptExample example)
    {
        var item = new MenuItem { Header = example.Title };
        item.Click += (_, _) => model?.New(example);
        return item;
    }

    void OnOpen(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Scripts (*.charscript)|*.charscript|All files (*.*)|*.*", Title = "Open a script" };
        if (model?.FilePath is { } current) dialog.InitialDirectory = Path.GetDirectoryName(current);
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) model?.OpenFile(dialog.FileName);
    }
    void OnSave(object sender, RoutedEventArgs e)
    {
        if (model == null) return;
        string name = model.FilePath is { } path ? Path.GetFileName(path) : string.Concat(model.Title.Split(Path.GetInvalidFileNameChars())).Replace(" (package closed)", "") + ".charscript";
        var dialog = new SaveFileDialog { Filter = "Scripts (*.charscript)|*.charscript", FileName = name, Title = "Save the script" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) model.Save(dialog.FileName);
    }
    void OnDiagnostic(object sender, SelectionChangedEventArgs e) => model?.Reveal(DiagnosticList.SelectedItem as ScriptDiagnosticRow);
    void OnReveal(object? sender, SourceSpan span)
    {
        if (span.Start < 0 || span.End > Editor.Text.Length) return;
        Editor.Focus();
        Editor.Select(span.Start, Math.Max(0, span.Length));
        if (span.StartLine > 0) Editor.ScrollToLine(Math.Min(Editor.LineCount - 1, span.StartLine - 1));
    }
    void OnCaret(object sender, RoutedEventArgs e)
    {
        int index = Editor.CaretIndex, line = Editor.GetLineIndexFromCharacterIndex(index);
        if (line < 0) { CaretText.Text = ""; return; }
        CaretText.Text = $"Ln {line + 1}, Col {index - Editor.GetCharacterIndexFromLineIndex(line) + 1}";
    }
    void OnEvents(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add && ScriptEventList.Items.Count > 0 && ScriptEventList.IsVisible)
            ScriptEventList.ScrollIntoView(ScriptEventList.Items[^1]);
    }
}
