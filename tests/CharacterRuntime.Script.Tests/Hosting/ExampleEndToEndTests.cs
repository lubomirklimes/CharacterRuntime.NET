using System.Globalization;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Script.Tests.Syntax;
using Xunit;
using static CharacterRuntime.Tests.Baseline.SyntheticAcs;

namespace CharacterRuntime.Script.Tests.Hosting;

/// <summary>
/// End to end: the approved examples (CharacterScript/examples, copied to Examples/) run unchanged through a script host on a manual
/// clock with a synthetic character that has every animation they use, host-bound characters, the <c>CodeEditor</c> host object of
/// CharacterScript.md §10.2 and resources from a resolver; host input arrives between advances. The transcript is what a viewer of the
/// characters would see: every speech text in order, with its agent and logical start time, plus the events the script raised.
/// </summary>
public sealed class ExampleEndToEndTests
{
    const int FrameMs = 100;

    /// <summary>A synthetic character with every animation the examples play (two 100 ms frames; <c>Dance</c> loops until stopped)
    /// and the states the runtime uses for Show, Hide, Speak, MoveTo, GestureAt and idle.</summary>
    static readonly byte[] ExampleCharacter = BuildExampleCharacter();

    static byte[] BuildExampleCharacter()
    {
        static byte[] Fill(int w, int h, byte value) => Enumerable.Repeat(value, w * h).ToArray();
        byte[] mouths = [.. Enumerable.Range(0, 7).SelectMany(t => Mouth(t, 1 + t % 2, 2, 2))];
        var images = new List<byte[]>
        {
            Image(8, 6, Fill(8, 6, 1), 0, compressed: false, region: false),
            Image(4, 2, Fill(4, 2, 2), 0, compressed: true, region: false),
            Image(4, 2, Fill(4, 2, 3), 0, compressed: false, region: false),
        };
        SFrame F(short exit = -1, (int, int)[]? branches = null, byte[]? mouth = null) => new(10, [(0, 0, 0)], -1, exit, branches, mouth);
        SAnimation Loop(string name, byte[]? mouth = null) => new(name, 2, "", [F(exit: 1, branches: [(0, 100)], mouth: mouth), F()]);
        SAnimation Simple(string name) => new(name, 2, "", [F(), F()]);
        string[] plays =
        [
            "Applause", "Blink", "Bow", "Congratulate", "Explain", "Greet", "Land", "Laugh", "Listen", "RestPose", "Sad", "Surprised",
            "Think", "Wave", "Appear", "Vanish", "PointLeft", "PointRight", "PointUp", "PointDown", "Idle1", "Idle2", "Idle3",
        ];
        var animations = plays.Select(Simple).Concat([Loop("Dance"), Loop("Talk", mouths), Loop("WalkLeft"), Loop("WalkRight"),
            Loop("WalkUp"), Loop("WalkDown")]).ToList();
        var states = new List<(string, string[])>
        {
            ("SHOWING", ["Appear"]), ("HIDING", ["Vanish"]), ("SPEAKING", ["Talk"]),
            ("MOVINGLEFT", ["WalkLeft"]), ("MOVINGRIGHT", ["WalkRight"]), ("MOVINGUP", ["WalkUp"]), ("MOVINGDOWN", ["WalkDown"]),
            ("GESTURINGLEFT", ["PointLeft"]), ("GESTURINGRIGHT", ["PointRight"]), ("GESTURINGUP", ["PointUp"]), ("GESTURINGDOWN", ["PointDown"]),
            ("IDLINGLEVEL1", ["Idle1"]), ("IDLINGLEVEL2", ["Idle2"]), ("IDLINGLEVEL3", ["Idle3"]),
        };
        return Build(24, 20, 0, [0x00ff00ff, 0x00102030, 0x00c04010, 0x0020a040], states, animations, images, [],
            new Guid("a5b2c3d4-0000-4000-8000-0000000e2e01"));
    }

    static ICharacterSource Source() => new AcsCharacterSource(AcsDocument.Open(ExampleCharacter, "Example.acs"));

    /// <summary>8 kHz 8-bit mono PCM of <paramref name="ms"/> milliseconds.</summary>
    static byte[] Wave(int ms) => CharacterRuntime.Tests.RuntimeCharacter.Pcm(ms);

    /// <summary>One example run: the host, its agents by script id, the editor host object, the transcript and the raised events.</summary>
    sealed class Run : IDisposable
    {
        public readonly ManualClock Clock = new();
        public readonly AgentHost Agents;
        public readonly ScriptHost Host;
        public readonly ScriptHostInstance Instance;
        public readonly Dictionary<string, CharacterAgent> ById = new(StringComparer.Ordinal);
        public readonly List<string> Transcript = [];
        public readonly List<string> Raised = [];
        public readonly List<ScriptEvent> ScriptEvents = [];
        public readonly List<string> EditorCalls = [];
        /// <summary>Start and end time of every speech, in order.</summary>
        public readonly List<(double Start, double End)> Speech = [];
        public readonly ScriptHostObject Editor;
        public bool ReadOnly = true;

        public Run(string example, bool withShowHint = false, int lineCount = 12)
        {
            Agents = new AgentHost(Clock);
            Host = new ScriptHost(Agents, Clock);
            Host.CharacterLoaded += (_, e) => ById[e.Id] = e.Agent;
            var bindings = new ScriptBindings
            {
                Resolver = new ScriptResolver
                {
                    Characters = id => id is "owl" or "fox" or "robot" or "ada" or "bit" or "tutor" or "bear" or "bee" ? Source() : null,
                    Resources = id => id switch
                    {
                        "intro-audio" or "step1-audio" or "step2-audio" or "step3-audio" => new ScriptResource(id, "audio/wav", () => Wave(700)),
                        "welcome-audio" => new ScriptResource(id, "audio/mpeg", () => new byte[] { 0xFF, 0xFB, 0x18, 0xC0 }, "en", 2400),
                        "welcome-text" => new ScriptResource(id, "text/plain", () => "Welcome to the forest!"u8.ToArray(), "en"),
                        _ => null,
                    },
                },
            };
            var guide = Agents.Create(Source(), new AgentOptions { Name = "guide", Idle = new AgentOptions().Idle with { Enabled = false } });
            ById["guide"] = guide;
            bindings.Characters["guide"] = guide;
            var description = ScriptInterfaceDescription.FromJson(Binding.BindingTestSupport.CodeEditorJson, out var problems);
            Assert.True(description is not null, string.Join("; ", problems));
            bindings.Interfaces.Add(description!);
            Editor = new ScriptHostObject(description!)
                .Method("HighlightLine", c => { EditorCalls.Add($"HighlightLine {c.Arguments[0].IntegerValue} @{Now}"); c.Complete(); })
                .Method("LineCount", c => c.Complete(ScriptValue.FromLong(lineCount)))
                .Property("CurrentLine", () => ScriptValue.FromLong(1))
                .Property("ReadOnly", () => ScriptValue.FromBoolean(ReadOnly), v => { ReadOnly = v.AsBoolean; EditorCalls.Add($"ReadOnly={ReadOnly} @{Now}"); });
            if (withShowHint)
                Editor.Method("ShowHint", c => { EditorCalls.Add($"ShowHint {c.Arguments[0].AsString} {c.Arguments[1].IntegerValue} @{Now}"); c.Complete(); });
            bindings.HostObjects["editor"] = Editor;

            var parsed = CharacterScript.Parse(SyntaxTestSupport.Example(example));
            Assert.True(parsed.Success, string.Join("; ", parsed.Diagnostics));
            var created = Host.CreateInstance(parsed.Tree!, bindings);
            Assert.True(created.Succeeded, string.Join(", ", created.Refusals) + " " + string.Join("; ", created.Diagnostics));
            Instance = created.Instance!;
            Instance.EventRaised += (_, e) => Raised.Add(e.Name + "(" + string.Join(", ", e.Arguments.Select(Text)) + ") @" + Now);
        }

        string Now => Host.ProcessedTime.ToString(CultureInfo.InvariantCulture);

        string NameOf(int agentId) => ById.First(p => p.Value.Id == agentId).Key;

        public ScriptHostExecution Start(string entry = "Main")
        {
            var started = Instance.Run(entry);
            Assert.True(started.Succeeded, string.Join(", ", started.Refusals));
            return started.Execution!;
        }

        public void Advance(double target)
        {
            var result = Host.Advance(target);
            ScriptEvents.AddRange(result.ScriptEvents);
            foreach (var e in result.RuntimeEvents)
                switch (e)
                {
                    case SpeechStartedEvent s:
                        Transcript.Add($"{NameOf(s.AgentId)}: {s.Text} @{s.TimeMs.ToString(CultureInfo.InvariantCulture)}");
                        Speech.Add((s.TimeMs, double.NaN));
                        break;
                    case SpeechEndedEvent x:
                        int open = Speech.FindLastIndex(p => double.IsNaN(p.End));
                        Speech[open] = (Speech[open].Start, x.TimeMs);
                        break;
                }
        }

        public void Dispose() { Host.Dispose(); Agents.Dispose(); }
    }

    static string Text(ScriptValue v) => v.Type switch
    {
        ScriptScalarType.String => v.AsString,
        ScriptScalarType.Boolean => v.AsBoolean ? "True" : "False",
        _ when v.IsInteger => v.IntegerValue.ToString(CultureInfo.InvariantCulture),
        _ => v.ToString(),
    };

    static void Completed(ScriptHostExecution execution) =>
        Assert.True(execution.State == ScriptExecutionState.Completed, execution + " " + execution.Error);

    static string[] Texts(Run run) => [.. run.Transcript.Select(t => t[..t.LastIndexOf(" @", StringComparison.Ordinal)])];

    [Theory, MemberData(nameof(SelfContained))]
    public void ASelfContainedExampleRunsToCompletion(string example, string[] expected)
    {
        using var run = new Run(example);
        var execution = run.Start();
        run.Advance(600_000);
        Completed(execution);
        Assert.Equal(expected, Texts(run));
        Assert.DoesNotContain(run.ScriptEvents, e => e.Type == "script-error" && e.Handled != true);
    }

    public static TheoryData<string, string[]> SelfContained() => new()
    {
        { "01-introduction.charscript", ["robot: Hello! I am Robot."] },
        // Single and Double formatting (§11.3), ByVal defaults, Round, Str$, Banker's rounding on assignment, non-BMP scalars.
        { "02-variables-and-strings.charscript", [
            "owl: Well done, ADA!", "owl: You solved 7 of 10 tasks (70 %).", "owl: Score with Str$: [ 7]", "owl: You earned 2 stars.",
            "owl: Ahoj, \U0001F600 (7 characters)", "owl: Your name starts with A and has 3 letters."] },
        { "03-conditional-animation.charscript", ["fox: Exactly right!", "fox: A small even last digit."] },
        { "05-procedures.charscript", [
            "ada: Hello, my name is Ada.", "ada: I like algorithms.", "bit: Hello, my name is Bit.", "bit: I am the smallest piece of data."] },
        { "06-functions.charscript", [
            "owl: First, welcome Ada!", "owl: And welcome Grace, number 2.", "owl: And welcome Alan, number 3.", "owl: 5! = 120",
            "owl: The middle of the screen is at 320."] },
        { "07-dialogue.charscript", [
            "ada: Bit, how would you sort five cards?", "bit: I would take the smallest card and put it first.", "ada: And then?",
            "bit: Then I repeat it with the cards that are left.", "ada: That is called selection sort."] },
        { "15-numeric-types.charscript", [
            "owl: As a Single: 333.3333. As a Double: 333.333333333333.", "owl: The total is 100000.",
            "owl: That number does not fit in an Integer.", "owl: Lives left: 2. CInt rounds halves to even: 2 and 4."] },
        { "16-byref-procedures.charscript", [
            "owl: After Swap: 2 and 1.", "owl: With parentheses: 2 and 2.", "owl: Doubled: 4. The original is still 2."] },
        { "17-arrays.charscript", [
            "owl: The board has 9 squares.", "owl: The middle square holds X.", "owl: I visited 3 places. The last was the library.",
            "owl: Now I remember 0 places."] },
    };

    [Fact]
    public void LoopsMoveAndCountDownOnExactLogicalTime()
    {
        using var run = new Run("04-repeats.charscript");
        var execution = run.Start();
        run.Advance(600_000);
        Completed(execution);
        // Randomize 2024 makes the dice deterministic (RT §3); the text is checked against itself rather than a guessed number.
        Assert.Equal(["owl: 3", "owl: 2", "owl: 1"], Texts(run)[..3]);
        Assert.Matches(@"^owl: I rolled \d after \d+ attempts\.$", Texts(run)[3]);
        // The While loop walked back to the left edge in 40-unit steps from the end of the last MoveTo (420).
        Assert.Equal(100, run.ById["owl"].Position.X);
        var again = new Run("04-repeats.charscript");
        using (again) { again.Start(); again.Advance(600_000); Assert.Equal(run.Transcript, again.Transcript); }
    }

    [Fact]
    public void ParallelBlocksJoinAndParallelAnyStopsTheLoopingBranch()
    {
        using var run = new Run("08-parallel.charscript");
        var execution = run.Start();
        run.Advance(600_000);
        Completed(execution);
        Assert.Equal(["owl: Fox, let us meet in the middle.", "owl: Here we are. Fox is so happy that it cannot stop dancing.", "fox: Phew."],
            Texts(run));
        Assert.Equal(220, run.ById["owl"].Position.X);
        Assert.Equal(340, run.ById["fox"].Position.X);
        // Dance loops forever: Parallel Any ended it when Owl's branch finished, so Fox could speak afterwards.
        var dance = run.ScriptEvents.Single(e => e.Type == "script-request-ended" && e.Status == "cancelled");
        var phew = run.Transcript[2];
        Assert.True(double.Parse(phew[(phew.LastIndexOf('@') + 1)..], CultureInfo.InvariantCulture) >= dance.TimeMs);
    }

    [Fact]
    public void HostCharactersAndHostObjectsWithAndWithoutTheOptionalMember()
    {
        foreach (bool hint in new[] { true, false })
        {
            using var run = new Run("09-host-capabilities.charscript", withShowHint: hint);
            var execution = run.Start();
            run.Advance(600_000);
            Completed(execution);
            string[] expected = hint
                ? ["guide: Your program has 12 lines.", "guide: Everything starts at line 1."]
                : ["guide: Your program has 12 lines.", "guide: Everything starts at line 1.", "guide: Press F5 to run the program."];
            Assert.Equal(expected, Texts(run));
            Assert.True((hint ? 3 : 2) == run.EditorCalls.Count, string.Join(" | ", run.EditorCalls) + " / " + string.Join(" | ", run.ScriptEvents.Where(e => e.Error is not null).Select(e => e.Error!.ToString())));
            Assert.StartsWith("HighlightLine 1", run.EditorCalls[0]);
            if (hint) Assert.StartsWith("ShowHint Press F5 to run the program. 8", run.EditorCalls[1]);
            Assert.False(run.ReadOnly);
            // The absent optional member is error 438, handled under On Error Resume Next, with the binding name as source (§12.2).
            var errors = run.ScriptEvents.Where(e => e.Type == "script-error").ToList();
            Assert.Equal(hint ? 0 : 1, errors.Count);
            if (!hint) Assert.True(errors[0].Error is { Number: 438, Source: "editor" } && errors[0].Handled == true);
        }
    }

    [Fact]
    public void CharacterEventsRunHandlersBetweenStatements()
    {
        using var run = new Run("10-character-events.charscript");
        var main = run.Start();
        run.Advance(5_000);
        Completed(main);
        var owl = run.ById["owl"];
        for (int i = 0; i < 5; i++) { run.Instance.ReportClick(owl); run.Advance(5_000 * (i + 2)); }
        run.Instance.ReportDoubleClick(owl);
        run.Advance(60_000);
        Assert.Equal(["owl: Click me!", "owl: Oh, hello!", "owl: That is enough clicking for today.", "owl: You found my secret: double click!"],
            Texts(run));
        Assert.Equal(7, run.ScriptEvents.Count(e => e.Type == "script-started"));
        Assert.All(run.ScriptEvents.Where(e => e.Type == "script-ended"), e => Assert.Equal("completed", e.Status));
        Assert.Equal(AgentVisibility.Hidden, owl.Visibility);    // hidden by the fifth click; Play and Speak do not show a hidden agent (RT §14.1)
    }

    [Fact]
    public void WaitForTakesHostEventsUntilARunSucceeds()
    {
        using var run = new Run("11-waiting-for-host-event.charscript");
        var execution = run.Start();
        run.Advance(10_000);
        Assert.Equal(ScriptExecutionState.Running, execution.State);
        run.Editor.RaiseEvent("RunFinished", ScriptValue.FromBoolean(false));
        run.Advance(20_000);
        run.Editor.RaiseEvent("RunFinished", ScriptValue.FromBoolean(true));
        run.Advance(40_000);
        Completed(execution);
        Assert.Equal(["guide: Run your program when you are ready.", "guide: Not yet. Read the error message and try again.", "guide: It works!"],
            Texts(run));
        Assert.Equal("Finished(2) @" + run.Raised[0].Split('@')[1], run.Raised[0]);
    }

    [Fact]
    public void TypingCancelsTheExplanationAndTheTimeoutBranchWins()
    {
        using var run = new Run("12-cancellation-and-errors.charscript");
        var execution = run.Start();
        run.Advance(1_000);
        run.Editor.RaiseEvent("TextChanged");
        run.Advance(600_000);
        Completed(execution);
        // The first sentence was cut by the typing; nobody ran the program within 30 s; Applause exists on this character.
        Assert.Equal(["owl: A loop repeats statements.", "owl: Take your time. Run it whenever you like.", "owl: See you next time."], Texts(run));
        Assert.Empty(run.Raised);
        Assert.Contains(run.ScriptEvents, e => e.Type == "script-request-ended" && e.Status == "cancelled");
    }

    [Fact]
    public void CancellingTheExecutionEndsItWithoutRunningItsHandler()
    {
        using var run = new Run("12-cancellation-and-errors.charscript");
        var execution = run.Start();
        run.Advance(1_000);
        Assert.True(execution.Cancel());
        run.Advance(60_000);
        Assert.Equal(ScriptExecutionState.Cancelled, execution.State);
        Assert.Empty(run.Raised);                                    // "cancellation does not" reach the Failed label
        Assert.Equal(["owl: A loop repeats statements."], Texts(run));
        Assert.Null(run.ById["owl"].ActiveRequest);
    }

    [Fact]
    public void TheTutorFollowsTheLessonThroughHandlersAndRecordedSpeech()
    {
        using var run = new Run("13-educational-assistant.charscript");
        var lesson = run.Start("Lesson");
        run.Advance(10_000);
        Completed(lesson);
        for (int step = 1; step <= 3; step++)
        {
            run.Editor.RaiseEvent("LineChanged", ScriptValue.FromLong(step));
            run.Advance(10_000 + step * 10_000 - 5_000);
            run.Editor.RaiseEvent("RunFinished", ScriptValue.FromBoolean(true));
            run.Advance(10_000 + step * 10_000);
        }
        Assert.Equal(["tutor: Today we write our first loop.", "tutor: Type: For i = 1 To 3", "tutor: Inside the loop, write what should repeat.",
            "tutor: Close the loop with Next i, then run the program.", "tutor: You wrote your first loop. Well done!"], Texts(run));
        Assert.Equal(["StepCompleted(1)", "StepCompleted(2)", "StepCompleted(3)"], run.Raised.Select(r => r[..r.IndexOf(' ')]));
        Assert.Equal(["HighlightLine 1", "HighlightLine 2", "HighlightLine 3"], run.EditorCalls.Select(c => c[..c.IndexOf(" @", StringComparison.Ordinal)]));
        // WAV speech lasts the length of its audio (700 ms, CS §8.3): every recorded step is exactly 700 ms of logical time; the closing
        // line, without audio, is paced by its text.
        Assert.All(run.Speech.Take(4), p => Assert.Equal(700, p.End - p.Start));
        Assert.All(run.ScriptEvents.Where(e => e.Type == "script-ended"), e => Assert.Equal("completed", e.Status));
        Assert.Equal(1 + 6, run.ScriptEvents.Count(e => e.Type == "script-started"));   // Lesson, then 3 LineChanged and 3 RunFinished handlers
    }

    [Fact]
    public void RepeatExplainsTheCurrentStepAgainAndDoesNothingAfterTheLesson()
    {
        using var run = new Run("13-educational-assistant.charscript");
        var early = run.Start("Repeat");                       // before Lesson: CurrentStep is 0, so nothing happens
        run.Advance(1_000);
        Completed(early);
        var lesson = run.Start("Lesson");
        run.Advance(10_000);
        Completed(lesson);
        var repeat = run.Start("Repeat");                      // the host's second entry point repeats step 1
        run.Advance(20_000);
        Completed(repeat);
        Assert.Equal(["tutor: Today we write our first loop.", "tutor: Type: For i = 1 To 3", "tutor: Type: For i = 1 To 3"], Texts(run));
        Assert.Equal(["HighlightLine 1", "HighlightLine 1"], run.EditorCalls.Select(c => c[..c.IndexOf(" @", StringComparison.Ordinal)]));
    }

    [Fact]
    public void RecordedMp3SpeechLastsItsDeclaredDuration()
    {
        using var run = new Run("14-pack-resources.charscript");
        var execution = run.Start();
        run.Advance(600_000);
        Completed(execution);
        var start = run.Transcript.Single();
        Assert.Equal(2_400, run.Speech[0].End - run.Speech[0].Start);
        Assert.StartsWith("owl: Welcome to the forest! @", start);
        double at = double.Parse(start[(start.LastIndexOf('@') + 1)..], CultureInfo.InvariantCulture);
        // R3: an audio/mpeg resource is timed by its declared 2,400 ms (logical audio only: no platform output plays it here).
        // The Fox and Bear waves start together after the speech ends.
        var waves = run.ScriptEvents.Where(e => e.Type == "script-submitted").TakeLast(2).ToList();
        Assert.Equal(waves[0].TimeMs, waves[1].TimeMs);
        Assert.True(waves[0].TimeMs >= at + 2_400, $"waves at {waves[0].TimeMs}, speech at {at}");
    }

    [Fact]
    public void TheBeeFliesAMathPathUntilAClickLandsIt()
    {
        using var run = new Run("18-movement-path.charscript");
        var execution = run.Start();
        run.Advance(5_000);
        var bee = run.ById["bee"];
        Assert.Equal(ScriptExecutionState.Running, execution.State);
        run.Instance.ReportClick(bee);
        run.Advance(60_000);
        Completed(execution);
        // The path points come from Sin, Cos and Pi (fdlibm, §11.4); the flight is cut by the click wherever the bee was.
        var moves = run.ScriptEvents.Count(e => e.Type == "script-submitted");
        Assert.InRange(moves, 3, 38);
        Assert.Contains(run.ScriptEvents, e => e.Type == "script-event-taken" && e.By == "wait-for");
    }

    [Fact]
    public void TheDebuggerStopsAtABreakpointStepsAndFreezesLogicalTime()
    {
        using var run = new Run("16-byref-procedures.charscript");
        // Statement ids (§16.1) of Main: 0 Dim a … 3 Dim y, 4 Set Owl, 5 Owl.Left, 6 Owl.Top, 7 Owl.Show, 8 a = 1, 9 b = 2, 10 Swap a, b.
        run.Instance.SetBreakpoints([10]);
        var execution = run.Start();
        run.Advance(10_000);
        Assert.True(run.Instance.IsSuspended);
        Assert.Equal(10, run.Instance.SuspendedStatement);
        double frozen = run.Host.ProcessedTime;
        run.Advance(20_000);
        Assert.Equal(frozen, run.Host.ProcessedTime);                // T does not move while suspended (§9.3)
        var frame = run.Instance.Frames(execution)[0];
        Assert.Equal("Main", frame.Procedure);
        Assert.Contains(frame.Variables, v => v.Name == "a" && v.Value is { } value && value.AsLong == 1);
        run.Instance.StepInto();
        run.Advance(20_000);
        Assert.Equal("Swap", run.Instance.Frames(execution)[0].Procedure);
        run.Instance.StepOut();
        run.Advance(20_000);
        Assert.Equal("Main", run.Instance.Frames(execution)[0].Procedure);
        run.Instance.SetBreakpoints([]);
        run.Instance.Resume();
        run.Advance(600_000);
        Completed(execution);
        Assert.Equal(["owl: After Swap: 2 and 1.", "owl: With parentheses: 2 and 2.", "owl: Doubled: 4. The original is still 2."], Texts(run));
        Assert.Equal(["breakpoint", "step", "step"], run.ScriptEvents.Where(e => e.Type == "script-paused").Select(e => e.Reason));
    }
}
