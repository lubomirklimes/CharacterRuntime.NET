using System.Runtime.CompilerServices;

namespace CharacterRuntime.Script.Execution;

// The interpreter is written as ordinary recursive async code (statements, expressions and calls await each other), but on a task
// type of its own: a ScriptTask never touches a SynchronizationContext, a TaskScheduler, the thread pool or a timer. A method that
// completes without suspending costs no allocation; a method that suspends (a blocking point, CharacterScript.md §9.2) boxes its state
// machine once, and its continuation is invoked synchronously by whoever completes it — in the end always the scheduler of the
// instance (ScriptInstance.Settle), called by the host. Nothing runs unless the host calls in, so executions are deterministic.

/// <summary>The shared completion state of a suspended <see cref="ScriptTask"/> or <see cref="ScriptTask{T}"/>.</summary>
internal abstract class ScriptTaskBox
{
    Action? continuation;
    public bool IsCompleted { get; private set; }
    public Exception? Exception { get; private set; }

    public void OnCompleted(Action next)
    {
        if (IsCompleted) ScriptStack.Continue(next);
        else if (continuation is null) continuation = next;
        else throw new InvalidOperationException("A script task is awaited once.");
    }

    protected void Complete(Exception? exception)
    {
        if (IsCompleted) throw new InvalidOperationException("A script task completes once.");
        IsCompleted = true;
        Exception = exception;
        var next = continuation;
        continuation = null;
        if (next is null) return;
        // A failure propagates one awaiting method at a time from the bottom of the native stack (ScriptStack.Run): rethrowing it in the
        // awaiting method inline would nest one exception dispatch per script level, whose native stack cost depends on the build and the
        // platform. The completing method returns at once, so nothing runs in between and the order is unchanged.
        if (exception is not null) ScriptStack.ContinueFromBottom(next);
        else ScriptStack.Continue(next);
    }

    public void ThrowIfFailed() { if (Exception is { } e) throw e; }
}

internal class ScriptTaskBox<T> : ScriptTaskBox
{
    public T Result = default!;
    public void SetResult(T result) { Result = result; Complete(null); }
    public void SetException(Exception exception) => Complete(exception);
}

sealed class ScriptStateMachineBox<T, TStateMachine> : ScriptTaskBox<T> where TStateMachine : IAsyncStateMachine
{
    public TStateMachine StateMachine = default!;
    public readonly Action MoveNext;
    public ScriptStateMachineBox() => MoveNext = () =>
    {
        ScriptStack.Depth++;
        try { StateMachine.MoveNext(); }
        finally { ScriptStack.Depth--; }
    };
}

/// <summary>A unit result for the non-generic task.</summary>
internal readonly struct ScriptUnit;

/// <summary>An interpreter task without a result (see the comment at the top of this file).</summary>
[AsyncMethodBuilder(typeof(ScriptTaskBuilder))]
internal readonly struct ScriptTask
{
    readonly ScriptTaskBox<ScriptUnit>? box;
    internal ScriptTask(ScriptTaskBox<ScriptUnit>? box) => this.box = box;
    public static ScriptTask Completed => default;
    public bool IsCompleted => box is null || box.IsCompleted;
    public Awaiter GetAwaiter() => new(box);

    public readonly struct Awaiter(ScriptTaskBox<ScriptUnit>? box) : ICriticalNotifyCompletion
    {
        public bool IsCompleted => box is null || box.IsCompleted;
        public void GetResult() => box?.ThrowIfFailed();
        public void OnCompleted(Action continuation) => box!.OnCompleted(continuation);
        public void UnsafeOnCompleted(Action continuation) => box!.OnCompleted(continuation);
    }
}

/// <summary>An interpreter task with a result.</summary>
[AsyncMethodBuilder(typeof(ScriptTaskBuilder<>))]
internal readonly struct ScriptTask<T>
{
    readonly ScriptTaskBox<T>? box;
    readonly T result;
    internal ScriptTask(ScriptTaskBox<T>? box, T result) { this.box = box; this.result = result; }
    public static ScriptTask<T> FromResult(T value) => new(null, value);
    public bool IsCompleted => box is null || box.IsCompleted;
    public Awaiter GetAwaiter() => new(box, result);

    public readonly struct Awaiter(ScriptTaskBox<T>? box, T result) : ICriticalNotifyCompletion
    {
        public bool IsCompleted => box is null || box.IsCompleted;
        public T GetResult()
        {
            if (box is null) return result;
            box.ThrowIfFailed();
            return box.Result;
        }
        public void OnCompleted(Action continuation) => box!.OnCompleted(continuation);
        public void UnsafeOnCompleted(Action continuation) => box!.OnCompleted(continuation);
    }
}

/// <summary>The builder of <see cref="ScriptTask"/>.</summary>
internal struct ScriptTaskBuilder
{
    ScriptTaskBuilder<ScriptUnit> inner;
    public static ScriptTaskBuilder Create() => default;
    public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine => inner.Start(ref stateMachine);
    public readonly void SetStateMachine(IAsyncStateMachine stateMachine) { }
    public void SetResult() => inner.SetResult(default);
    public void SetException(Exception exception) => inner.SetException(exception);
    public ScriptTask Task => new(inner.Box);
    public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
        where TAwaiter : INotifyCompletion where TStateMachine : IAsyncStateMachine => inner.AwaitOnCompleted(ref awaiter, ref stateMachine);
    public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
        where TAwaiter : ICriticalNotifyCompletion where TStateMachine : IAsyncStateMachine => inner.AwaitOnCompleted(ref awaiter, ref stateMachine);
}

/// <summary>The builder of <see cref="ScriptTask{T}"/>: completes synchronously without allocation; boxes the state machine at the first
/// suspension; continuations run synchronously on the completing call.</summary>
internal struct ScriptTaskBuilder<T>
{
    ScriptTaskBox<T>? box;
    T result;

    public static ScriptTaskBuilder<T> Create() => default;

    public void Start<TStateMachine>(ref TStateMachine stateMachine) where TStateMachine : IAsyncStateMachine
    {
        if (ScriptStack.MustUnwind)
        {
            // too deep: box the method before its first instruction and run it from the bottom of the native stack (ScriptStack)
            var machine = new ScriptStateMachineBox<T, TStateMachine>();
            box = machine;                         // set on the caller's copy before the copy into the box
            machine.StateMachine = stateMachine;
            ScriptStack.Defer(machine.MoveNext);
            return;
        }
        ScriptStack.Depth++;
        try { stateMachine.MoveNext(); }
        finally { ScriptStack.Depth--; }
    }
    public readonly void SetStateMachine(IAsyncStateMachine stateMachine) { }
    internal readonly ScriptTaskBox<T>? Box => box;

    public void SetResult(T value)
    {
        if (box is null) result = value;
        else box.SetResult(value);
    }

    public void SetException(Exception exception)
    {
        box ??= new ScriptTaskBox<T>();
        box.SetException(exception);
    }

    public ScriptTask<T> Task => new(box, result);

    public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
        where TAwaiter : INotifyCompletion where TStateMachine : IAsyncStateMachine
    {
        if (box is not ScriptStateMachineBox<T, TStateMachine> machine)
        {
            machine = new ScriptStateMachineBox<T, TStateMachine>();
            box = machine;                         // set on the caller's copy before the copy into the box
            machine.StateMachine = stateMachine;
        }
        awaiter.OnCompleted(machine.MoveNext);
    }

    public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
        where TAwaiter : ICriticalNotifyCompletion where TStateMachine : IAsyncStateMachine => AwaitOnCompleted(ref awaiter, ref stateMachine);
}

/// <summary>
/// Keeps the native stack of the interpreter bounded, independently of the script (CharacterScript.md §9.8). The interpreter is recursive
/// async code; <see cref="Depth"/> counts the interpreter methods active on the native stack of this thread. Past
/// <see cref="MaxDepth"/>, a method that would start (or a continuation that would run) is queued instead, the methods above it return
/// as if suspended (their state machines are already on the heap), and <see cref="Run"/> — the bottom of every entry into the
/// interpreter — runs the queued work from its own, shallow frame. Nothing else runs in between, so the order of everything the script
/// does is exactly that of plain synchronous execution: the trampoline is not observable, only the native stack stays small. Script
/// recursion therefore lives on the heap; the call depth of §17 (error 28) is the only limit.
/// </summary>
internal static class ScriptStack
{
    /// <summary>Interpreter methods allowed on the native stack of the thread, counted from the outermost <see cref="Run"/>; at about
    /// 1 KiB each this keeps the interpreter well below 128 KiB. A nested <see cref="Run"/> (a Parallel branch started, a fiber cancelled)
    /// does not get a fresh allowance: past the limit, it runs its work one method at a time.</summary>
    public const int MaxDepth = 64;

    [ThreadStatic] static int depth;
    [ThreadStatic] static Scope? current;

    sealed class Scope(Scope? outer)
    {
        public readonly Scope? Outer = outer;
        public Queue<Action>? Pending;
    }

    public static int Depth { get => depth; set => depth = value; }

    /// <summary>True when the next interpreter method must not run on the native stack now.</summary>
    public static bool MustUnwind => current is not null && depth >= MaxDepth;

    public static void Defer(Action work) => (current!.Pending ??= new()).Enqueue(work);

    /// <summary>Runs a continuation now, or queues it when the native stack is too deep.</summary>
    public static void Continue(Action continuation)
    {
        if (MustUnwind) Defer(continuation);
        else continuation();
    }

    /// <summary>Runs a continuation from the bottom of the native stack: queued inside a <see cref="Run"/>, run now otherwise.</summary>
    public static void ContinueFromBottom(Action continuation)
    {
        if (current is not null) Defer(continuation);
        else continuation();
    }

    /// <summary>An entry into the interpreter (a fiber started or resumed): runs <paramref name="work"/> and then every piece of work
    /// queued while it ran, in order, each from this frame. Returns when nothing of it is left on the native stack.</summary>
    public static void Run(Action work)
    {
        var scope = new Scope(current);
        current = scope;
        try
        {
            work();
            while (scope.Pending is { Count: > 0 } pending) pending.Dequeue()();
        }
        finally
        {
            current = scope.Outer;
        }
    }
}
