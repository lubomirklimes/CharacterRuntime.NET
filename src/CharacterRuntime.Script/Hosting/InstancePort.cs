using System.Text;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Script.Binding;
using CharacterRuntime.Script.Execution;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script;

/// <summary>
/// The object binding port of one instance (CharacterScript.md §14): the CharacterRuntime adapter (characters, §8), the resource
/// provider (§10.3) and the host capability adapter (host objects, §10.2). Every method runs synchronously inside a statement at the
/// script host's processed time T. Run-time failures are <see cref="ScriptErrorException"/>s with <c>Err.Source</c>.
/// </summary>
internal sealed class InstancePort(ScriptHostInstance instance, ScriptBindings bindings) : IScriptHost
{
    /// <summary>The longest <c>Speak</c>/<c>Think</c> text in UTF-16 code units (the runtime's limit, RT §19; §8.3).</summary>
    public const int MaxTextLength = 4096;

    readonly ScriptHost host = instance.Host;
    readonly Dictionary<CharacterAgent, CharacterHandle> characters = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<string, CharacterHandle> loaded = new(StringComparer.Ordinal);
    readonly Dictionary<string, int> loads = new(StringComparer.Ordinal);
    readonly Dictionary<string, ResourceHandle> resources = new(StringComparer.Ordinal);
    readonly Dictionary<string, HostObjectHandle> hostObjects = new(StringComparer.Ordinal);

    public double Now => host.ProcessedTime;
    /// <summary>The instance's string limit in scalar values (§17): longer host strings are refused (decision N.7).</summary>
    public int MaxStringLength => instance.Engine.Limits.MaxStringLength;
    public int NextExecutionId() => host.NextExecutionId();

    // ─────────────────────────────────────────── bindings ───────────────────────────────────────────

    public void BindHostObjects()
    {
        // one handle per object identity (decision N.9): an object bound under two names is one object for leases, events and
        // Err.Source (the first binding name in binding order)
        var byTarget = new Dictionary<ScriptHostObject, HostObjectHandle>(ReferenceEqualityComparer.Instance);
        foreach (var (name, target) in bindings.HostObjects)
        {
            if (!byTarget.TryGetValue(target, out var handle))
            {
                byTarget[target] = handle = new HostObjectHandle(name, target);
                target.Bind(instance, handle);
            }
            hostObjects[name] = handle;
        }
    }

    public void UnbindHostObjects()
    {
        foreach (var handle in hostObjects.Values.Distinct()) handle.Target.Unbind(instance);
    }

    /// <summary>The instance's handle of an agent (host-bound or script-owned and loaded), or null.</summary>
    public CharacterHandle? HandleOf(CharacterAgent agent) => characters.TryGetValue(agent, out var h) && !h.Unloaded ? h : null;

    // ─────────────────────────────────────────── observations (§16.4) ───────────────────────────────────────────

    public void Observe(ScriptObservation observation)
    {
        host.Poll();
        double t = host.ProcessedTime;
        ScriptEvent e = observation switch
        {
            ScriptStarted s => new() { Type = "script-started", TimeMs = t, Instance = instance, Execution = instance.Wrap(s.Execution), Entry = s.Entry, Arguments = s.Arguments },
            ScriptStatementTraced s => new() { Type = "script-statement", TimeMs = t, Instance = instance, Execution = instance.Wrap(s.Execution), Statement = s.Statement, Branch = s.Branch },
            ScriptRaised s => new() { Type = "script-raised", TimeMs = t, Instance = instance, Execution = instance.Wrap(s.Execution), Event = s.Event, Arguments = s.Arguments },
            ScriptEventQueued s => new() { Type = s.Dropped ? "script-event-dropped" : "script-event-queued", TimeMs = t, Instance = instance, Event = s.Event, Source = Source(s.Source), Arguments = s.Arguments },
            ScriptEventTaken s => new()
            {
                Type = "script-event-taken", TimeMs = t, Instance = instance, Event = s.Event, Source = Source(s.Source), Arguments = s.Arguments,
                Execution = instance.Wrap(s.Execution), By = s.ByHandler ? "handler" : "wait-for", Statement = s.ByHandler ? null : s.Statement,
            },
            ScriptEventRemoved s => new() { Type = "script-event-removed", TimeMs = t, Instance = instance, Event = s.Event, Source = Source(s.Source), Arguments = s.Arguments, By = s.ByEnd ? "end" : "rebinding" },
            ScriptErrorRaised s => new()
            {
                Type = "script-error", TimeMs = t, Instance = instance, Execution = instance.Wrap(s.Execution), Error = ScriptHostExecution.Map(s.Error),
                Statement = s.Error.Statement < 0 ? null : s.Error.Statement, Branch = s.Error.Branch, Handled = s.Handled,
                CallStack = [.. s.Error.CallStack.Select(ScriptHostExecution.Frame)],
            },
            ScriptPaused s => new()
            {
                Type = "script-paused", TimeMs = t, Instance = instance, Execution = instance.Wrap(s.Execution), Branch = s.Branch, Statement = s.Statement,
                Reason = ScriptDebugFacts.ReasonText(s.Reason), CallStack = [.. s.CallStack.Select(ScriptHostExecution.Frame)],
            },
            ScriptEnded s => new()
            {
                Type = "script-ended", TimeMs = t, Instance = instance, Execution = instance.Wrap(s.Execution), Status = Status(s.Status),
                Error = s.Error is { } error ? ScriptHostExecution.Map(error) : null,
            },
            _ => throw new InvalidOperationException("Unknown observation " + observation.GetType().Name),
        };
        // Decision N.6: the execution's Completion is set before listeners hear script-ended.
        if (observation is ScriptEnded ended) instance.Wrap(ended.Execution).Finished();
        instance.Emit(e);
    }

    static ScriptEventSource Source(ScriptObject source) => source switch
    {
        CharacterHandle c => new ScriptEventSource(c.Agent, null),
        _ => new ScriptEventSource(null, source.SourceName),
    };

    static string Status(ScriptExecutionStatus status) => status switch
    {
        ScriptExecutionStatus.Running => "running", ScriptExecutionStatus.Completed => "completed", ScriptExecutionStatus.Failed => "failed",
        ScriptExecutionStatus.Ended => "ended", _ => "cancelled",
    };

    // ─────────────────────────────────────────── characters (§8.1, §8.2) ───────────────────────────────────────────

    public ScriptObject HostCharacter(ScriptCallContext context, string name)
    {
        if (!bindings.Characters.TryGetValue(name, out var agent) || !host.AgentHost.Agents.Contains(agent))
            throw new ScriptErrorException(ScriptErrors.CharacterUnavailable, null, name);
        if (!characters.TryGetValue(agent, out var handle)) characters[agent] = handle = new CharacterHandle(agent, name, hostBound: true);
        return handle;
    }

    /// <summary><c>LoadCharacter(id)</c> (§8.1): the same handle while loaded; a new agent from the resolver, hidden at (0, 0); error 1031
    /// when the resolver does not have it or it cannot be loaded; 1050 when the instance already holds the limit of script-owned
    /// characters (counted while loaded).</summary>
    public ScriptObject LoadCharacter(ScriptCallContext context, string id)
    {
        if (loaded.TryGetValue(id, out var existing)) return existing;
        if (loaded.Count >= instance.Engine.Limits.MaxCharactersPerInstance) throw new ScriptErrorException(ScriptErrors.LimitExceeded, null, id);
        ICharacterSource? source;
        try { source = bindings.Resolver?.Characters?.Invoke(id); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { source = null; }
        if (source is null) throw new ScriptErrorException(ScriptErrors.CharacterUnavailable, null, id);
        var options = (host.CharacterOptions?.Invoke(id) ?? new AgentOptions()) with
        {
            InitialVisibility = AgentVisibility.Hidden, InitialPosition = new AgentPoint(0, 0), Name = id,
        };
        // the resolver or the options callback cancelled the execution or disposed the instance or the host (§9.6, §9.7): no character
        // is loaded for it (it would outlive the instance's unloading)
        context.Branch.ThrowIfCancelled();
        CharacterAgent agent;
        try { agent = host.AgentHost.Create(source, options); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { throw new ScriptErrorException(ScriptErrors.CharacterUnavailable, null, id); }
        var handle = new CharacterHandle(agent, id, hostBound: false);
        characters[agent] = handle;
        loaded[id] = handle;
        loads[id] = loads.GetValueOrDefault(id) + 1;
        host.OnCharacterLoaded(new ScriptCharacterLoadedEventArgs(instance, id, agent));
        return handle;
    }

    /// <summary>How many times the instance has loaded <paramref name="id"/> (1 for the first load).</summary>
    public int LoadNumber(string id) => loads.GetValueOrDefault(id);

    /// <summary><c>Unload</c> (§8.2): error 5 for a host-bound character; otherwise the instance's requests of the character are cancelled
    /// (without error in the unloading execution, 1020 in others) and the agent is removed from the agent host.</summary>
    public void Unload(ScriptCallContext context, ScriptObject character)
    {
        var handle = Character(character);
        if (handle.HostBound) throw new ScriptErrorException(ScriptErrors.InvalidProcedureCall, null, handle.SourceName);
        var mine = host.LiveRequests.Where(r => ReferenceEquals(r.Instance, instance) && ReferenceEquals(r.Character, handle)).ToList();
        foreach (var r in mine) if (!r.Request.IsTerminal && ReferenceEquals(r.Execution.Engine, context.Execution)) r.OwnCancel = true;
        foreach (var r in mine) r.Request.Cancel();
        host.AfterRuntimeCall();
        UnloadOwned(handle);
    }

    void UnloadOwned(CharacterHandle handle)
    {
        handle.Unloaded = true;
        loaded.Remove(handle.SourceName);
        characters.Remove(handle.Agent);
        host.AgentHost.Unload(handle.Agent);
        host.AfterRuntimeCall();
        host.OnCharacterUnloaded(new ScriptCharacterLoadedEventArgs(instance, handle.SourceName, handle.Agent));
    }

    /// <summary>The character of a handle; error 1031 once it is unloaded (by the script or, for a host-bound one, by the host).</summary>
    CharacterHandle Character(ScriptObject target)
    {
        var handle = (CharacterHandle)target;
        if (handle.Unloaded || !host.AgentHost.Agents.Contains(handle.Agent))
            throw new ScriptErrorException(ScriptErrors.CharacterUnavailable, null, handle.SourceName);
        return handle;
    }

    // ─────────────────────────────────────────── resources (§10.3) ───────────────────────────────────────────

    public ScriptObject LoadResource(ScriptCallContext context, string id)
    {
        if (resources.TryGetValue(id, out var existing)) return existing;
        var resource = Resolve(id);
        var handle = new ResourceHandle(resource);
        resources[id] = handle;
        return handle;
    }

    ScriptResource Resolve(string id)
    {
        ScriptResource? resource;
        try { resource = bindings.Resolver?.Resources?.Invoke(id); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { resource = null; }
        return resource ?? throw new ScriptErrorException(ScriptErrors.ResourceNotFound, null, id);
    }

    static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary><c>LoadResString(id)</c>: the UTF-8 text of a <c>text/plain</c> or <c>text/markdown</c> resource (a leading byte-order
    /// mark is not part of the text); 1040, 1041, 1042 (the length limit, error 14, is the engine's).</summary>
    public string LoadResString(ScriptCallContext context, string id)
    {
        var resource = resources.TryGetValue(id, out var h) ? h.Resource : Resolve(id);
        if (!IsType(resource, "text/plain") && !IsType(resource, "text/markdown")) throw new ScriptErrorException(ScriptErrors.ResourceTypeMismatch, null, id);
        var bytes = Bytes(resource).Span;
        if (bytes.StartsWith("\uFEFF"u8)) bytes = bytes[3..];   // EF BB BF
        try { return StrictUtf8.GetString(bytes); }
        catch (DecoderFallbackException) { throw new ScriptErrorException(ScriptErrors.ResourceInvalid, null, id); }
    }

    static bool IsType(ScriptResource r, string type) => string.Equals(r.MediaType, type, StringComparison.OrdinalIgnoreCase);

    /// <summary>The resource's bytes: any exception of the read function is error 1042 (decision N.10), except host API misuse.</summary>
    static ReadOnlyMemory<byte> Bytes(ScriptResource resource)
    {
        HostMisuse.Reset();
        try { return resource.Read(); }
        catch (Exception ex) when (ex is not OutOfMemoryException && !HostMisuse.Is(ex)) { throw new ScriptErrorException(ScriptErrors.ResourceInvalid, null, resource.Id); }
    }

    // ─────────────────────────────────────────── host objects (§10.2) ───────────────────────────────────────────

    public ScriptObject HostObject(ScriptCallContext context, string name, string interfaceName) =>
        hostObjects.TryGetValue(name, out var handle) ? handle : throw new ScriptErrorException(ScriptErrors.CharacterUnavailable, null, name);

    // ─────────────────────────────────────────── properties ───────────────────────────────────────────

    public ScriptValue GetProperty(ScriptCallContext context, ScriptObject target, ObjectMember member)
    {
        switch (target)
        {
            case ResourceHandle r:
                // strings from the host longer than the instance's string limit are error 1060 (§10.1, decision N.7)
                return HostValues.Convert(ScriptValue.FromString(member.Resource == ResourceMember.Name ? r.Resource.Id : r.Resource.MediaType),
                    ScriptScalarType.String, MaxStringLength) ?? throw new ScriptErrorException(ScriptErrors.HostCallFailed);
            case HostObjectHandle o:
                {
                    var accessors = o.Target.PropertyOf(member.Name) ?? throw new ScriptErrorException(ScriptErrors.NotSupportedMember, null, o.SourceName);
                    ScriptValue? value;
                    HostMisuse.Reset();
                    try { value = HostValues.Convert(accessors.Get(), member.Host!.Type!.Value, MaxStringLength); }
                    catch (Exception ex) when (ex is not OutOfMemoryException && !HostMisuse.Is(ex)) { value = null; }
                    return value ?? throw new ScriptErrorException(ScriptErrors.HostCallFailed, null, o.SourceName);
                }
        }
        var handle = Character(target);
        var agent = handle.Agent;
        // A Double property value that is not finite (e.g. Width after Scale = 1E+307) is an overflow (error 6, DECISIONS N.5).
        ScriptValue Number(double value) => double.IsFinite(value) ? ScriptValue.FromDouble(value) : throw new ScriptErrorException(ScriptErrors.Overflow, null, handle.SourceName);
        return member.Character switch
        {
            CharacterMember.Name => ScriptValue.FromString(handle.SourceName),
            CharacterMember.Left => Number(agent.Position.X),
            CharacterMember.Top => Number(agent.Position.Y),
            CharacterMember.Width => Number(agent.Info.Width * agent.Scale),
            CharacterMember.Height => Number(agent.Info.Height * agent.Scale),
            CharacterMember.Scale => Number(agent.Scale),
            CharacterMember.Visible => ScriptValue.FromBoolean(agent.Visibility is AgentVisibility.Showing or AgentVisibility.Visible),
            CharacterMember.IdleEnabled => ScriptValue.FromBoolean(agent.IdleEnabled),
            CharacterMember.SoundEffectsEnabled => ScriptValue.FromBoolean(agent.SoundEffects),
            CharacterMember.SpeechEnabled => ScriptValue.FromBoolean(agent.SpeechEnabled ?? agent.Info.HasTts),
            CharacterMember.BalloonEnabled => ScriptValue.FromBoolean(agent.BalloonEnabled),
            _ => throw new InvalidOperationException($"{member.Name} is not a character property."),
        };
    }

    public void SetProperty(ScriptCallContext context, ScriptObject target, ObjectMember member, ScriptValue value)
    {
        if (target is HostObjectHandle o)
        {
            var setter = o.Target.PropertyOf(member.Name)?.Set ?? throw new ScriptErrorException(ScriptErrors.NotSupportedMember, null, o.SourceName);
            HostMisuse.Reset();
            try { setter(value); }
            catch (Exception ex) when (ex is not OutOfMemoryException && !HostMisuse.Is(ex)) { throw new ScriptErrorException(ScriptErrors.HostCallFailed, null, o.SourceName); }
            return;
        }
        var handle = Character(target);
        var agent = handle.Agent;
        try
        {
            switch (member.Character)
            {
                case CharacterMember.Left: agent.SetPosition(value.AsDouble, agent.Position.Y); break;
                case CharacterMember.Top: agent.SetPosition(agent.Position.X, value.AsDouble); break;
                case CharacterMember.Scale: agent.Scale = value.AsDouble; break;
                case CharacterMember.IdleEnabled: agent.IdleEnabled = value.AsBoolean; break;
                case CharacterMember.SoundEffectsEnabled: agent.SoundEffects = value.AsBoolean; break;
                case CharacterMember.SpeechEnabled: agent.SpeechEnabled = value.AsBoolean; break;
                case CharacterMember.BalloonEnabled: agent.BalloonEnabled = value.AsBoolean; break;
                default: throw new InvalidOperationException($"{member.Name} is not a writable character property.");
            }
        }
        catch (ArgumentException) { throw new ScriptErrorException(ScriptErrors.InvalidProcedureCall, null, handle.SourceName); }
        catch (ObjectDisposedException) { throw new ScriptErrorException(ScriptErrors.CharacterUnavailable, null, handle.SourceName); }
        host.AfterRuntimeCall();
    }

    // ─────────────────────────────────────────── methods ───────────────────────────────────────────

    public ScriptOperation Invoke(ScriptCallContext context, ScriptObject target, ObjectMember member, IReadOnlyList<object?> arguments) => target switch
    {
        HostObjectHandle o => CallHost(context, o, member, arguments),
        _ => CallCharacter(context, Character(target), member, arguments),
    };

    ScriptOperation CallCharacter(ScriptCallContext context, CharacterHandle handle, ObjectMember member, IReadOnlyList<object?> args)
    {
        var agent = handle.Agent;
        string source = handle.SourceName;
        string Text(int i) => ((ScriptValue)args[i]!).AsString;
        bool Flag(int i) => args[i] is ScriptValue v && v.AsBoolean;
        double Number(int i) => ((ScriptValue)args[i]!).AsDouble;
        switch (member.Character)
        {
            case CharacterMember.Stop: AsOwner(handle, context, () => agent.StopAll(RequestKind.StopAllDefault)); return ScriptOperation.Done();
            case CharacterMember.StopAll: AsOwner(handle, context, () => agent.StopAll(RequestKind.All)); return ScriptOperation.Done();
            case CharacterMember.DismissBalloon:
                Guard(handle, agent.DismissBalloon);
                host.AfterRuntimeCall();
                return ScriptOperation.Done();
        }
        bool interrupt = member.Character switch
        {
            CharacterMember.Play or CharacterMember.PlayState or CharacterMember.Think => Flag(1),
            CharacterMember.Speak => Flag(3),
            _ => false,
        };
        if (member.Character is CharacterMember.Speak or CharacterMember.Think && Text(0).Length > MaxTextLength)
            throw new ScriptErrorException(ScriptErrors.InvalidProcedureCall, null, source);
        if (member.Character == CharacterMember.Wait && ((ScriptValue)args[0]!).AsLong is < 0 or > CharacterAgent.MaxWaitMs)
            throw new ScriptErrorException(ScriptErrors.InvalidProcedureCall, null, source);
        Func<AgentRequest> submit = member.Character switch
        {
            CharacterMember.Show => () => agent.Show(Flag(0)),
            CharacterMember.Hide => () => agent.Hide(Flag(0)),
            CharacterMember.Play => () => agent.Play(Text(0), interrupt),
            CharacterMember.PlayState => () => agent.PlayState(Text(0), interrupt),
            CharacterMember.Think => () => agent.Think(Text(0), interrupt),
            CharacterMember.MoveTo => () => agent.MoveTo(Number(0), Number(1), args[2] is ScriptValue speed ? speed.AsDouble : null),
            CharacterMember.GestureAt => () => agent.GestureAt(Number(0), Number(1)),
            CharacterMember.Wait => () => agent.Wait(((ScriptValue)args[0]!).AsLong),
            CharacterMember.Speak => SpeakSubmission(agent, Text(0), args[1] as ResourceHandle, args[2] is ScriptValue b ? b.AsBoolean : null, interrupt),
            _ => throw new InvalidOperationException($"{member.Name} is not a character method."),
        };
        AgentRequest request = null!;
        if (interrupt) AsOwner(handle, context, () => request = Submit(handle, submit));
        else request = Submit(handle, submit);

        var execution = instance.Wrap(context.Execution);
        var record = host.Track(request, handle, instance, execution, context.Branch, context.Statement, member.Character == CharacterMember.PlayState);
        var operation = new ScriptOperation();
        record.Operation = operation;
        operation.Abandoned = () =>
        {
            if (!request.IsTerminal) { record.OwnCancel = true; request.Cancel(); }
            host.AfterRuntimeCall();
        };
        instance.Emit(new ScriptEvent
        {
            Type = "script-submitted", TimeMs = host.ProcessedTime, Instance = instance, Execution = execution, Statement = context.Statement,
            Branch = context.Branch.BranchPath, Agent = agent, Request = request,
        });
        host.AfterRuntimeCall();
        return operation;
    }

    /// <summary><c>Speak … Audio:=</c> (§8.3, §10.3): WAV as recorded speech (RT §16.1), MP3 as encoded audio with the declared duration
    /// (R3, RT §16.5); another type is 1041, an invalid entry 1042.</summary>
    static Func<AgentRequest> SpeakSubmission(CharacterAgent agent, string text, ResourceHandle? audio, bool? balloon, bool interrupt)
    {
        var options = new SpeakOptions(balloon, interrupt);
        if (audio is null) return () => agent.Speak(text, options);
        var resource = audio.Resource;
        if (IsType(resource, "audio/wav"))
        {
            WaveAudio wave;
            try { wave = WaveAudio.Read(Bytes(resource).Span); }
            catch (Exception ex) when (ex is not (OutOfMemoryException or ScriptErrorException)) { throw new ScriptErrorException(ScriptErrors.ResourceInvalid, null, resource.Id); }
            return () => agent.Speak(new SpeechContent(text, wave), options);
        }
        if (IsType(resource, EncodedAudio.Mpeg))
        {
            var bytes = Bytes(resource);
            EncodedAudio encoded;
            try { encoded = new EncodedAudio(bytes.Span, EncodedAudio.Mpeg, resource.DurationMs!.Value); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { throw new ScriptErrorException(ScriptErrors.ResourceInvalid, null, resource.Id); }
            return () => agent.Speak(text, encoded, options);
        }
        throw new ScriptErrorException(ScriptErrors.ResourceTypeMismatch, null, resource.Id);
    }

    static AgentRequest Submit(CharacterHandle handle, Func<AgentRequest> submit)
    {
        try { return submit(); }
        catch (ObjectDisposedException) { throw new ScriptErrorException(ScriptErrors.CharacterUnavailable, null, handle.SourceName); }
        catch (ArgumentException) { throw new ScriptErrorException(ScriptErrors.InvalidProcedureCall, null, handle.SourceName); }
    }

    static void Guard(CharacterHandle handle, Action action)
    {
        try { action(); }
        catch (ObjectDisposedException) { throw new ScriptErrorException(ScriptErrors.CharacterUnavailable, null, handle.SourceName); }
    }

    /// <summary><c>Stop</c>, <c>StopAll</c> and <c>Interrupt:=True</c> act on the whole agent (§8.2, §8.3): the requests of the same
    /// execution they end continue their waiters without error; those of other executions and of the host raise 1020.</summary>
    void AsOwner(CharacterHandle handle, ScriptCallContext context, Action action)
    {
        var mine = host.LiveRequests.Where(r => ReferenceEquals(r.Character.Agent, handle.Agent) && ReferenceEquals(r.Execution.Engine, context.Execution) && !r.OwnCancel).ToList();
        foreach (var r in mine) r.OwnCancel = true;
        try { Guard(handle, action); }
        finally
        {
            foreach (var r in mine) if (!r.Request.IsTerminal) r.OwnCancel = false;
        }
        host.AfterRuntimeCall();
    }

    /// <summary>A host method call (§10.2): numbered per script host, reported (<c>script-host-call</c>, then <c>script-host-result</c> when
    /// it completes), completed inside the handler or later as host input; an absent optional member is error 438.</summary>
    ScriptOperation CallHost(ScriptCallContext context, HostObjectHandle target, ObjectMember member, IReadOnlyList<object?> args)
    {
        var description = member.Host!;
        var handler = target.Target.MethodOf(description.Name);
        if (handler is null) return ScriptOperation.Error(ScriptErrors.NotSupportedMember, target.SourceName);
        var values = args.Select((a, i) => a is ScriptValue v ? v : description.Parameters[i].Default ?? throw new InvalidOperationException("A host argument is missing.")).ToArray();
        int number = host.NextCallNumber();
        var execution = instance.Wrap(context.Execution);
        instance.Emit(new ScriptEvent
        {
            Type = "script-host-call", TimeMs = host.ProcessedTime, Instance = instance, Execution = execution, Statement = context.Statement,
            Branch = context.Branch.BranchPath, Call = number, Object = target.SourceName, Member = description.Name, Arguments = values,
        });
        var call = new ScriptHostCall(host, number, target.SourceName, description, values, MaxStringLength);
        // a failing handler is error 1060; host API misuse inside it propagates as misuse (decision N.11)
        HostMisuse.Reset();
        try { handler(call); }
        catch (Exception ex) when (ex is not OutOfMemoryException && !HostMisuse.Is(ex)) { call.HandlerFailed(); }
        var operation = new ScriptOperation();
        if (call.EndHandler((result, error) => Complete(operation, number, target.SourceName, result, error)))
        {
            Complete(operation, number, target.SourceName, call.SyncResult, call.SyncError);
            return operation;
        }
        operation.Abandoned = call.Abandon;
        return operation;
    }

    void Complete(ScriptOperation operation, int number, string binding, ScriptValue? result, int? error)
    {
        if (!operation.IsPending || instance.IsDisposed) return;
        instance.Emit(new ScriptEvent
        {
            Type = "script-host-result", TimeMs = host.ProcessedTime, Instance = instance, Call = number,
            Result = error is null ? result : null, ErrorNumber = error,
        });
        if (error is int n) operation.Fail(n, binding);
        else operation.Complete(result);
    }

    // ─────────────────────────────────────────── events and lifetime ───────────────────────────────────────────

    public void RaiseEvent(ScriptCallContext context, EventSymbol @event, IReadOnlyList<ScriptValue> arguments) =>
        instance.Raise(instance.Wrap(context.Execution), @event.Name, arguments);

    public void ExecutionFinished(ScriptExecution execution)
    {
        if (execution.Status != ScriptExecutionStatus.Completed)
            host.CancelOwned(host.LiveRequests.Where(r => ReferenceEquals(r.Execution.Engine, execution)));
        instance.Forget(execution);
    }

    public void BranchCancelled(ScriptFiber branch) =>
        host.CancelOwned(host.LiveRequests.Where(r => ReferenceEquals(r.Branch, branch) || branch.IsAncestorOf(r.Branch)));

    public void InstanceEnded(ScriptInstance ended)
    {
        host.CancelOwned(host.LiveRequests.Where(r => ReferenceEquals(r.Instance, instance)));
        foreach (var handle in loaded.Values.ToArray()) UnloadOwned(handle);
    }
}
