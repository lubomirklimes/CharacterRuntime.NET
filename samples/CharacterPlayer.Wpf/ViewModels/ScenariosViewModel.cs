using CharacterPlayer.Wpf.Models;
using CharacterPlayer.Wpf.Services;

namespace CharacterPlayer.Wpf.ViewModels;

/// <summary>Runs one built-in demonstration (<see cref="DemoScenarios"/>) at a time over the loaded characters (selected one first).</summary>
public sealed class ScenariosViewModel : ObservableObject
{
    readonly MainViewModel main;
    CancellationTokenSource? running;
    string selected = DemoScenarios.Names[0];
    public ScenariosViewModel(MainViewModel main)
    {
        this.main = main;
        RunCommand = new(() => _ = RunAsync(Selected), () => running == null);
        StopCommand = new(Stop, () => running != null);
    }
    public IReadOnlyList<string> Names => DemoScenarios.Names;
    public string Selected { get => selected; set => Set(ref selected, value); }
    public bool IsRunning => running != null;
    public RelayCommand RunCommand { get; }
    public RelayCommand StopCommand { get; }

    public async Task RunAsync(string scenario)
    {
        if (running != null) return;
        running = new(); Raise(nameof(IsRunning)); RelayCommand.Refresh();
        var agents = main.Characters.OrderBy(c => c == main.Selected ? 0 : 1).Select(c => c.Agent).ToArray();
        var files = main.Characters.OrderBy(c => c == main.Selected ? 0 : 1).Select(c => c.FilePath).ToArray();
        var demo = new DemoScenarios(main.Wpf, text => main.Note(null, "Scenario: " + text), (seed, o) => main.AgentOptionsFor(seed, o) with { InitialPosition = o.InitialPosition });
        try { await demo.Run(scenario, agents, files, running.Token); main.Status = $"Scenario '{scenario}' finished."; }
        catch (OperationCanceledException) { main.Status = $"Scenario '{scenario}' stopped."; }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or ObjectDisposedException or System.IO.IOException or CharacterRuntime.Acs.AcsFormatException)
        { main.Status = $"Scenario '{scenario}': {ex.Message}"; main.Note(null, ex.Message, EventCategory.Error); }
        finally { running?.Dispose(); running = null; Raise(nameof(IsRunning)); RelayCommand.Refresh(); }
    }
    public void Stop()
    {
        if (running == null) return;
        running.Cancel();
        foreach (var c in main.Characters) c.Agent.StopAll();
    }
}
