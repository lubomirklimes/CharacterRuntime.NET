using CharacterPlayer.Blazor.Services;
using CharacterRuntime.Core;
using CharacterRuntime.Script;
using Xunit;

namespace CharacterPlayer.Blazor.Tests;

/// <summary>The Script panel over the player's script host: standalone scripts, validation, Entry, Bindings, the execution controls and
/// their status words, script characters and the manual Remove policy, character clicks, and the bundled examples.</summary>
public sealed class ScriptTests
{
    const string Greeter = """
        Version 1.0
        Dim A As Character
        Public Sub Main()
            Set A = HostCharacter("Baseline")
            A.Play "Greet"
            A.Speak "Hi"
        End Sub
        Public Sub Other()
            A.Play "Wave"
        End Sub
        """;

    const string Sleeper = """
        Version 1.0
        Dim N As Long
        Public Sub Main()
            N = 1
            Sleep 100
            N = 2
            Sleep 100
            N = 3
        End Sub
        """;

    const string Loader = """
        Version 1.0
        Dim WithEvents Pal As Character
        Event Clicked(ByVal Count As Long)
        Dim Clicks As Long
        Public Sub Main()
            Set Pal = LoadCharacter("pal")
            Pal.Show
            Pal.Play "Greet"
        End Sub
        Private Sub Pal_Click()
            Clicks = Clicks + 1
            RaiseEvent Clicked(Clicks)
        End Sub
        Private Sub Pal_DoubleClick()
            RaiseEvent Clicked(100)
        End Sub
        """;

    [Fact]
    public async Task AStandaloneScriptValidatesBindsByNameAndRunsToCompletion()
    {
        await using var h = await PlayerHarness.StartAsync();
        var baseline = await h.OpenCharacterAsync();
        h.Load(Greeter);
        Assert.Equal("Not validated", h.Script.Status);
        Assert.False(h.Script.CanRun);
        var check = h.Script.Validate();
        Assert.True(check.IsValid, string.Join("; ", check.Diagnostics));
        Assert.Equal("Valid", h.Script.Status);
        Assert.Equal(["Main", "Other"], h.Script.Entries);
        Assert.Equal("Main", h.Script.Entry);
        var row = Assert.Single(h.Script.Rows);
        Assert.Equal(ScriptBindingKind.HostCharacter, row.Kind);
        Assert.Same(baseline, row.Character);                                   // pre-selected: the character's name matches
        Assert.True(h.Script.CanRun);
        Assert.True(h.Script.Run(), h.Script.Message);
        Assert.Equal("Running", h.Script.Status);
        h.Frames(1);
        Assert.NotNull(h.Script.CurrentLine);
        Assert.True(h.FramesUntil(() => h.Script.Status == "Completed"), h.Script.Status);
        Assert.Equal("Main: Completed", h.Script.Completion);
        Assert.Contains(h.Script.Events, e => e.Type == "script-started");
        Assert.Contains(h.Script.Events, e => e.Type == "script-ended");
        Assert.DoesNotContain(h.Script.Events, e => e.Type == "script-statement");
        // the script's requests reach the request list and its runtime events the event log
        Assert.Contains(h.Session.Requests, r => r.Agent == baseline.Agent && r.Kind == RequestKind.Speak);
        Assert.Contains(h.Session.Rows, r => r.Kind == "SpeechStarted");
    }

    [Fact]
    public async Task AnInvalidScriptShowsItsDiagnosticsAndCannotRun()
    {
        await using var h = await PlayerHarness.StartAsync();
        h.Load("Version 1.0\nPublic Sub Main()\n    X = \nEnd Sub\n");
        var check = h.Script.Validate();
        Assert.False(check.IsValid);
        Assert.Equal("Invalid", h.Script.Status);
        var error = h.Script.Diagnostics.First(d => d.IsError);
        Assert.Equal(3, error.Span.StartLine);
        Assert.NotNull(h.Script.SpanOf(error));
        Assert.False(h.Script.CanRun);
        Assert.False(h.Script.Run());
        Assert.Null(h.Script.Instance);
        // diagnostics refer to their snapshot: after an edit they no longer navigate
        h.Script.Text += "' edited";
        Assert.Null(h.Script.SpanOf(error));
        Assert.Contains("changed", h.Script.Message, StringComparison.Ordinal);
        Assert.Equal("Not validated", h.Script.Status);
        // an unbound host character is the SDK's diagnostic
        h.Load(Greeter.Replace("\"Baseline\"", "\"Nobody\"", StringComparison.Ordinal));
        Assert.False(h.Script.Validate().IsValid);
    }

    [Fact]
    public async Task TheSelectedEntryRunsAndRepeatedRunsEndThePreviousInstance()
    {
        await using var h = await PlayerHarness.StartAsync();
        await h.OpenCharacterAsync();
        h.Load(Greeter);
        h.Script.Validate();
        h.Script.Entry = "Other";
        Assert.True(h.Script.Run());
        var first = h.Script.Instance!;
        h.Frames(2);
        Assert.Contains(h.Script.Events, e => e.Type == "script-started" && e.Detail.Contains("Other", StringComparison.Ordinal));
        Assert.Equal("Failed", h.Script.Status);                                    // Other uses A, which only Main sets (error 91)
        h.Script.Entry = "Main";
        Assert.True(h.Script.Run());
        Assert.True(first.IsDisposed);
        Assert.NotSame(first, h.Script.Instance);
        Assert.Single(h.Runtime.Scripts.Instances);
        h.Frames(2);
        Assert.Single(h.Script.Events, e => e.Type == "script-started");            // only the new instance's events are listed
        Assert.True(h.FramesUntil(() => h.Script.Status == "Completed"));
    }

    [Fact]
    public async Task StopCancelsTheExecutionsAndKeepsTheInstanceAndItsCharacters()
    {
        await using var h = await PlayerHarness.StartAsync();
        var pal = await h.OpenCharacterAsync("Pal.acs");
        h.Load(Loader.Replace("Pal.Play \"Greet\"", "Pal.Play \"Forever\"", StringComparison.Ordinal));
        h.Script.Validate();
        h.Script.Rows.Single(r => r.Kind == ScriptBindingKind.Character).Character = pal;
        h.Script.BindingChanged();
        Assert.True(h.Script.Run(), h.Script.Message);
        Assert.True(h.FramesUntil(() => h.Session.Characters.Any(c => c.Origin == CharacterOrigin.Script)));
        var script = h.Session.Characters.Single(c => c.Origin == CharacterOrigin.Script);
        Assert.NotSame(pal.Agent, script.Agent);                                    // the script loads its own copy from the bound source
        h.Frames(20);
        Assert.Equal("Running", h.Script.Status);
        h.Script.Stop();
        Assert.Equal("Cancelled", h.Script.Status);
        Assert.True(h.Script.IsAlive);
        Assert.Contains(script, h.Session.Characters);
        h.Frames(2);
        Assert.Contains(h.Script.Events, e => e.Type == "script-ended" && e.Detail.Contains("cancelled", StringComparison.Ordinal));

        h.Script.End();
        Assert.Equal("Ended", h.Script.Status);
        Assert.DoesNotContain(script, h.Session.Characters);
        Assert.DoesNotContain(h.Runtime.Host.Views, v => ReferenceEquals(v.Agent, script.Agent));
        Assert.Contains(pal, h.Session.Characters);
    }

    [Fact]
    public async Task PauseFreezesLogicalTimeStepRunsOneStatementAndResumeContinues()
    {
        await using var h = await PlayerHarness.StartAsync();
        h.Load(Sleeper);
        h.Script.Validate();
        Assert.True(h.Script.Run());
        h.Frames(2);
        Assert.Equal("Running", h.Script.Status);
        h.Script.Pause();
        Assert.Equal("Pausing…", h.Script.Status);
        Assert.True(h.FramesUntil(() => h.Script.Instance!.IsSuspended));
        Assert.Equal("Paused at line 6", h.Script.Status);                         // before "N = 2", after the first Sleep
        double frozen = h.Runtime.Scripts.ProcessedTime;
        h.Frames(30);
        Assert.Equal(frozen, h.Runtime.Scripts.ProcessedTime);                       // logical time stops for every character
        Assert.Equal(frozen, h.Runtime.Clock.NowMs);
        Assert.Contains(h.Script.Events, e => e.Type == "script-paused");

        h.Script.Step();
        h.Frames(1);
        Assert.Equal("Paused at line 7", h.Script.Status);
        h.Script.Resume();
        Assert.True(h.FramesUntil(() => h.Script.Status == "Completed"), h.Script.Status);
        Assert.True(h.Runtime.Scripts.ProcessedTime >= frozen + 100);
    }

    [Fact]
    public async Task ScriptCharactersAreOwnedByTheInstanceAndBoundHostCharactersCannotBeRemoved()
    {
        await using var h = await PlayerHarness.StartAsync();
        var host = await h.OpenCharacterAsync();
        h.Load(Greeter.Replace("A.Speak \"Hi\"", "A.Play \"Forever\"", StringComparison.Ordinal));
        h.Script.Validate();
        Assert.True(h.Script.Run());
        h.Frames(2);
        Assert.Equal("Bound to the script as host character \"Baseline\" — End the script first", h.Session.RemoveBlockedReason(host));
        h.Session.Remove(host);
        Assert.Contains(host, h.Session.Characters);
        // manual control stays enabled: a manual Stop ends the script's request with error 1020 (SDK behavior)
        host.Agent.StopAll();
        Assert.True(h.FramesUntil(() => h.Script.Status == "Failed"), h.Script.Status);
        Assert.Contains("1020", h.Script.Completion, StringComparison.Ordinal);
        Assert.NotNull(h.Session.RemoveBlockedReason(host));                       // the instance is still alive
        h.Script.End();
        Assert.Null(h.Session.RemoveBlockedReason(host));
        h.Session.Remove(host);
        Assert.DoesNotContain(host, h.Session.Characters);

        var pal = await h.OpenCharacterAsync("Pal.acs");
        h.Load(Loader);
        h.Script.Validate();
        h.Script.Rows.Single(r => r.Kind == ScriptBindingKind.Character).Character = pal;
        h.Script.BindingChanged();
        Assert.True(h.Script.Run());
        Assert.True(h.FramesUntil(() => h.Session.Characters.Any(c => c.Origin == CharacterOrigin.Script)));
        var owned = h.Session.Characters.Single(c => c.Origin == CharacterOrigin.Script);
        Assert.Equal("Owned by the running script — use End", h.Session.RemoveBlockedReason(owned));
        Assert.Equal("pal (script)", owned.DisplayName);
        Assert.DoesNotContain(owned, h.Script.Choices);
    }

    [Fact]
    public async Task ClicksOnAScriptCharacterReachItsHandlers()
    {
        await using var h = await PlayerHarness.StartAsync();
        var pal = await h.OpenCharacterAsync("Pal.acs");
        h.Load(Loader);
        h.Script.Validate();
        h.Script.Rows.Single(r => r.Kind == ScriptBindingKind.Character).Character = pal;
        h.Script.BindingChanged();
        Assert.True(h.Script.Run());
        Assert.True(h.FramesUntil(() => h.Script.Instance!.IsIdle), h.Script.Status);
        Assert.Equal("Idle (handlers active)", h.Script.Status);
        var owned = h.Session.Characters.Single(c => c.Origin == CharacterOrigin.Script).Agent;
        h.Script.ReportClick(owned, 1000);
        h.Script.ReportClick(owned, 1200);                                           // within the double-click time
        h.Frames(3);
        var raised = h.Script.Events.Where(e => e.Type == "script-raised").Select(e => e.Detail).ToList();
        Assert.Equal(3, raised.Count);
        Assert.Contains(raised, d => d.EndsWith("(100)", StringComparison.Ordinal));
        h.Script.End();
        h.Script.ReportClick(owned, 5000);                                           // no instance: ignored
    }

    [Fact]
    public async Task AStandaloneScriptHasNoResourcesAndRunTimeErrorsShowWithTheirLine()
    {
        await using var h = await PlayerHarness.StartAsync();
        h.Load("""
            Version 1.0
            Dim S As String
            Public Sub Main()
                S = LoadResString("greeting")
            End Sub
            """);
        Assert.True(h.Script.Validate().IsValid);
        var row = Assert.Single(h.Script.Rows);
        Assert.Equal("not available outside a package", row.Note);
        Assert.True(h.Script.Run());
        Assert.True(h.FramesUntil(() => h.Script.Status == "Failed"), h.Script.Status);
        Assert.Contains("error 1040", h.Script.Completion, StringComparison.Ordinal);
        Assert.Contains("(line 4)", h.Script.Completion, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EditsDuringARunApplyToTheNextRun()
    {
        await using var h = await PlayerHarness.StartAsync();
        h.Load(Sleeper);
        h.Script.Validate();
        Assert.True(h.Script.Run());
        h.Frames(1);
        h.Script.Text = Sleeper.Replace("N = 3", "N = 4", StringComparison.Ordinal);
        Assert.True(h.Script.EditedSinceRun);
        Assert.Equal("Running", h.Script.Status);
        Assert.Equal(5, h.Script.CurrentLine);                                       // lines refer to the text of the run
    }

    [Fact]
    public void TheBundledExamplesAreEmbeddedAndParse()
    {
        Assert.Equal(["01-introduction.charscript", "07-dialogue.charscript", "08-parallel.charscript", "10-character-events.charscript", "18-movement-path.charscript"],
            ScriptExamples.Names);
        foreach (string name in ScriptExamples.Names)
            Assert.True(CharacterScript.Parse(ScriptExamples.Read(name)!).Success, name);
        Assert.True(CharacterScript.Parse(ScriptExamples.Template).Success);
    }

    [Fact]
    public async Task TheTemplateRunsWithItsHostCharacterBound()
    {
        await using var h = await PlayerHarness.StartAsync();
        var assistant = await h.OpenCharacterAsync();
        Assert.Equal("New script", h.Script.Name);
        h.Script.Validate();
        Assert.False(h.Script.CanRun);                                               // "Assistant" is not a loaded character's name
        h.Script.Rows.Single().Character = assistant;
        h.Script.BindingChanged();
        Assert.True(h.Script.CanRun, string.Join("; ", h.Script.Diagnostics));
        Assert.True(h.Script.Run());
        Assert.True(h.FramesUntil(() => h.Script.Status == "Completed"), h.Script.Status);
    }
}
