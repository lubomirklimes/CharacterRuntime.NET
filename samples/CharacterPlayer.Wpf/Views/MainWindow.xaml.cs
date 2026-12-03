using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CharacterPlayer.Wpf.Dialogs;
using CharacterPlayer.Wpf.Models;
using CharacterPlayer.Wpf.Services;
using CharacterPlayer.Wpf.ViewModels;
using CharacterRuntime.Core;
using CharacterRuntime.Wpf;
using Microsoft.Win32;

namespace CharacterPlayer.Wpf.Views;

/// <summary>The player shell. Behavior is in the view models; this class owns the host's lifetime and its frame loop, file dialogs, drag and
/// drop, window placement and the runtime status line.</summary>
public partial class MainWindow : Window
{
    const string OpenFilter = "Characters, packages and scripts (*.acs;*.charpack;*.charscript)|*.acs;*.charpack;*.charscript|Character files (*.acs)|*.acs|Packages (*.charpack)|*.charpack|Scripts (*.charscript)|*.charscript|All files (*.*)|*.*";
    static readonly string[] Openable = [".acs", ".charpack", ".charscript"];
    readonly bool ownsHost;
    readonly FrameLoop? frames;
    readonly DispatcherTimer statusTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly Process process = Process.GetCurrentProcess();

    /// <param name="host">The runtime host on a <see cref="ManualClock"/> (null: a new Windows host — manual clock driven by the window's
    /// frame loop, Windows audio, SAPI 5 — owned by the window). A supplied host is driven by its owner: <c>Model.Frame(ms)</c>, then
    /// <c>host.Tick()</c>.</param>
    /// <param name="store">Where settings live (null: no persistence, defaults).</param>
    public MainWindow(WpfAgentHost? host = null, PlayerOptions? options = null, PlayerSettingsStore? store = null, PlayerSettings? settings = null)
    {
        InitializeComponent();
        ownsHost = host == null;
        // Created BEFORE the WpfAgentHost: CompositionTarget.Rendering calls handlers in subscription order, so each render frame first
        // advances the script host (Model.Frame) and then runs the host's RenderTick, which presents at that unchanged time.
        if (ownsHost) frames = new FrameLoop();
        Model = new MainViewModel(host ?? new WpfAgentHost(clock: new ManualClock()), options, store, settings);
        if (frames != null) frames.Frame = Model.Frame;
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
            _ = OpenMany(files.Where(f => Openable.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase)).ToArray(), replace: false);
        };
        Model.Package.Opened += (_, _) => BottomTabs.SelectedItem = PackageTab;
        Model.Script.Opened += (_, _) => BottomTabs.SelectedItem = ScriptTab;
        statusTimer.Tick += (_, _) => UpdateRuntimeStatus();
        Loaded += (_, _) => { RestorePlacement(); statusTimer.Start(); };
        Closing += (_, _) => Model.SaveSession(Placement());
        Closed += (_, _) =>
        {
            statusTimer.Stop();
            frames?.Dispose();                       // no frame after the script host is disposed
            Model.Dispose();                         // ends the script, disposes the script host, closes the package, unloads every character
            if (ownsHost) Model.Wpf.Dispose();       // closes every desktop window and the host
        };
    }

    public MainViewModel Model { get; }
    public RelayCommand OpenFileCommand { get; }
    public RelayCommand AddFileCommand { get; }
    public RelayCommand ClearLogCommand { get; }

    void Browse(bool replace)
    {
        var dialog = new OpenFileDialog { Filter = OpenFilter, Title = replace ? "Open a character or package" : "Add a character", Multiselect = !replace };
        if (Model.Selected is { Origin: CharacterOrigin.File, FilePath: var last }) dialog.InitialDirectory = Path.GetDirectoryName(last);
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
        RuntimeStatus.Text = $"{Model.Characters.Count} character(s), {desktop} on the desktop · T {Model.ScriptHost.ProcessedTime / 1000:0} s · working set {process.WorkingSet64 / 1048576} MiB · managed {GC.GetTotalMemory(false) / 1048576} MiB";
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
