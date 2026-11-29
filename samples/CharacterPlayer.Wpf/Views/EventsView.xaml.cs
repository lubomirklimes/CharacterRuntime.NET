using System.Windows;
using System.Windows.Controls;
using CharacterPlayer.Wpf.ViewModels;
using Microsoft.Win32;

namespace CharacterPlayer.Wpf.Views;

public partial class EventsView : UserControl
{
    EventLogViewModel? log;
    public EventsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (log != null) log.Appended -= OnAppended;
            log = (DataContext as MainViewModel)?.Events;
            if (log != null) log.Appended += OnAppended;
        };
    }
    void OnAppended(object? sender, EventArgs e)
    {
        if (log?.Follow == true && EventList.Items.Count > 0) EventList.ScrollIntoView(EventList.Items[^1]);
    }
    void OnCopy(object sender, RoutedEventArgs e) { if (log != null) Clipboard.SetText(log.Text()); }
    void OnClear(object sender, RoutedEventArgs e) => log?.Clear();
    void OnExport(object sender, RoutedEventArgs e)
    {
        if (log == null) return;
        var dialog = new SaveFileDialog { Filter = "JSON Lines trace (*.jsonl)|*.jsonl", FileName = "characterplayer-trace.jsonl" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) log.Export(dialog.FileName);
    }
}
