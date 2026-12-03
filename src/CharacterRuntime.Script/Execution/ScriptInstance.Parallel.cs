using System.Runtime.ExceptionServices;
using CharacterRuntime.Script.Binding;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script.Execution;

internal sealed partial class ScriptInstance
{
    // ─────────────────────────────────────────── Parallel (§9.4) ───────────────────────────────────────────

    /// <summary>
    /// <c>Parallel [Any]</c>: resolves the branches' write sets to storage units (error 1032 at the statement when two intersect, before
    /// any branch runs); starts the branches in source order at this logical time, each until its first blocking point (a branch is not
    /// started once the block is decided); then waits until the block is decided in a later settle round:
    /// <list type="bullet">
    /// <item>a branch failed: the others are cancelled (source order), the first failure in source order is raised here, the other
    /// failures are reported as unhandled <c>script-error</c> events and discarded;</item>
    /// <item><c>Any</c>: the first branch in source order that finished normally wins; the others are cancelled;</item>
    /// <item>otherwise: every branch finished.</item>
    /// </list>
    /// The leases of the branches pass back to the enclosing branch at <c>End Parallel</c>.
    /// </summary>
    async ScriptTask<Flow> ExecuteParallel(Activation act, BoundParallel p)
    {
        var parent = act.Fiber;
        var frame = act.Frame;
        var sets = new HashSet<StorageUnit>[p.Branches.Count];
        for (int i = 0; i < sets.Length; i++)
        {
            sets[i] = [.. p.Branches[i].WriteSet.Select(v => UnitOf(frame, v))];
            for (int j = 0; j < i; j++)
                if (sets[i].Overlaps(sets[j])) throw new ScriptErrorException(ScriptErrors.StorageInUse);
        }

        var outer = new List<Activation>(parent.Outer);
        outer.AddRange(parent.Stack.Take(parent.Stack.Count - 1));
        var children = new ScriptFiber[p.Branches.Count];
        for (int i = 0; i < children.Length; i++)
        {
            var child = new ScriptFiber(parent.Execution, parent, p.Branches[i], i) { Outer = outer };
            var branch = p.Branches[i];
            child.Body = () => RunBranch(child, frame, branch);
            children[i] = child;
        }
        parent.Children = children;
        try
        {
            foreach (var child in children)
            {
                if (Decided(children, p.IsAny)) break;
                parent.ThrowIfCancelled();
                Resume(child);
                // the debugger suspended the instance inside the branch: start no further branch until that branch has reached its next
                // blocking point after the instance is resumed (§16.6 Suspension points)
                if (HeldByDebugger(child)) await HoldForSuspension(parent, child);
                // the advance budget ran out inside the branch: stop here too, so the next settle continues the branch first (N.3)
                if (Budget.IsExhausted) await PauseForBudget(parent);
            }
            while (!ParallelResolved(children, p.IsAny)) await parent.Block(new ParallelWait(parent, p.IsAny));
            parent.ThrowIfCancelled();

            var failures = children.Where(c => c.State == FiberState.Finished && c.Outcome == FiberOutcome.Failed).ToList();
            ScriptFiber? winner = failures.Count == 0 && p.IsAny ? children.FirstOrDefault(c => c.State == FiberState.Finished && c.Outcome == FiberOutcome.Completed) : null;
            if (failures.Count > 0 || winner is not null)
            {
                foreach (var c in children)
                {
                    if (c.State == FiberState.Finished) continue;
                    bool started = c.State != FiberState.NotStarted;
                    CancelFiber(c);
                    if (started) Host.BranchCancelled(c);
                }
            }
            if (failures.Count > 0)
            {
                for (int i = 1; i < failures.Count; i++)
                    Host.Observe(new ScriptErrorRaised(parent.Execution, failures[i].Failure!.Info, Handled: false));
                ExceptionDispatchInfo.Throw(failures[0].Failure!);
            }
            return Flow.Normal;
        }
        finally
        {
            // cancellation of the enclosing execution: the branches were cancelled first (innermost first, §9.4)
            foreach (var c in children) if (c.State != FiberState.Finished) CancelFiber(c);
            parent.Children = null;
            var leases = parent.Execution.Leases;
            foreach (var (target, holder) in leases.ToArray())
                if (parent.IsAncestorOf(holder)) leases[target] = parent;
            if (stepFiber is { } s && parent.IsAncestorOf(s)) RetargetStep(parent);
        }
    }

    /// <summary>A branch failed, or a <c>Parallel Any</c> branch finished normally.</summary>
    static bool Decided(ScriptFiber[] children, bool any) =>
        children.Any(c => c.State == FiberState.Finished && (c.Outcome == FiberOutcome.Failed || any && c.Outcome == FiberOutcome.Completed));

    /// <summary>The body of a branch: its own activation (own <c>On Error</c> state, §9.4) over the shared frame of the procedure.</summary>
    async ScriptTask RunBranch(ScriptFiber child, Frame frame, BoundBranch branch)
    {
        var act = new Activation(child, frame, branch.Body);
        child.Stack.Add(act);
        try
        {
            await Clause(act, branch.Id);
            await ExecuteBlock(act, branch.Body, 0);
            child.Outcome = FiberOutcome.Completed;
        }
        catch (ScriptRuntimeError error)
        {
            child.Outcome = FiberOutcome.Failed;
            child.Failure = error;
        }
        catch (ScriptAbort)
        {
            child.Outcome = FiberOutcome.Cancelled;
        }
        catch (Exception unexpected)
        {
            child.Outcome = FiberOutcome.Cancelled;
            fault = ExceptionDispatchInfo.Capture(unexpected);
        }
        finally
        {
            child.Stack.Clear();
            child.State = FiberState.Finished;
            if (ReferenceEquals(stepFiber, child)) RetargetStep(child.Parent!);
        }
    }
}
