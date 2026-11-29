using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CharacterPlayer.Wpf.Dialogs;
using CharacterPlayer.Wpf.Models;
using CharacterPlayer.Wpf.Services;
using CharacterPlayer.Wpf.ViewModels;
using CharacterRuntime.Wpf;
using Microsoft.Win32;

namespace CharacterPlayer.Wpf.Views;

/// <summary>The player shell. Behavior is in the view models; this class owns the host's lifetime, file dialogs, drag and drop, window
/// placement and the runtime status line.</summary>
public partial class MainWindow : Window
{
    readonly bool ownsHost;
    readonly DispatcherTimer statusTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly Process process = Process.GetCurrentProcess();

    /// <param name="host">The runtime host (null: a new Windows host — system clock, Windows audio, SAPI 5 — owned by the window).</param>
    /// <param name="store">Where settings live (null: no persistence, defaults).</param>
    public MainWindow(WpfAgentHost? host = null, PlayerOptions? options = null, PlayerSettingsStore? store = null, PlayerSettings? settings = null)
    {
        InitializeComponent();
        ownsHost = host == null;
        Model = new MainViewModel(host ?? new WpfAgentHost(), options, store, settings);
        DataContext = Model;
        Stage.Attach(Model);
        OpenFileCommand = new(() => Browse(replace: true), () => !Model.IsLoading);
        AddFileCommand = new(() => Browse(replace: false), () => !Model.IsLoading);
        ClearLogCommand = new(Model.Events.Clear);
        Model.Characters.CollectionChanged += (_, _) => StageHint.Visibility = Model.Characters.Any(c => !c.IsOnDesktop) ? Visibility.Collapsed : Visibility.Visible;
        Model.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.SelectedOnDesktop)) StageHint.Visibility = Model.Characters.Any(c => !c.IsOnDesktop) ? Visibility.Collapsed : Visibility.Visible; };
        Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
            foreach (string f in files.Where(f => f.EndsWith(".acs", StringComparison.OrdinalIgnoreCase))) _ = Model.OpenAsync(f);
        };
        statusTimer.Tick += (_, _) => UpdateRuntimeStatus();
        Loaded += (_, _) => { RestorePlacement(); statusTimer.Start(); };
        Closing += (_, _) => Model.SaveSession(Placement());
        Closed += (_, _) =>
        {
            statusTimer.Stop();
            Model.Dispose();                         // unloads every character: requests end, speech and sounds stop
            if (ownsHost) Model.Wpf.Dispose();       // closes every desktop window and the host
        };
    }

    public MainViewModel Model { get; }
    public RelayCommand OpenFileCommand { get; }
    public RelayCommand AddFileCommand { get; }
    public RelayCommand ClearLogCommand { get; }

    void Browse(bool replace)
    {
        var dialog = new OpenFileDialog { Filter = "Character files (*.acs)|*.acs|All files (*.*)|*.*", Title = replace ? "Open a character" : "Add a character", Multiselect = !replace };
        if (Model.Selected?.FilePath is { } last) dialog.InitialDirectory = Path.GetDirectoryName(last);
        if (dialog.ShowDialog(this) != true) return;
        _ = OpenMany(dialog.FileNames, replace);
    }
    async Task OpenMany(IReadOnlyList<string> files, bool replace)
    {
        for (int i = 0; i < files.Count; i++) await Model.OpenAsync(files[i], replace && i == 0);
    }
    internal void SpeakWave()
    {
        var dialog = new OpenFileDialog { Filter = "WAV audio (*.wav)|*.wav", Title = "Speak a recorded WAV file" };
        if (dialog.ShowDialog(this) == true) Model.Actions.SpeakRecorded(dialog.FileName);
    }
    internal void ShowDetails() { if (Model.Selected is { } c) new CharacterInfoDialog(c) { Owner = this }.ShowDialog(); }
    void OnSpeakWave(object sender, RoutedEventArgs e) => SpeakWave();
    void OnDetails(object sender, RoutedEventArgs e) => ShowDetails();
    void OnExit(object sender, RoutedEventArgs e) => Close();
    void OnScenario(object sender, RoutedEventArgs e)
    {
        if ((e.OriginalSource as MenuItem)?.DataContext is string name) { Model.Scenarios.Selected = name; _ = Model.Scenarios.RunAsync(name); }
    }

    /// <summary>Actual runtime state (not instructions): characters, desktop windows, memory.</summary>
    void UpdateRuntimeStatus()
    {
        process.Refresh();
        int desktop = Model.Characters.Count(c => c.IsOnDesktop);
        RuntimeStatus.Text = $"{Model.Characters.Count} character(s), {desktop} on the desktop · working set {process.WorkingSet64 / 1048576} MiB · managed {GC.GetTotalMemory(false) / 1048576} MiB";
    }

    WindowPlacement Placement()
    {
        var r = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        return new(r.Left, r.Top, r.Width, r.Height, WindowState == WindowState.Maximized);
    }
    /// <summary>Restores the last placement when it is still on a screen.</summary>
    void RestorePlacement()
    {
        if (Model.Settings.Window is not { } w) return;
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (!screen.IntersectsWith(new Rect(w.Left, w.Top, Math.Max(100, w.Width), Math.Max(100, w.Height))) || w.Width < MinWidth || w.Height < MinHeight) return;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = w.Left; Top = w.Top; Width = w.Width; Height = w.Height;
        if (w.Maximized) WindowState = WindowState.Maximized;
    }
}
