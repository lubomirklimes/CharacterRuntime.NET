using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Pack;
using CharacterRuntime.Script;
using CharacterRuntime.Script.Values;
using static CharacterRuntime.Conformance.Canonical;
using Input = System.Collections.Generic.IReadOnlyDictionary<string, object?>;

namespace CharacterRuntime.Conformance;

/// <summary>
/// One run of a <c>script-run</c> fixture (Conformance.md §13.5) in one variant of §13.6: the agents of §6.1 on one agent host with a
/// manual clock, a <see cref="ScriptHost"/> over them, the fixture's bindings (host characters, loadable characters, scripted host
/// objects, resources), then the steps. Records the result of §6.2 (events, requests, frames, images, audio, calls, final, end) and the
/// script events and executions of §13.5.
/// </summary>
sealed class ScriptRunSession
{
    readonly Input input;
    readonly Func<string, byte[]> named;
    readonly string variant;
    readonly ManualClock clock = new();
    readonly List<Slot> slots = [];
    readonly List<object?> events = [], frames = [], audio = [], calls = [], script = [], inspections = [];
    readonly SortedDictionary<string, object?> images = new(StringComparer.Ordinal);
    readonly Dictionary<string, ScriptHostInstance> instances = new(StringComparer.Ordinal);
    readonly Dictionary<int, ScriptHostExecution> executions = [];
    readonly Dictionary<string, ScriptHostObject> hostObjects = new(StringComparer.Ordinal);
    readonly Dictionary<string, Input> hostObjectSpecs = new(StringComparer.Ordinal);
    readonly Dictionary<int, ScriptHostCall> hostCalls = [];
    readonly Dictionary<string, int> loadNumbers = new(StringComparer.Ordinal);
    readonly bool multi;
    AgentHost agentHost = null!;
    ScriptHost scriptHost = null!;
    string? loadingName;

    sealed class Slot(string id)
    {
        public readonly string Id = id;
        public CharacterAgent Agent = null!;
        public readonly Dictionary<long, AgentRequest> Requests = [];
        public readonly SortedDictionary<string, object?> Images = new(StringComparer.Ordinal);
        public string? Shown;
        public bool Unloaded;
    }

    /// <summary>Creates the instance of a <c>scriptCreate</c> step instead of parsing <c>source</c>: the pack bridge's
    /// <c>createInstance</c> for <c>pack-script-resources</c> (CF §14.5). Null for <c>script-run</c>.</summary>
    readonly Func<ScriptHost, ScriptBindings, ScriptInstanceOptions, ScriptCreateResult>? create;

    public ScriptRunSession(Input input, Func<string, byte[]> named, string variant,
        Func<ScriptHost, ScriptBindings, ScriptInstanceOptions, ScriptCreateResult>? create = null)
    {
        this.input = input; this.named = named; this.variant = variant; this.create = create;
        multi = In.List(input, "steps").Any(s => s is Input step && step.ContainsKey("instance"));
    }

    double NowMs => clock.NowMs;

    public SortedDictionary<string, object?> Run()
    {
        using var host = new AgentHost(clock);
        agentHost = host;
        foreach (var a in In.ListOrEmpty(input, "agents").Cast<Input>()) slots.Add(Load(a));
        using var sh = new ScriptHost(host, clock) { OracleMode = variant == "oracle", AfterRuntimeAdvance = Tick, AfterRuntimeEvents = RecordEvents, AfterSettleRound = () => Tick([]), CharacterOptions = CharacterOptions };
        scriptHost = sh;
        sh.CharacterLoaded += (_, e) => { var slot = new Slot(loadingName ?? e.Id) { Agent = e.Agent }; slots.Add(slot); loadingName = null; };
        sh.CharacterUnloaded += (_, e) => { if (SlotOf(e.Agent) is { } slot) slot.Unloaded = true; };
        BuildHostObjects();
        var steps = In.List(input, "steps");
        for (int i = 0; i < steps.Count; i++) Step(i, (Input)steps[i]!);
        foreach (var slot in slots) if (slot.Images.Count > 0) images[slot.Id] = slot.Images;
        var result = Obj(
            ("events", events), ("frames", frames), ("images", images), ("audio", audio), ("calls", calls),
            ("requests", slots.SelectMany(s => s.Requests.Values.OrderBy(r => r.Id).Select(r => (object?)Request(s, r))).ToList()),
            ("final", new SortedDictionary<string, object?>(slots.ToDictionary(s => s.Id, s => (object?)Final(s)), StringComparer.Ordinal)),
            ("end", Milli(clock.NowMs)), ("script", script),
            ("executions", executions.OrderBy(p => p.Key).Select(p => (object?)Execution(p.Value)).ToList()));
        // §13.5 Inspection: the member exists only in fixtures with a debugInspect step
        if (steps.Any(s => s is Input m && In.TextOrNull(m, "op") == "debugInspect")) result["inspections"] = inspections;
        return result;
    }

    // ---------------------------------------------------------------- agents (CF §6.1)
    Slot Load(Input a)
    {
        var slot = new Slot(In.Text(a, "id"));
        if (slot.Id.Contains('#', StringComparison.Ordinal) || slots.Any(s => s.Id == slot.Id)) throw new ConformanceException("fixture", "Agent ids are unique and contain no '#'.");
        byte[] bytes = ConformanceRunner.Bytes(a, named);
        IRandomSource? scripted = a.GetValueOrDefault("samples") is IEnumerable<object?> list ? new ScriptedRandom(list.Select(v => (int)(long)v!).ToArray()) : null;
        IdleOptions idle = a.GetValueOrDefault("idle") switch
        {
            true => new(Enabled: true),
            Input o => new(true, In.Int(o, "firstDelayMs", 4000), In.Int(o, "intervalMs", 4000), (int)In.Int(o, "plays", 10)),
            _ => new(Enabled: false),
        };
        var options = Options(slot.Id) with
        {
            Seed = In.Int(a, "seed", 0), Random = scripted,
            InitialVisibility = In.Flag(a, "visible", true) ? AgentVisibility.Visible : AgentVisibility.Hidden,
            InitialPosition = new(In.Int(a, "x", 0), In.Int(a, "y", 0)), Idle = idle,
            SoundEffects = In.Flag(a, "soundEffects", true),
            Speech = In.Flag(a, "speechProvider") ? new ScriptedSpeechProvider() : null,
            SpeechOptions = new(In.TextOrNull(a, "voice"), In.FlagOrNull(a, "speechEnabled")),
            Movement = new(In.Int(a, "speed", 400)),
        };
        slot.Agent = agentHost.Load(bytes, slot.Id, options);
        if (In.FlagOrNull(a, "balloon") is bool balloon) slot.Agent.BalloonEnabled = balloon;
        return slot;
    }

    /// <summary>The defaults of §6.1 with recording outputs.</summary>
    AgentOptions Options(string id) => new()
    {
        Name = id, Idle = new(Enabled: false),
        Audio = () => new RecordingSink(this, id, "effects"), SpeechAudio = () => new RecordingSink(this, id, "speech"),
    };

    /// <summary>A character the script loads: §6.1 defaults (the script host makes it start hidden), named by its id or <c>id#n</c>.</summary>
    AgentOptions CharacterOptions(string id)
    {
        int n = loadNumbers[id] = loadNumbers.GetValueOrDefault(id) + 1;
        loadingName = n == 1 ? id : id + "#" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Options(loadingName);
    }

    Slot? SlotOf(CharacterAgent agent) => slots.FirstOrDefault(s => ReferenceEquals(s.Agent, agent));
    string AgentName(CharacterAgent agent) => SlotOf(agent)?.Id ?? throw new ConformanceException("runner", "An agent without a slot.");
    Slot SlotOf(string id) => slots.FirstOrDefault(s => s.Id == id) ?? throw new ConformanceException("fixture", "Unknown agent: " + id);

    // ---------------------------------------------------------------- bindings (CF §13.5)
    Input Bindings => In.Map(input, "bindings") ?? new SortedDictionary<string, object?>();

    void BuildHostObjects()
    {
        foreach (var spec in In.ListOrEmpty(Bindings, "hostObjects").Cast<Input>())
        {
            string name = In.Text(spec, "name");
            var description = ScriptInterfaceDescription.FromJson(Serialize(In.Map(spec, "interface") ?? throw new ConformanceException("fixture", "A host object needs an 'interface'.")), out var problems)
                ?? throw new ConformanceException("fixture", "Invalid interface description: " + string.Join("; ", problems.Select(p => p.Message)));
            var target = new ScriptHostObject(description);
            var behavior = In.Map(spec, "behavior") ?? new SortedDictionary<string, object?>();
            var properties = In.Map(spec, "properties") ?? new SortedDictionary<string, object?>();
            foreach (var member in description.Members)
            {
                if (member.Kind == ScriptInterfaceMemberKind.Property)
                {
                    if (!properties.TryGetValue(member.Name, out var initial)) throw new ConformanceException("fixture", $"Property {member.Name} has no initial value.");
                    var value = TypedValues.FromTyped(initial);
                    target.Property(member.Name, () => value, member.IsWritable ? v => value = v : null);
                    continue;
                }
                if (behavior.GetValueOrDefault(member.Name) is not Input b)
                {
                    if (member.IsOptional) continue;
                    throw new ConformanceException("fixture", $"Required member {member.Name} has no behavior.");
                }
                target.Method(member.Name, call =>
                {
                    hostCalls[call.Number] = call;
                    if (In.Flag(b, "defer")) return;
                    if (In.Map(b, "error") is { } error) { call.Fail(error.GetValueOrDefault("number") is long n ? (int)n : null); return; }
                    call.Complete(b.GetValueOrDefault("result") is { } r ? TypedValues.FromTyped(r) : null);
                });
            }
            hostObjects[name] = target;
            hostObjectSpecs[name] = spec;
        }
    }

    ScriptBindings CreateBindings()
    {
        var bindings = new ScriptBindings
        {
            Resolver = new ScriptResolver { Characters = ResolveCharacter, Resources = ResolveResource },
        };
        if (In.Map(Bindings, "characters") is { } characters)
            foreach (var (name, agent) in characters) bindings.Characters[name] = SlotOf(agent as string ?? throw new ConformanceException("fixture", "A character binding names an agent id.")).Agent;
        foreach (var (name, target) in hostObjects) bindings.HostObjects[name] = target;
        return bindings;
    }

    ICharacterSource? ResolveCharacter(string id)
    {
        if (In.Map(Bindings, "loadable")?.GetValueOrDefault(id) is not Input entry) return null;
        byte[] bytes = ConformanceRunner.Bytes(entry, named);
        try { return new AcsCharacterSource(AcsDocument.Open(bytes, id)); }
        catch (AcsFormatException) { return null; }
    }

    ScriptResource? ResolveResource(string id)
    {
        foreach (var r in In.ListOrEmpty(input, "resources").Cast<Input>())
        {
            if (In.Text(r, "id") != id) continue;
            string type = In.Text(r, "type");
            byte[] bytes = r.ContainsKey("base64") ? FixtureInputs.Base64(In.Text(r, "base64")) : named(In.Text(r, "input"));
            if (r.GetValueOrDefault("inputSha256") is string sha && Sha256(bytes) != sha) throw new ConformanceException("input-hash", $"Resource '{id}' does not have the SHA-256 the fixture names.");
            if (type is not ("image/png" or "image/jpeg" or "audio/wav" or "audio/mpeg" or "text/plain" or "text/markdown" or "application/json"))
                throw new ConformanceException("fixture", "Not a media type of CharacterPack.md §8: " + type);
            int? duration = r.GetValueOrDefault("durationMs") is long ms ? (int)ms : null;
            // The provider applies the content check of CP §8 at first use (CF §13.5).
            return new ScriptResource(id, type, () => ContentChecks.Check(type, bytes) is { } problem ? throw new ScriptResourceException(problem) : bytes,
                In.TextOrNull(r, "language"), duration);
        }
        return null;
    }

    // ---------------------------------------------------------------- steps
    ScriptHostInstance InstanceOf(Input step)
    {
        string key = In.TextOrNull(step, "instance") ?? "";
        if (multi && key.Length == 0) throw new ConformanceException("fixture", "Fixtures with several instances name the instance of every script step.");
        return instances.GetValueOrDefault(key) ?? throw new ConformanceException("fixture", "Unknown instance: " + key);
    }

    void Step(int index, Input step)
    {
        string op = In.Text(step, "op");
        try
        {
            switch (op)
            {
                case "scriptCreate": Create(index, step); return;
                case "scriptRun": RunEntry(index, step); return;
                case "scriptCancel":
                    {
                        int id = (int)In.Int(step, "execution");
                        var execution = executions.GetValueOrDefault(id) ?? throw new ConformanceException("fixture", $"Execution {id} does not exist.");
                        calls.Add(Obj(("step", index), ("op", op), ("result", execution.Cancel())));
                        return;
                    }
                case "scriptDispose": InstanceOf(step).Dispose(); return;
                case "reportClick": InstanceOf(step).ReportClick(SlotOf(In.TextOrNull(step, "agent") ?? slots[0].Id).Agent); return;
                case "reportDoubleClick": InstanceOf(step).ReportDoubleClick(SlotOf(In.TextOrNull(step, "agent") ?? slots[0].Id).Agent); return;
                case "hostEvent":
                    {
                        var target = hostObjects.GetValueOrDefault(In.Text(step, "object")) ?? throw new ConformanceException("fixture", "Unknown host object.");
                        target.RaiseEvent(In.Text(step, "event"), [.. In.ListOrEmpty(step, "arguments").Select(TypedValues.FromTyped)]);
                        return;
                    }
                case "hostCallComplete":
                    {
                        int number = (int)In.Int(step, "call");
                        var call = hostCalls.GetValueOrDefault(number) ?? throw new ConformanceException("fixture", $"Host call {number} was not made.");
                        if (In.Map(step, "error") is { } error) call.Fail(error.GetValueOrDefault("number") is long n ? (int)n : null);
                        else call.Complete(step.GetValueOrDefault("result") is { } r ? TypedValues.FromTyped(r) : null);
                        return;
                    }
                case "advance": Advance(In.Int(step, "target")); return;
                case "debugBreakpoints": InstanceOf(step).SetBreakpoints(In.List(step, "statements").Select(s => (int)(long)s!)); return;
                case "debugResume": InstanceOf(step).Resume(); return;
                case "debugStep":
                    {
                        var instance = InstanceOf(step);
                        switch (In.Text(step, "mode"))
                        {
                            case "into": instance.StepInto(); break;
                            case "over": instance.StepOver(); break;
                            case "out": instance.StepOut(); break;
                            default: throw new ConformanceException("fixture", "debugStep mode is into, over or out.");
                        }
                        return;
                    }
                case "debugSuspend": InstanceOf(step).Suspend(); return;
                case "debugCancelSuspend": calls.Add(Obj(("step", index), ("op", op), ("result", InstanceOf(step).CancelSuspend()))); return;
                case "debugInspect": inspections.Add(ScriptInspection.Record(index, InstanceOf(step), step, AgentName)); return;
                case "advanceRuntime" or "run" or "runUntilIdle" or "runDue":
                    throw new ConformanceException("fixture", "Only the script steps move the clock in script-run (CF §13.5).");
            }
            RuntimeStep(index, op, step);
        }
        catch (ArgumentException) { calls.Add(Obj(("step", index), ("op", op), ("throws", "invalid-argument"))); }
        catch (ObjectDisposedException) { calls.Add(Obj(("step", index), ("op", op), ("throws", "disposed"))); }
    }

    void Create(int index, Input step)
    {
        string key = In.TextOrNull(step, "instance") ?? "";
        if (instances.ContainsKey(key)) throw new ConformanceException("fixture", "The instance exists already.");
        var limits = ScriptKinds.Limits(step);
        // statementsPerAdvance sets the script host's per-advance budget (CF §13.1), not an instance limit
        if (In.Map(step, "limits") is { } members && members.ContainsKey("statementsPerAdvance")) scriptHost.AdvanceBudget = ScriptKinds.AdvanceBudget(step);
        var options = new ScriptInstanceOptions(In.Int(step, "seed", 0), limits);
        ScriptCreateResult result;
        if (create != null) result = create(scriptHost, CreateBindings(), options);
        else
        {
            var parsed = CharacterScript.Parse(ScriptKinds.Source(input), limits);
            if (parsed.Tree is null) { calls.Add(Obj(("step", index), ("op", "scriptCreate"), ("refused", ListOf(parsed.Diagnostics.Where(d => d.IsError).Select(d => d.Code).Distinct().Order(StringComparer.Ordinal))))); return; }
            result = scriptHost.CreateInstance(parsed.Tree, CreateBindings(), options);
        }
        if (result.Instance is not { } instance) { calls.Add(Obj(("step", index), ("op", "scriptCreate"), ("refused", ListOf(result.Refusals)))); return; }
        instances[key] = instance;
        instance.ScriptEventRaised += (_, e) => Record(key, e);
    }

    void RunEntry(int index, Input step)
    {
        var instance = InstanceOf(step);
        string entry = In.TextOrNull(step, "entry") ?? "Main";
        IReadOnlyList<ScriptValue>? positional = null; Dictionary<string, ScriptValue>? namedArguments = null;
        switch (step.GetValueOrDefault("arguments"))
        {
            case null: break;
            case Input map: namedArguments = map.ToDictionary(p => p.Key, p => TypedValues.FromTyped(p.Value), StringComparer.Ordinal); break;
            case IEnumerable<object?> list: positional = [.. list.Select(TypedValues.FromTyped)]; break;
            default: throw new ConformanceException("fixture", "'arguments' is a list or an object of typed values.");
        }
        var result = instance.Run(entry, positional, namedArguments);
        if (result.Execution is { } execution) executions[execution.Id] = execution;
        else calls.Add(Obj(("step", index), ("op", "scriptRun"), ("refused", ListOf(result.Refusals))));
    }

    /// <summary>An <c>advance</c> step in this run's variant (§13.6).</summary>
    void Advance(long target)
    {
        int size = variant switch { "step10" => 10, "step70" => 70, _ => 0 };
        double start = scriptHost.ProcessedTime;
        if (size == 0 || target < start) { AdvanceUntilReached(target); return; }
        for (long k = 1; ; k++)
        {
            double next = Math.Min(start + k * size, target);
            AdvanceUntilReached(next);
            if (next >= target) return;
        }
    }

    /// <summary>One <c>advance</c> of CF §13.5: <c>scriptHost.advance(target)</c> repeated until <c>reachedTarget</c> (CS §9.3 <i>Partial
    /// advance</i>), or once while the debugger suspends an instance (T does not move).</summary>
    void AdvanceUntilReached(double target)
    {
        while (!scriptHost.Advance(target).ReachedTarget && !scriptHost.IsSuspended) { }
    }

    void RuntimeStep(int index, string op, Input step)
    {
        var slot = SlotOf(In.TextOrNull(step, "agent") ?? slots[0].Id); var agent = slot.Agent;
        switch (op)
        {
            case "play": Track(slot, agent.Play(In.Text(step, "animation"), In.Flag(step, "interrupt"))); break;
            case "playState": Track(slot, agent.PlayState(In.Text(step, "state"), In.Flag(step, "interrupt"))); break;
            case "show": Track(slot, agent.Show(In.Flag(step, "fast"))); break;
            case "hide": Track(slot, agent.Hide(In.Flag(step, "fast"))); break;
            case "moveTo": Track(slot, agent.MoveTo(In.Int(step, "x"), In.Int(step, "y"), step.GetValueOrDefault("speed") is long v ? v : null)); break;
            case "gestureAt": Track(slot, agent.GestureAt(In.Int(step, "x"), In.Int(step, "y"))); break;
            case "think": Track(slot, agent.Think(In.Text(step, "text"), In.Flag(step, "interrupt"))); break;
            case "speak": Track(slot, agent.Speak(In.Text(step, "text"), new SpeakOptions(In.FlagOrNull(step, "balloon"), In.Flag(step, "interrupt")))); break;
            case "timedWait": Track(slot, agent.Wait((int)In.Int(step, "ms"), In.Flag(step, "interrupt"))); break;
            case "cancel":
                {
                    long id = In.Int(step, "request");
                    var request = slot.Requests.GetValueOrDefault(id) ?? throw new ConformanceException("fixture", $"Request #{id} of {slot.Id} does not exist.");
                    calls.Add(Obj(("step", index), ("op", op), ("result", request.Cancel())));
                    break;
                }
            case "stopAll": calls.Add(Obj(("step", index), ("op", op), ("result", agent.StopAll(In.TextOrNull(step, "kinds") == "all" ? RequestKind.All : RequestKind.StopAllDefault)))); break;
            case "pause": agent.Pause(); break;
            case "resume": agent.Resume(); break;
            case "reset": agent.Reset(); break;
            case "setPosition": agent.SetPosition(In.Int(step, "x"), In.Int(step, "y")); break;
            case "dismissBalloon": agent.DismissBalloon(); break;
            case "set":
                if (In.FlagOrNull(step, "idle") is bool idle) agent.IdleEnabled = idle;
                if (In.FlagOrNull(step, "soundEffects") is bool effects) agent.SoundEffects = effects;
                if (In.FlagOrNull(step, "balloon") is bool balloon) agent.BalloonEnabled = balloon;
                break;
            case "unload": agentHost.Unload(agent); slot.Unloaded = true; break;
            default: throw new ConformanceException("fixture", "Unknown script-run operation: " + op);
        }
    }

    static void Track(Slot slot, AgentRequest request) => slot.Requests[request.Id] = request;

    // ---------------------------------------------------------------- observation
    /// <summary>After every <see cref="AgentHost.Advance()"/> of the script host: the runtime events and a frame sample per agent (§6.2).</summary>
    void Tick(IReadOnlyList<AgentEvent> batch)
    {
        RecordEvents(batch);
        foreach (var slot in slots)
        {
            if (slot.Unloaded) continue;
            var frame = slot.Agent.CurrentFrame;
            string? key = null;
            if (frame.HasImage)
            {
                key = frame.Animation + "/" + frame.Frame + (frame.Mouth is { } m ? "/" + (int)m : "");
                if (!slot.Images.ContainsKey(key)) slot.Images[key] = Compose(slot.Agent);
            }
            var sample = Obj(("agent", slot.Id), ("animation", frame.Animation), ("frame", frame.Frame),
                ("mouth", frame.Mouth is { } shape ? (long)(int)shape : null), ("blank", frame.Blank), ("visible", frame.Visible),
                ("x", Milli(frame.Position.X)), ("y", Milli(frame.Position.Y)), ("image", key));
            string text = Serialize(sample);
            if (slot.Shown == text) continue;
            slot.Shown = text;
            sample["t"] = Milli(clock.NowMs);
            frames.Add(sample);
        }
    }

    /// <summary>The runtime events of one delivery (a step, or a delivery at T between steps, decision N.4) in delivery order.</summary>
    void RecordEvents(IReadOnlyList<AgentEvent> batch)
    {
        foreach (var e in batch)
            if (slots.FirstOrDefault(s => s.Agent.Id == e.AgentId) is { } slot) events.Add(TraceEvents.Describe(e, slot.Id));
    }

    static string Compose(CharacterAgent agent)
    {
        try { return agent.ComposeFrame() is { } bitmap ? Sha256(bitmap.Pixels) : "none"; }
        catch (Exception ex) when (ConformanceRunner.ErrorCode(ex) is { } code) { return "error:" + code; }
    }

    /// <summary>The canonical script event of CS §16.4 / CF §13.5.</summary>
    void Record(string instance, ScriptEvent e)
    {
        if (e.Type == "script-statement") return;
        if (e.Execution is { } x) executions.TryAdd(x.Id, x);
        if (e.Type == "script-submitted" && SlotOf(e.Agent!) is { } owner) Track(owner, e.Request!);
        var o = Obj(("t", Milli(e.TimeMs)), ("type", e.Type));
        void Add(string key, object? value) => o[key] = value;
        List<object?> Values(IReadOnlyList<ScriptValue>? values) => ListOf((values ?? []).Select(TypedValues.ToTyped));
        object? Source() => e.Source!.Agent is { } agent ? AgentName(agent) : e.Source.Binding;
        List<object?> Stack() => ListOf(e.CallStack!.Select(f => Obj(("procedure", f.Procedure), ("statement", (long?)f.Statement))));
        switch (e.Type)
        {
            case "script-started": Add("execution", (long)e.Execution!.Id); Add("entry", e.Entry); Add("arguments", Values(e.Arguments)); break;
            case "script-submitted":
                Add("execution", (long)e.Execution!.Id); Add("statement", (long?)e.Statement); Add("agent", AgentName(e.Agent!)); Add("request", e.Request!.Id);
                break;
            case "script-request-ended":
                Add("execution", (long)e.Execution!.Id); Add("agent", AgentName(e.Agent!)); Add("request", e.Request!.Id); Add("status", e.Status); Add("code", e.Code);
                break;
            case "script-host-call":
                Add("execution", (long)e.Execution!.Id); Add("statement", (long?)e.Statement); Add("call", (long)e.Call!.Value); Add("object", e.Object);
                Add("member", e.Member); Add("arguments", Values(e.Arguments));
                break;
            case "script-host-result":
                Add("call", (long)e.Call!.Value);
                if (e.ErrorNumber is int number) Add("error", Obj(("number", (long)number)));
                else Add("result", e.Result is { } result ? TypedValues.ToTyped(result) : null);
                break;
            case "script-raised": Add("execution", (long)e.Execution!.Id); Add("event", e.Event); Add("arguments", Values(e.Arguments)); break;
            case "script-event-queued" or "script-event-dropped": Add("event", e.Event); Add("source", Source()); Add("arguments", Values(e.Arguments)); break;
            case "script-event-taken":
                Add("event", e.Event); Add("source", Source()); Add("arguments", Values(e.Arguments)); Add("execution", (long)e.Execution!.Id); Add("by", e.By);
                if (e.By == "wait-for") Add("statement", (long?)e.Statement);
                break;
            case "script-event-removed": Add("event", e.Event); Add("source", Source()); Add("arguments", Values(e.Arguments)); Add("by", e.By); break;
            case "script-error":
                Add("execution", (long)e.Execution!.Id); Add("branch", ListOf(e.Branch!.Select(b => (long)b))); Add("statement", (long?)e.Statement);
                Add("number", (long)e.Error!.Number); Add("source", e.Error.Source); Add("handled", e.Handled); Add("callStack", Stack());
                break;
            case "script-paused": Add("execution", (long)e.Execution!.Id); Add("branch", ListOf(e.Branch!.Select(b => (long)b))); Add("statement", (long?)e.Statement); Add("reason", e.Reason); Add("callStack", Stack()); break;
            case "script-ended":
                Add("execution", (long)e.Execution!.Id); Add("status", e.Status);
                Add("error", e.Error is { } error ? Obj(("number", (long)error.Number), ("statement", (long?)error.Statement)) : null);
                break;
            default: throw new ConformanceException("runner", "Unknown script event " + e.Type);
        }
        if (multi) o["instance"] = instance;
        script.Add(o);
    }

    SortedDictionary<string, object?> Execution(ScriptHostExecution x)
    {
        var o = Obj(("execution", (long)x.Id), ("entry", x.Entry), ("status", x.State.ToString().ToLowerInvariant()),
            ("error", x.Error is { } e ? Obj(("number", (long)e.Number), ("statement", (long?)e.Statement)) : null));
        if (multi) o["instance"] = instances.First(p => ReferenceEquals(p.Value, x.Instance)).Key;
        return o;
    }

    static SortedDictionary<string, object?> Request(Slot slot, AgentRequest r) => Obj(
        ("agent", slot.Id), ("id", r.Id), ("kind", ScriptSession.KindNames[r.Kind]), ("status", r.Status.ToString().ToLowerInvariant()),
        ("reason", TraceEvents.Reason(r.Reason)), ("code", r.FailureCode.Length > 0 ? r.FailureCode : null),
        ("started", r.StartedAtMs is double s ? Milli(s) : null), ("ended", r.EndedAtMs is double e ? Milli(e) : null));

    static SortedDictionary<string, object?> Final(Slot slot)
    {
        if (slot.Unloaded) return Obj(("unloaded", true));
        var a = slot.Agent; var f = a.CurrentFrame;
        return Obj(("visibility", a.Visibility.ToString().ToLowerInvariant()), ("x", Milli(a.Position.X)), ("y", Milli(a.Position.Y)),
            ("idleLevel", a.IdleLevel), ("animation", f.Animation), ("frame", f.Frame), ("blank", f.Blank),
            ("active", a.ActiveRequest?.Id), ("queued", a.QueuedRequests.Count), ("paused", a.IsPaused), ("balloon", a.Balloon.Visible));
    }

    void Played(string agent, string channel, string op, WaveAudio? clip, double offsetMs)
        => audio.Add(clip == null ? Obj(("t", Milli(NowMs)), ("agent", agent), ("channel", channel), ("op", op))
            : Obj(("t", Milli(NowMs)), ("agent", agent), ("channel", channel), ("op", op), ("pcm16", Pcm.Hash(clip)),
                ("duration", Milli(clip.DurationMs)), ("offset", Milli(offsetMs))));

    void Encoded(string agent, EncodedAudio sent, double offsetMs) => audio.Add(Obj(("t", Milli(NowMs)), ("agent", agent), ("channel", "speech"),
        ("op", "play"), ("encoded", Sha256(sent.Data.Span)), ("type", sent.MediaType), ("duration", Milli(sent.DurationMs)), ("offset", Milli(offsetMs))));

    /// <summary>A recording output (CF §6.2 <c>audio</c>): clips started, encoded speech sent (played for its declared duration), and
    /// stops that cut sound still playing.</summary>
    sealed class RecordingSink(ScriptRunSession session, string agent, string channel) : IEncodedAudioSink
    {
        double soundingUntil = -1;
        public void PlayEncoded(EncodedAudio audio, double offsetMs, Action<string> problem)
        {
            session.Encoded(agent, audio, offsetMs);
            soundingUntil = session.NowMs + audio.DurationMs - offsetMs;
        }
        public void Play(WaveAudio clip, double offsetMs)
        {
            session.Played(agent, channel, "play", clip, offsetMs);
            soundingUntil = session.NowMs + clip.DurationMs - offsetMs;
        }
        public void Stop()
        {
            if (soundingUntil > session.NowMs) session.Played(agent, channel, "stop", null, 0);
            soundingUntil = -1;
        }
        public void Dispose() { }
    }
}
