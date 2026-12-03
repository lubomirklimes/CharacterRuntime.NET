using System.Windows;
using CharacterPlayer.Wpf.Services;
using CharacterPlayer.Wpf.ViewModels;
using CharacterPlayer.Wpf.Views;
using CharacterRuntime.Wpf;

namespace CharacterPlayer.Wpf;

/// <summary>CharacterPlayer.Wpf [character.acs | package.charpack | script.charscript …] [--desktop] [--seed N]: starts the player (no scenario or previous session is loaded
/// automatically; only the files on the command line are opened).</summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var arguments = PlayerArguments.Parse(e.Args);
        var window = new MainWindow(options: new PlayerOptions { Seed = arguments.Seed }, store: new PlayerSettingsStore());
        MainWindow = window;
        window.Show();
        _ = OpenFiles(window, arguments);
    }
    static async Task OpenFiles(MainWindow window, PlayerArguments arguments)
    {
        foreach (string file in arguments.Files)
            await window.Model.OpenAsync(file, presentation: arguments.Desktop ? AgentPresentation.Desktop : null);
    }
}

/// <summary>The command line of the player.</summary>
public sealed record PlayerArguments(IReadOnlyList<string> Files, bool Desktop, long? Seed)
{
    public static PlayerArguments Parse(IReadOnlyList<string> args)
    {
        var files = new List<string>(); bool desktop = false; long? seed = null;
        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--desktop": desktop = true; break;
                case "--seed" when i + 1 < args.Count && long.TryParse(args[i + 1], out long s): seed = s; i++; break;
                default: if (!args[i].StartsWith("--", StringComparison.Ordinal)) files.Add(args[i]); break;
            }
        }
        return new(files, desktop, seed);
    }
}
