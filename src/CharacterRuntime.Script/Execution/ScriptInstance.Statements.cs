using CharacterRuntime.Script.Binding;
using CharacterRuntime.Script.Syntax;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script.Execution;

/// <summary>How a statement list continues (§7.2 <c>Exit</c>, §12.2 <c>Resume</c>).</summary>
internal enum FlowKind
{
    Normal,
    ExitDo,
    ExitFor,
    /// <summary>The procedure (or <c>Branch</c>) body ends: <c>Exit Sub</c>/<c>Exit Function</c>, or a handler ran to <c>End Sub</c>.</summary>
    ExitScope,
    /// <summary><c>Resume label</c>: unwind to the body that owns the label and continue there.</summary>
    Jump,
    /// <summary><c>Resume Next</c>: continue after the resumption statement.</summary>
    ResumeNext,
}

internal readonly record struct Flow(FlowKind Kind, BoundLabel? Label = null)
{
    public static readonly Flow Normal = new(FlowKind.Normal);
    public bool IsNormal => Kind == FlowKind.Normal;
}

internal sealed partial class ScriptInstance
{
    // ─────────────────────────────────────────── statement lists and error handling (§12.2) ───────────────────────────────────────────

    /// <summary>
    /// Executes a statement list from <paramref name="start"/>. Each statement is the unit of error resumption: an error raised while it
    /// runs (in its own expressions, in a called procedure that does not handle it, or in a block header) is handled here, with this
    /// statement as the resumption statement, by the <c>On Error</c> state of the activation. A handler runs on top of the failing
    /// statement, so <c>Resume Next</c> continues inside the enclosing blocks (loops keep their state); <c>Resume label</c> unwinds to the
    /// body that owns the label. <paramref name="handlerRun"/> marks the list a handler runs (it never consumes a jump).
    /// </summary>
    async ScriptTask<Flow> ExecuteBlock(Activation act, BoundBlock block, int start, bool handlerRun = false)
    {
        for (int i = start; i < block.Statements.Count; i++)
        {
            var statement = block.Statements[i];
            Flow flow;
            try
            {
                await BeforeStatement(act, statement);
                flow = await ExecuteStatement(act, statement);
            }
            catch (ScriptErrorException e)
            {
                flow = await HandleError(act, Raise(act, e));
            }
            catch (ScriptRuntimeError e)
            {
                flow = await HandleError(act, e);
            }
            switch (flow.Kind)
            {
                case FlowKind.Normal: continue;
                case FlowKind.Jump when !handlerRun && ReferenceEquals(flow.Label!.Block, block):
                    i = flow.Label.Index - 1;
                    continue;
                default: return flow;
            }
        }
        return Flow.Normal;
    }

    /// <summary>A value-system or host error at the activation's current statement, with its call stack (§16.4).</summary>
    static ScriptRuntimeError Raise(Activation act, ScriptErrorException e) =>
        new(new ScriptErrorInfo(e.Number, e.Description, e.ErrorSource ?? "", act.Statement, act.Fiber.BranchPath, act.Fiber.CallStack()));

    static ScriptRuntimeError Fatal(Activation act, int number) =>
        new(new ScriptErrorInfo(number, ScriptErrors.Describe(number), "", act.Statement, act.Fiber.BranchPath, act.Fiber.CallStack()), fatal: true);

    /// <summary>The <c>On Error</c> rules of §12.2 for an error whose resumption statement is the one that just failed.</summary>
    async ScriptTask<Flow> HandleError(Activation act, ScriptRuntimeError error)
    {
        if (error.Fatal || act.InHandler) throw error;
        switch (act.Mode)
        {
            case OnErrorMode.ResumeNext:
                act.Fiber.Err.Set(error.Info);
                Host.Observe(new ScriptErrorRaised(act.Fiber.Execution, error.Info, Handled: true));
                return Flow.Normal;
            case OnErrorMode.GoTo when act.Label is { } label:
                act.Fiber.Err.Set(error.Info);
                Host.Observe(new ScriptErrorRaised(act.Fiber.Execution, error.Info, Handled: true));
                act.InHandler = true;
                var flow = await ExecuteBlock(act, label.Block, label.Index, handlerRun: true);
                switch (flow.Kind)
                {
                    case FlowKind.ResumeNext: return Flow.Normal;
                    case FlowKind.Jump or FlowKind.ExitScope: return flow;
                    default:
                        // the handler ran to the end of the procedure (or Branch): the procedure ends with the handler active
                        if (act.InHandler) { act.Fiber.Err.Clear(); act.InHandler = false; }
                        return new Flow(FlowKind.ExitScope);
                }
            default:
                throw error;
        }
    }

    /// <summary>Before every statement: cancellation (§9.6), the debugger (§16.2), the statement limits (§9.3) and tracing (§16.4).</summary>
    async ScriptTask BeforeStatement(Activation act, BoundStatement statement)
    {
        act.Statement = statement.Id;
        act.Fiber.ThrowIfCancelled();
        if (DebuggerActive) await Checkpoint(act, statement.Id);
        if (Budget.IsExhausted) await PauseForBudget(act.Fiber);
        CountStatement(act);
        if (Tracing) Host.Observe(new ScriptStatementTraced(act.Fiber.Execution, statement.Id, act.Fiber.BranchPath));
    }

    /// <summary>Counts one statement (also a loop iteration) as one work unit, plus the bulk work done since the previous statement
    /// (decision N.1): at most <see cref="ScriptLimits.MaxStatementsPerTime"/> units per execution at one logical time (decision N.2;
    /// error 1050, which fails only this execution: a handler could otherwise keep a runaway loop alive), and the units are taken from the
    /// advance budget (decision N.3), which never fails anything.</summary>
    void CountStatement(Activation act)
    {
        long units = 1 + pendingWork;
        pendingWork = 0;
        if (Charge(act.Fiber.Execution, units)) throw Fatal(act, ScriptErrors.LimitExceeded);
    }

    /// <summary>Adds work units to an execution's count at the current logical time and to the advance budget; true when the execution
    /// is over its per-time limit.</summary>
    bool Charge(ScriptExecution execution, long units)
    {
        double now = Host.Now;
        if (now != execution.CounterTime) { execution.CounterTime = now; execution.StatementsAtTime = 0; }
        execution.StatementsAtTime += units;
        Budget.Take(units);
        return execution.StatementsAtTime > Limits.MaxStatementsPerTime;
    }

    /// <summary>Bulk work of one operation on <paramref name="n"/> array elements, record cells or string scalar values (decision N.1):
    /// ⌊n / 1,024⌋ units, counted with the next statement of the fiber (or when it stops running).</summary>
    void Work(long n)
    {
        if (n >= 1024) pendingWork += n >> 10;
    }

    /// <summary>A loop header evaluated again: counts as a statement and honours cancellation, so an empty loop cannot run forever.
    /// True when the advance budget is exhausted: the caller must <see cref="PausedLoopIteration"/> instead.</summary>
    bool LoopIteration(Activation act, BoundStatement loop)
    {
        act.Statement = loop.Id;
        act.Fiber.ThrowIfCancelled();
        if (Budget.IsExhausted) return true;
        CountStatement(act);
        return false;
    }

    async ScriptTask PausedLoopIteration(Activation act)
    {
        await PauseForBudget(act.Fiber);
        CountStatement(act);
    }

    ScriptTask<Flow> ExecuteStatement(Activation act, BoundStatement statement) => statement switch
    {
        BoundAssignment a => ExecuteAssignment(act, a),
        BoundSet s => ExecuteSet(act, s),
        BoundPropertyAssignment p => ExecutePropertyAssignment(act, p),
        BoundCallStatement c => ExecuteCall(act, c),
        BoundIf i => ExecuteIf(act, i),
        BoundSelect s => ExecuteSelect(act, s),
        BoundFor f => ExecuteFor(act, f),
        BoundDo d => ExecuteDo(act, d),
        BoundWith w => ExecuteWith(act, w),
        BoundParallel p => ExecuteParallel(act, p),
        BoundReDim r => ExecuteReDim(act, r),
        BoundErase e => ExecuteErase(act, e),
        BoundExit e => ScriptTask<Flow>.FromResult(ExecuteExit(act, e)),
        BoundOnError o => ScriptTask<Flow>.FromResult(ExecuteOnError(act, o)),
        BoundResume r => ScriptTask<Flow>.FromResult(ExecuteResume(act, r)),
        BoundRaiseEvent r => ExecuteRaiseEvent(act, r),
        BoundSleep s => ExecuteSleep(act, s),
        BoundWaitFor w => ExecuteWaitFor(act, w),
        BoundUnload u => ExecuteUnload(act, u),
        BoundDoEvents => ExecuteDoEvents(act),
        BoundEnd => ExecuteEnd(act),
        _ => throw new InvalidOperationException($"Unknown bound statement {statement.GetType().Name}."),
    };

    // ─────────────────────────────────────────── assignment (§7.1, §6.8) ───────────────────────────────────────────

    /// <summary>Target indexes (left to right), then the value, then the bounds check, then the write (§6.8): an index out of range raises
    /// 9 after the value was evaluated and writes nothing.</summary>
    async ScriptTask<Flow> ExecuteAssignment(Activation act, BoundAssignment a)
    {
        var path = await PrepareReference(act, a.Target);
        if (a.IsArrayCopy)
        {
            var sourcePath = await PrepareReference(act, (BoundReference)a.Value);
            var source = ResolvePath(act, (BoundReference)a.Value, sourcePath, null).Location.Slot.Array;
            var target = ResolvePath(act, a.Target, path, null);
            AssignArray(target.Location.Slot.Array, source, IsArrayParameter(a.Target));
            return Flow.Normal;
        }
        var value = await Eval(act, a.Value);
        var location = ResolvePath(act, a.Target, path, null).Location;
        Write(location, a.Target.Type, value);
        return Flow.Normal;
    }

    async ScriptTask<Flow> ExecuteSet(Activation act, BoundSet s)
    {
        var path = await PrepareReference(act, s.Target);
        var value = await Eval(act, s.Value);
        var location = ResolvePath(act, s.Target, path, null).Location;
        WriteObject(location, value.Object, isSet: true);
        return Flow.Normal;
    }

    async ScriptTask<Flow> ExecutePropertyAssignment(Activation act, BoundPropertyAssignment p)
    {
        var target = await EvalObject(act, p.Target);
        var value = await Eval(act, p.Value);
        Lease(act.Fiber, target);
        Host.SetProperty(act.Context, target, p.Member, value.Value);
        return Flow.Normal;
    }

    async ScriptTask<Flow> ExecuteCall(Activation act, BoundCallStatement c)
    {
        await Eval(act, c.Call);
        return Flow.Normal;
    }

    // ─────────────────────────────────────────── control flow (§7.2) ───────────────────────────────────────────

    async ScriptTask<Flow> ExecuteIf(Activation act, BoundIf s)
    {
        for (int k = 0; k < s.Clauses.Count; k++)
        {
            var clause = s.Clauses[k];
            if (k > 0) await Clause(act, clause.Syntax.StatementId);
            act.Statement = s.Id;   // a header error belongs to the whole block (§12.2)
            var condition = await Eval(act, clause.Condition);
            act.Statement = s.Id;
            if (condition.Value.AsBoolean) return await ExecuteBlock(act, clause.Body, 0);
        }
        if (s.Else is null) return Flow.Normal;
        if (s.Syntax is IfBlock { Else: { } elseClause }) await Clause(act, elseClause.StatementId);
        return await ExecuteBlock(act, s.Else, 0);
    }

    /// <summary>A clause header (<c>ElseIf</c>, <c>Else</c>, <c>Case</c>, <c>Case Else</c>, <c>Branch</c>): it has its own statement id
    /// (§16.1) for breakpoints and error positions.</summary>
    async ScriptTask Clause(Activation act, int id)
    {
        if (id < 0) return;
        act.Statement = id;
        if (DebuggerActive) await Checkpoint(act, id);
    }

    async ScriptTask<Flow> ExecuteSelect(Activation act, BoundSelect s)
    {
        var selector = (await Eval(act, s.Selector)).Value;
        foreach (var clause in s.Cases)
        {
            await Clause(act, clause.Syntax.StatementId);
            act.Statement = s.Id;
            foreach (var item in clause.Items)
            {
                bool match;
                switch (item.Kind)
                {
                    case CaseItemKind.Range:
                        {
                            var lower = (await Eval(act, item.Value)).Value;
                            var upper = (await Eval(act, item.Upper!)).Value;
                            match = ScriptOperators.Compare(ScriptBinaryOperator.LessOrEqual, lower, selector).AsBoolean
                                && ScriptOperators.Compare(ScriptBinaryOperator.LessOrEqual, selector, upper).AsBoolean;
                            break;
                        }
                    case CaseItemKind.Is:
                        match = ScriptOperators.Compare(item.Operator, selector, (await Eval(act, item.Value)).Value).AsBoolean;
                        break;
                    default:
                        match = ScriptOperators.Compare(ScriptBinaryOperator.Equal, selector, (await Eval(act, item.Value)).Value).AsBoolean;
                        break;
                }
                if (match) { act.Statement = s.Id; return await ExecuteBlock(act, clause.Body, 0); }
            }
        }
        if (s.Else is not { } other) return Flow.Normal;
        await Clause(act, other.Syntax.StatementId);
        return await ExecuteBlock(act, other.Body, 0);
    }

    /// <summary>
    /// <c>For</c> (§7.2): start, limit and step are evaluated once, in that order (already converted to the variable's type); a zero step
    /// is error 5; the body runs while v ≤ limit (step &gt; 0) or v ≥ limit (step &lt; 0); the increment follows §6.3 in the variable's type
    /// (error 6 on overflow); afterwards v holds the first value that failed the test. Errors of the header and of the increment have
    /// the whole loop as resumption statement.
    /// </summary>
    async ScriptTask<Flow> ExecuteFor(Activation act, BoundFor f)
    {
        var start = (await Eval(act, f.Start)).Value;
        var limit = (await Eval(act, f.Limit)).Value;
        var step = (await Eval(act, f.Step)).Value;
        act.Statement = f.Id;
        if (step.NumericValue == 0) throw new ScriptErrorException(ScriptErrors.InvalidProcedureCall);
        var location = ResolvePath(act, f.Variable, [], null).Location;
        location.Slot.Value = start;
        bool up = step.NumericValue > 0;
        double end = limit.NumericValue;
        bool first = true;
        while (true)
        {
            if (!first && LoopIteration(act, f)) await PausedLoopIteration(act);
            first = false;
            double v = location.Slot.Value.NumericValue;
            if (up ? v > end : v < end) break;
            var flow = await ExecuteBlock(act, f.Body, 0);
            if (flow.Kind == FlowKind.ExitFor) break;
            if (!flow.IsNormal) return flow;
            act.Statement = f.Id;
            location.Slot.Value = ScriptOperators.Arithmetic(ScriptBinaryOperator.Add, location.Slot.Value, step);
        }
        return Flow.Normal;
    }

    async ScriptTask<Flow> ExecuteDo(Activation act, BoundDo d)
    {
        bool first = true;
        while (true)
        {
            if (!first && LoopIteration(act, d)) await PausedLoopIteration(act);
            first = false;
            if (d.PreCondition is { } pre)
            {
                bool c = (await Eval(act, pre.Condition)).Value.AsBoolean;
                act.Statement = d.Id;
                if (pre.IsUntil ? c : !c) break;
            }
            var flow = await ExecuteBlock(act, d.Body, 0);
            if (flow.Kind == FlowKind.ExitDo && !d.IsWhileWend) break;
            if (!flow.IsNormal) return flow;
            if (d.PostCondition is { } post)
            {
                act.Statement = d.Id;
                bool c = (await Eval(act, post.Condition)).Value.AsBoolean;
                act.Statement = d.Id;
                if (post.IsUntil ? c : !c) break;
            }
        }
        return Flow.Normal;
    }

    /// <summary><c>With</c> (§7.2): the expression is evaluated once; a record designator is held as a reference (locking an array whose
    /// element it is, §5.2) until <c>End With</c>.</summary>
    async ScriptTask<Flow> ExecuteWith(Activation act, BoundWith w)
    {
        var frame = act.Frame;
        Reference? reference = null;
        if (w.IsReference) reference = await MakeReference(act, (BoundReference)w.Target);
        else frame.Withs[w.Slot] = await Eval(act, w.Target);
        if (reference is not null) frame.Withs[w.Slot] = new Slot { Ref = reference };
        try { return await ExecuteBlock(act, w.Body, 0); }
        finally
        {
            reference?.Release();
            frame.Withs[w.Slot] = default;
        }
    }

    Flow ExecuteExit(Activation act, BoundExit e)
    {
        switch (e.Kind)
        {
            case ExitKind.Do: return new Flow(FlowKind.ExitDo);
            case ExitKind.For: return new Flow(FlowKind.ExitFor);
            default:
                // §12.2 and decision F.9: Exit Sub/Function clears Err only when a handler was active
                if (act.InHandler) { act.Fiber.Err.Clear(); act.InHandler = false; }
                return new Flow(FlowKind.ExitScope);
        }
    }

    /// <summary><c>On Error</c> (§12.2): sets the activation's mode; every <c>On Error</c> statement clears <c>Err</c> (decision F.2).</summary>
    static Flow ExecuteOnError(Activation act, BoundOnError o)
    {
        act.Mode = o.Mode;
        act.Label = o.Mode == OnErrorMode.GoTo ? o.Label : null;
        act.Fiber.Err.Clear();
        return Flow.Normal;
    }

    /// <summary><c>Resume Next</c> / <c>Resume label</c> (§12.2): only in an active handler (error 20 otherwise); clears <c>Err</c> (F.9).</summary>
    static Flow ExecuteResume(Activation act, BoundResume r)
    {
        if (!act.InHandler) throw new ScriptErrorException(ScriptErrors.ResumeWithoutError);
        act.InHandler = false;
        act.Fiber.Err.Clear();
        return r.Label is null ? new Flow(FlowKind.ResumeNext) : new Flow(FlowKind.Jump, r.Label);
    }

    // ─────────────────────────────────────────── events, objects, blocking points ───────────────────────────────────────────

    /// <summary><c>RaiseEvent</c> (§9.5): the host's listeners are called synchronously; nothing blocks.</summary>
    async ScriptTask<Flow> ExecuteRaiseEvent(Activation act, BoundRaiseEvent r)
    {
        var values = new ScriptValue[r.Arguments.Count];
        for (int i = 0; i < values.Length; i++) values[i] = (await Eval(act, r.Arguments[i])).Value;
        Host.Observe(new ScriptRaised(act.Fiber.Execution, r.Event.Name, values));
        Host.RaiseEvent(act.Context, r.Event, values);
        return Flow.Normal;
    }

    /// <summary><c>Sleep ms</c> (§9.2): 0 … the duration limit (error 5 otherwise); resumes at T + ms; <c>Sleep 0</c> yields to the other
    /// runnable branches and resumes in the same <c>advance</c>.</summary>
    async ScriptTask<Flow> ExecuteSleep(Activation act, BoundSleep s)
    {
        int ms = (await Eval(act, s.Duration)).Value.AsLong;
        if (ms < 0 || ms > Limits.MaxSleepMilliseconds) throw new ScriptErrorException(ScriptErrors.InvalidProcedureCall);
        await act.Fiber.Block(new SleepWait(Host.Now + ms));
        return Flow.Normal;
    }

    /// <summary><c>Wait For</c> (§9.5): takes the oldest queued event of the kind (at once when one arrived early) and writes its
    /// arguments into the capture variables.</summary>
    async ScriptTask<Flow> ExecuteWaitFor(Activation act, BoundWaitFor w)
    {
        while (!HasQueued(w.Kind)) await act.Fiber.Block(new EventWait(w.Kind));
        var e = Take(w.Kind);
        act.Statement = w.Id;
        Host.Observe(new ScriptEventTaken(e.Kind.Event, e.Source, e.Arguments, act.Fiber.Execution, ByHandler: false, w.Id));
        for (int i = 0; i < w.Captures.Count; i++)
            WriteScalar(ref ResolvePath(act, w.Captures[i], [], null).Location.Slot, e.Arguments[i]);
        return Flow.Normal;
    }

    /// <summary><c>Unload</c> (§8.2): error 91 for <c>Nothing</c>; the host unloads (error 5 for a host-bound character); then every
    /// reference of the instance to the character becomes <c>Nothing</c>.</summary>
    async ScriptTask<Flow> ExecuteUnload(Activation act, BoundUnload u)
    {
        var target = await EvalObject(act, u.Target);
        Host.Unload(act.Context, target);
        ClearReferences(target);
        return Flow.Normal;
    }

    /// <summary><c>DoEvents</c> (§9.5): runs, one after another in queue order, the handlers of the events queued now; each is an execution
    /// of its own (a failure is reported and the next handler runs); then continues.</summary>
    async ScriptTask<Flow> ExecuteDoEvents(Activation act)
    {
        var execution = act.Fiber.Execution;
        var pending = queue.Where(e => Program.Handlers.ContainsKey(e.Kind)).ToList();
        foreach (var e in pending)
        {
            if (!queue.Remove(e)) continue;   // removed meanwhile (rebinding by an earlier handler)
            var child = StartHandler(e, execution);
            execution.DoEventsChild = child;
            try { await act.Fiber.Block(new ExecutionWait(child)); }
            finally { execution.DoEventsChild = null; }
        }
        return Flow.Normal;
    }

    /// <summary><c>End</c> (§9.7).</summary>
    ScriptTask<Flow> ExecuteEnd(Activation act)
    {
        EndInstance(act.Fiber.Execution);
        throw new ScriptAbort(ended: true);
    }
}
