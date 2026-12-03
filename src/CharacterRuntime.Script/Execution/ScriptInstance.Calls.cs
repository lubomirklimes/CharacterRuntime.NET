using System.Runtime.CompilerServices;
using CharacterRuntime.Script.Binding;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script.Execution;

internal sealed partial class ScriptInstance
{
    // ─────────────────────────────────────────── procedure calls (§7.3, §7.4, §17.1) ───────────────────────────────────────────

    /// <summary>
    /// A call of a script procedure: the arguments in written order (references are made, temporaries allocated and filled, error 7;
    /// omitted optional arguments last), then the call-depth check (error 28), then the frame allocation (error 7), all raised at the
    /// call statement in the caller. The frame is released however the call ends; references, their array locks and the temporaries
    /// with it. A call that fails before its frame exists releases the temporaries it allocated.
    /// </summary>
    async ScriptTask<Slot> CallProcedure(Activation caller, BoundProcedureCall call)
    {
        var p = call.Procedure;
        var args = new object?[p.Parameters.Count];
        var temporaries = new List<Slot[]>();
        bool owned = false;
        try
        {
            var done = new bool[args.Length];
            foreach (int i in call.EvaluationOrder) { args[i] = await Argument(caller, p.Parameters[i], call.Arguments[i], temporaries); done[i] = true; }
            for (int i = 0; i < args.Length; i++) if (!done[i]) args[i] = await Argument(caller, p.Parameters[i], call.Arguments[i], temporaries);
            int depth = caller.Fiber.Depth + 1;
            if (depth > Limits.MaxCallDepth || !RuntimeHelpers.TryEnsureSufficientExecutionStack()) throw new ScriptErrorException(ScriptErrors.OutOfStackSpace);
            var frame = BuildFrame(p, args, temporaries, depth, temporariesAllocated: true);
            owned = true;
            return await RunFrame(caller.Fiber, frame);
        }
        finally
        {
            if (!owned)
            {
                foreach (var a in args) (a as Reference)?.Release();
                long cells = 0, strings = 0;
                foreach (var t in temporaries) { cells += TemporaryCells(t[0]); strings += StorageOps.Strings(t); }
                Account.Release(cells, strings);
            }
        }
    }

    /// <summary>One argument (§7.4): a value for <c>ByVal</c>; a reference for an assignable <c>ByRef</c> or array argument; a
    /// temporary holding the converted value (or the default of an omitted <c>Optional ByRef</c>) otherwise. A temporary is allocated
    /// (§17.1, error 7) before it is filled, so pending arguments of nested calls cannot hold more than the storage limits allow.</summary>
    async ScriptTask<object?> Argument(Activation caller, VariableSymbol parameter, BoundArgument argument, List<Slot[]> temporaries)
    {
        switch (argument.Kind)
        {
            case ArgumentKind.Reference or ArgumentKind.Array:
                return await MakeReference(caller, (BoundReference)argument.Value!);
            case ArgumentKind.Default:
                {
                    // an omitted object Optional is Nothing (decision M.1)
                    var value = parameter.Type.IsObject ? default : Slot.Of(CheckLength(argument.Default ?? parameter.Default!.Value));
                    if (!parameter.IsReference) return value;
                    Account.Allocate(TemporaryCells(value), StorageOps.Strings(value));
                    return Temporary(value, temporaries);
                }
            default:
                {
                    var source = await Eval(caller, argument.Value!);
                    if (parameter.IsReference) Account.Allocate(TemporaryCells(source), StorageOps.Strings(source));
                    var value = StorageOps.Clone(source);
                    if (value.Ref is ScriptRecord record) Work(record.Type.Cells);   // the argument's copy
                    return parameter.IsReference ? Temporary(value, temporaries) : value;
                }
        }
    }

    static Reference Temporary(Slot value, List<Slot[]> temporaries)
    {
        var container = new[] { value };
        temporaries.Add(container);
        return new Reference(new Location(container, 0), new StorageUnit(container, 0), []);
    }

    /// <summary>Allocates a frame (§17.1): <c>ByVal</c> parameters, temporaries (unless <paramref name="temporariesAllocated"/>: the
    /// arguments of a call allocate them when they are made), every non-static local and the function result, with the string data of
    /// their initial values; error 7 creates nothing. The frame owns the temporaries either way and releases them.</summary>
    Frame BuildFrame(ProcedureSymbol p, object?[] args, List<Slot[]> temporaries, int depth, bool temporariesAllocated)
    {
        var slots = new Slot[p.FrameSlots.Count];
        long cells = p.FrameCells, strings = 0;
        foreach (var v in p.FrameSlots)
        {
            if (v.Kind == VariableKind.Parameter)
            {
                var a = args[v.ParameterIndex];
                if (a is Reference r) slots[v.Slot] = new Slot { Ref = r };
                else { slots[v.Slot] = (Slot)a!; strings += StorageOps.Strings(slots[v.Slot]); }
            }
            else slots[v.Slot] = StorageOps.Default(v.Type);
        }
        long frameCells = cells, frameStrings = strings;
        foreach (var t in temporaries)
        {
            long add = TemporaryCells(t[0]);
            cells = cells > long.MaxValue - add ? long.MaxValue : cells + add;
            strings += StorageOps.Strings(t);
        }
        Work(cells);
        if (temporariesAllocated) Account.Allocate(frameCells, frameStrings);
        else Account.Allocate(cells, strings);
        var frame = new Frame(p, slots, depth) { Cells = cells };
        frame.Temporaries.AddRange(temporaries);
        foreach (var a in args) if (a is Reference r) frame.References.Add(r);
        return frame;
    }

    static long TemporaryCells(in Slot value) => value.Ref is ScriptRecord r ? r.Type.Cells : 1;

    /// <summary>Runs a procedure body in its frame on a fiber and returns the function result (a record: the frame's own record, which
    /// leaves with the released frame).</summary>
    async ScriptTask<Slot> RunFrame(ScriptFiber fiber, Frame frame)
    {
        var p = frame.Procedure;
        var act = new Activation(fiber, frame, p.Body!);
        FrameStarted(frame);
        fiber.Stack.Add(act);
        try
        {
            await ExecuteBlock(act, p.Body!, 0);
            return p.Result is { } result ? frame.Slots[result.Slot] : default;
        }
        finally
        {
            fiber.Stack.RemoveAt(fiber.Stack.Count - 1);
            ReleaseFrame(frame);
        }
    }

    /// <summary>Releases a frame (§17.1): its cells (with the current storage of its dynamic arrays), the string data it holds, its
    /// references and their array locks.</summary>
    void ReleaseFrame(Frame frame)
    {
        if (frame.Released) return;
        frame.Released = true;
        long cells = frame.Cells, strings = 0;
        var symbols = frame.Procedure.FrameSlots;
        for (int i = 0; i < frame.Slots.Length; i++)
        {
            var v = symbols[i];
            if (v.IsReference) continue;
            strings += StorageOps.Strings(frame.Slots[i]);
            if (v.Type is ArrayType { IsFixed: not true }) cells += StorageOps.Cells(v.Type, frame.Slots[i]);
        }
        foreach (var t in frame.Temporaries) strings += StorageOps.Strings(t);
        Work(cells);
        Account.Release(cells, strings);
        foreach (var r in frame.References) r.Release();
        FrameEnded(frame);
    }

    /// <summary>The body of an entry or handler execution (§3.2, §9.5): its frame is frame 1; an entry's <c>ByRef</c> parameters refer to
    /// copies of the arguments. A failing allocation (error 7) fails the execution at once.</summary>
    async ScriptTask CallEntry(ScriptExecution execution)
    {
        var p = execution.Entry;
        var root = execution.Root;
        var args = new object?[p.Parameters.Count];
        var temporaries = new List<Slot[]>();
        for (int i = 0; i < args.Length; i++)
        {
            var value = execution.EntryArguments[i];
            args[i] = p.Parameters[i].IsReference ? Temporary(value, temporaries) : value;
        }
        Frame frame;
        try
        {
            if (Limits.MaxCallDepth < 1) throw new ScriptErrorException(ScriptErrors.OutOfStackSpace);
            frame = BuildFrame(p, args, temporaries, 1, temporariesAllocated: false);
        }
        catch (ScriptErrorException e)
        {
            throw new ScriptRuntimeError(new ScriptErrorInfo(e.Number, e.Description, e.ErrorSource ?? "", -1, [], [new ScriptStackEntry(p.Name, -1)]));
        }
        await RunFrame(root, frame);
    }
}
