using CharacterRuntime.Script.Execution;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script;

/// <summary>
/// A host object (CharacterScript.md §10.2): application functionality a script reaches through <c>HostObject("name")</c>, described by
/// an interface. The host implements the interface's methods (<see cref="Method"/>) and properties (<see cref="Property"/>); a member
/// marked optional may be left out (calling it is error 438). Every required member must be implemented before the object is bound at
/// <c>createInstance</c>. <see cref="RaiseEvent"/> delivers an event to every instance the object is bound to, as host input (§9.3).
/// Members are matched ignoring case, as the script matches them. Not thread-safe except <see cref="RaiseEvent"/> and the completion of
/// a <see cref="ScriptHostCall"/>, which may be called from any thread.
/// </summary>
public sealed class ScriptHostObject
{
    readonly Dictionary<string, Action<ScriptHostCall>> methods = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, (Func<ScriptValue> Get, Action<ScriptValue>? Set)> properties = new(StringComparer.OrdinalIgnoreCase);
    readonly List<(ScriptHostInstance Instance, HostObjectHandle Handle)> bindings = [];
    readonly object gate = new();

    public ScriptHostObject(ScriptInterfaceDescription description)
    {
        ArgumentNullException.ThrowIfNull(description);
        Interface = description;
    }

    public ScriptInterfaceDescription Interface { get; }

    /// <summary>Implements the <c>sub</c> or <c>function</c> <paramref name="name"/>. The handler is called synchronously inside the
    /// script's statement, at the script host's processed time; it completes the call there or later (§10.2, a blocking point).</summary>
    public ScriptHostObject Method(string name, Action<ScriptHostCall> handler)
    {
        ArgumentNullException.ThrowIfNull(name); ArgumentNullException.ThrowIfNull(handler);
        var member = Interface.Member(name);
        if (member is null || member.Kind == ScriptInterfaceMemberKind.Property)
            throw new ArgumentException($"The interface {Interface.Name} has no method {name}.", nameof(name));
        methods[member.Name] = handler;
        return this;
    }

    /// <summary>Implements the property <paramref name="name"/>: reads and writes are synchronous (§10.2). A <c>readwrite</c> property
    /// needs <paramref name="set"/>.</summary>
    public ScriptHostObject Property(string name, Func<ScriptValue> get, Action<ScriptValue>? set = null)
    {
        ArgumentNullException.ThrowIfNull(name); ArgumentNullException.ThrowIfNull(get);
        var member = Interface.Member(name);
        if (member is null || member.Kind != ScriptInterfaceMemberKind.Property)
            throw new ArgumentException($"The interface {Interface.Name} has no property {name}.", nameof(name));
        if (member.IsWritable && set is null) throw new ArgumentException($"The property {name} is readwrite: it needs a setter.", nameof(set));
        properties[member.Name] = (get, set);
        return this;
    }

    /// <summary>Raises the interface event <paramref name="name"/> to every instance this object is bound to (§9.5 "Multiple instances").
    /// The arguments are converted to the event's parameter types as for assignment (§6.2); a missing event, a wrong number of arguments or
    /// a value that does not convert is misuse. Each instance queues the event at the next <c>settle</c> of its script host, stamped with
    /// the host's processed time.</summary>
    public void RaiseEvent(string name, params ScriptValue[] arguments)
    {
        ArgumentNullException.ThrowIfNull(name); ArgumentNullException.ThrowIfNull(arguments);
        var e = Interface.Event(name) ?? throw HostMisuse.Raise(new ArgumentException($"The interface {Interface.Name} has no event {name}.", nameof(name)));
        if (arguments.Length != e.Parameters.Count) throw HostMisuse.Raise(new ArgumentException($"The event {e.Name} takes {e.Parameters.Count} arguments.", nameof(arguments)));
        (ScriptHostInstance Instance, HostObjectHandle Handle)[] targets;
        lock (gate) targets = [.. bindings];
        // a String longer than the string limit of an instance the event goes to is misuse (decision N.7)
        int maxLength = targets.Length == 0 ? ScalarText.MaxLength : targets.Min(t => t.Instance.Port.MaxStringLength);
        var values = new ScriptValue[arguments.Length];
        for (int i = 0; i < values.Length; i++)
        {
            if (arguments[i].Type == ScriptScalarType.String && ScalarText.Length(arguments[i].AsString) > maxLength)
                throw HostMisuse.Raise(new ArgumentException($"Argument {i + 1} of {e.Name} is longer than the string limit ({maxLength} scalar values).", nameof(arguments)));
            values[i] = HostValues.Convert(arguments[i], e.Parameters[i].Type, maxLength)
                ?? throw HostMisuse.Raise(new ArgumentException($"Argument {i + 1} of {e.Name} does not convert to {e.Parameters[i].Type}.", nameof(arguments)));
        }
        foreach (var (instance, handle) in targets) instance.Host.Enqueue(() => instance.DeliverEvent(handle, e.Name, values));
    }

    internal Action<ScriptHostCall>? MethodOf(string name) => methods.GetValueOrDefault(name);
    internal (Func<ScriptValue> Get, Action<ScriptValue>? Set)? PropertyOf(string name) => properties.TryGetValue(name, out var p) ? p : null;

    /// <summary>Misuse unless every required member is implemented (checked at <c>createInstance</c>).</summary>
    internal void CheckImplemented(string binding)
    {
        foreach (var m in Interface.Members)
        {
            if (m.IsOptional) continue;
            bool present = m.Kind == ScriptInterfaceMemberKind.Property ? properties.ContainsKey(m.Name) : methods.ContainsKey(m.Name);
            if (!present) throw new ArgumentException($"The host object '{binding}' does not implement the required member {Interface.Name}.{m.Name}.");
        }
    }

    internal void Bind(ScriptHostInstance instance, HostObjectHandle handle) { lock (gate) bindings.Add((instance, handle)); }
    internal void Unbind(ScriptHostInstance instance) { lock (gate) bindings.RemoveAll(b => ReferenceEquals(b.Instance, instance)); }
    internal int BindingCount { get { lock (gate) return bindings.Count; } }
}

/// <summary>
/// One call of a host method (CharacterScript.md §10.2), handed to the method's handler. Complete it with <see cref="Complete"/> (a
/// <c>function</c> needs a value that converts to its declared type and, a String, fits the instance's string limit; another value fails
/// the call with error 1060, decision N.7) or
/// <see cref="Fail"/> (20,000–29,999, or no number: 1060) — inside the handler (the statement continues at once) or later, from any
/// thread (the statement resumes in the script host's next <c>settle</c>). <see cref="Cancellation"/> is signalled when the script
/// abandons the call (§9.6); a completion after that, and every completion after the first, is ignored.
/// </summary>
public sealed class ScriptHostCall
{
    readonly ScriptHost host;
    readonly ScriptInterfaceMember member;
    readonly int maxStringLength;
    readonly CancellationTokenSource cancellation = new();
    readonly object gate = new();
    bool completed, inside = true;
    Action<ScriptValue?, int?>? deferred;

    internal ScriptHostCall(ScriptHost host, int number, string binding, ScriptInterfaceMember member, IReadOnlyList<ScriptValue> arguments,
        int maxStringLength)
    {
        this.host = host; this.member = member; this.maxStringLength = maxStringLength;
        Number = number; Binding = binding; Arguments = arguments;
        Cancellation = cancellation.Token;
    }

    /// <summary>The call number (1, 2, … per script host, §16.4).</summary>
    public int Number { get; }
    /// <summary>The binding name of the object.</summary>
    public string Binding { get; }
    /// <summary>The member in its declared spelling.</summary>
    public string Member => member.Name;
    /// <summary>The arguments, converted to the parameter types, defaults filled.</summary>
    public IReadOnlyList<ScriptValue> Arguments { get; }
    public CancellationToken Cancellation { get; }
    public bool IsCompleted { get { lock (gate) return completed; } }

    /// <summary>Completes the call (a <c>sub</c> ignores <paramref name="result"/>).</summary>
    public void Complete(ScriptValue? result = null) => Finish(result, null);

    /// <summary>Fails the call with a host error 20,000–29,999, or without a number (error 1060).</summary>
    public void Fail(int? number = null)
    {
        if (number is not null and not (>= 20_000 and <= 29_999))
            throw HostMisuse.Raise(new ArgumentOutOfRangeException(nameof(number), "Host errors are 20,000 to 29,999 (CharacterScript.md §10.2)."));
        Finish(null, number ?? ScriptErrors.HostCallFailed);
    }

    /// <summary>The value or the error of a completion, as the script sees it: a function result that does not convert is error 1060.</summary>
    (ScriptValue? Result, int? Error) Outcome(ScriptValue? result, int? error)
    {
        if (error is not null) return (null, error);
        if (member.Kind != ScriptInterfaceMemberKind.Function) return (null, null);
        return result is { } value && HostValues.Convert(value, member.Type!.Value, maxStringLength) is { } converted ? (converted, null) : (null, ScriptErrors.HostCallFailed);
    }

    void Finish(ScriptValue? result, int? error)
    {
        Action<ScriptValue?, int?>? later;
        lock (gate)
        {
            if (completed) return;
            completed = true;
            (result, error) = Outcome(result, error);
            if (inside) { SyncResult = result; SyncError = error; return; }
            later = deferred;
        }
        var (r, e) = (result, error);
        host.Enqueue(() => later?.Invoke(r, e));
    }

    // ---- the script host's side ----
    internal ScriptValue? SyncResult { get; private set; }
    internal int? SyncError { get; private set; }

    /// <summary>The handler returned: from now on a completion is host input applied by <paramref name="apply"/> at the next settle.
    /// Returns true when the call completed inside the handler.</summary>
    internal bool EndHandler(Action<ScriptValue?, int?> apply)
    {
        lock (gate) { inside = false; deferred = apply; return completed; }
    }

    /// <summary>The handler threw: a host failure (error 1060) unless it completed before throwing.</summary>
    internal void HandlerFailed() => Finish(null, ScriptErrors.HostCallFailed);

    /// <summary>The script abandoned the call: signal cancellation; later completions are ignored.</summary>
    internal void Abandon()
    {
        lock (gate) { if (completed) return; completed = true; deferred = null; }
        cancellation.Cancel();
    }
}

/// <summary>
/// Misuse of the script host API (decision N.11): a host callback (a host method handler, a property accessor) that misuses the API —
/// a reentrant <see cref="ScriptHost.Advance"/>, an invalid <see cref="ScriptHostObject.RaiseEvent"/> — makes the misuse propagate out
/// of the script host instead of failing the script's call with error 1060. The mark is per thread: callbacks run on the host's thread.
/// </summary>
internal static class HostMisuse
{
    [ThreadStatic] static Exception? last;

    /// <summary>Marks <paramref name="exception"/> as host misuse and returns it for throwing.</summary>
    public static T Raise<T>(T exception) where T : Exception { last = exception; return exception; }

    /// <summary>Clears the mark before a callback runs.</summary>
    public static void Reset() => last = null;

    /// <summary>True when <paramref name="exception"/>, which escaped a callback, is host API misuse.</summary>
    public static bool Is(Exception exception) => ReferenceEquals(exception, last);
}

/// <summary>Host values converted to a declared scalar type as for assignment (§6.2, §10.2): numbers to any numeric type (overflow →
/// no value), Strings and Booleans only to their own type.</summary>
internal static class HostValues
{
    /// <summary>The value as <paramref name="type"/>, or null; a String longer than <paramref name="maxLength"/> scalar values (the
    /// receiving instance's string limit, decision N.7) has no value.</summary>
    public static ScriptValue? Convert(ScriptValue value, ScriptScalarType type, int maxLength)
    {
        if (value.Type == ScriptScalarType.String && ScalarText.Length(value.AsString) > maxLength) return null;
        if (value.Type == type) return value;
        if (!value.IsNumeric || type > ScriptScalarType.Double) return null;
        try { return ScriptConversions.ToNumeric(value, type); }
        catch (ScriptErrorException) { return null; }
    }
}
