namespace CharacterRuntime.Script;

/// <summary>
/// The limits of CharacterScript.md §17 and coordinator decision B.6, with their defaults. A host may lower any limit or raise it up to
/// twice its default; the language does not change. Every value must lie in 1 … 2 × default (<see cref="Validate"/>).
/// </summary>
public sealed record ScriptLimits
{
    /// <summary>The defaults of §17.</summary>
    public static ScriptLimits Default { get; } = new();

    // Parse limits (§17; parse diagnostics)
    /// <summary>Script size in UTF-8 bytes (<c>document-too-large</c>).</summary>
    public int MaxScriptBytes { get; init; } = 1_048_576;
    /// <summary>Bytes of one physical line without its line end (<c>line-too-long</c>).</summary>
    public int MaxLineBytes { get; init; } = 1_000;
    /// <summary>Nesting of blocks inside a procedure (<c>nesting-too-deep</c>).</summary>
    public int MaxBlockNesting { get; init; } = 32;
    /// <summary>Nesting of <c>Parallel</c> blocks (<c>nesting-too-deep</c>).</summary>
    public int MaxParallelNesting { get; init; } = 4;
    /// <summary>Depth of one expression (<c>expression-too-complex</c>).</summary>
    public int MaxExpressionDepth { get; init; } = 32;
    /// <summary>Nodes of one expression (<c>expression-too-complex</c>).</summary>
    public int MaxExpressionNodes { get; init; } = 256;

    // Static limits (§17; static limit-exceeded)
    public int MaxStatements { get; init; } = 10_000;
    public int MaxProcedures { get; init; } = 500;
    public int MaxModuleVariables { get; init; } = 1_000;
    public int MaxRecordTypes { get; init; } = 100;
    public int MaxRecordFields { get; init; } = 64;
    public int MaxParameters { get; init; } = 16;
    public int MaxBranches { get; init; } = 8;
    public int MaxHostCallArguments { get; init; } = 16;

    // Run-time limits (§17, B.6; used by the interpreter)
    /// <summary>Elements of one array (error 7).</summary>
    public int MaxArrayElements { get; init; } = 1_000_000;
    /// <summary>Storage cells of an instance (B.6; error 7).</summary>
    public int MaxStorageCells { get; init; } = 1_000_000;
    /// <summary>String data of an instance in Unicode scalar values (B.6; error 7).</summary>
    public int MaxStringData { get; init; } = 16_777_216;
    /// <summary>Call depth including recursion and handlers (error 28).</summary>
    public int MaxCallDepth { get; init; } = 64;
    /// <summary>Statements of one execution at one logical time (error 1050).</summary>
    public int MaxStatementsPerTime { get; init; } = 100_000;
    /// <summary>String length in Unicode scalar values (error 14).</summary>
    public int MaxStringLength { get; init; } = 65_536;
    /// <summary><c>Sleep</c> and <c>Wait</c> duration in milliseconds (error 5).</summary>
    public int MaxSleepMilliseconds { get; init; } = 600_000;
    /// <summary>Requests per execution (error 1050).</summary>
    public int MaxRequestsPerExecution { get; init; } = 100_000;
    /// <summary>Characters loaded by an instance (error 1050).</summary>
    public int MaxCharactersPerInstance { get; init; } = 16;
    /// <summary>Queued events per instance (the event is dropped).</summary>
    public int MaxQueuedEvents { get; init; } = 64;

    /// <summary>Throws <see cref="ArgumentOutOfRangeException"/> when a limit is below 1 or above twice its default (misuse).</summary>
    public void Validate()
    {
        var d = Default;
        Check(MaxScriptBytes, d.MaxScriptBytes, nameof(MaxScriptBytes)); Check(MaxLineBytes, d.MaxLineBytes, nameof(MaxLineBytes));
        Check(MaxBlockNesting, d.MaxBlockNesting, nameof(MaxBlockNesting)); Check(MaxParallelNesting, d.MaxParallelNesting, nameof(MaxParallelNesting));
        Check(MaxExpressionDepth, d.MaxExpressionDepth, nameof(MaxExpressionDepth)); Check(MaxExpressionNodes, d.MaxExpressionNodes, nameof(MaxExpressionNodes));
        Check(MaxStatements, d.MaxStatements, nameof(MaxStatements)); Check(MaxProcedures, d.MaxProcedures, nameof(MaxProcedures));
        Check(MaxModuleVariables, d.MaxModuleVariables, nameof(MaxModuleVariables)); Check(MaxRecordTypes, d.MaxRecordTypes, nameof(MaxRecordTypes));
        Check(MaxRecordFields, d.MaxRecordFields, nameof(MaxRecordFields)); Check(MaxParameters, d.MaxParameters, nameof(MaxParameters));
        Check(MaxBranches, d.MaxBranches, nameof(MaxBranches)); Check(MaxHostCallArguments, d.MaxHostCallArguments, nameof(MaxHostCallArguments));
        Check(MaxArrayElements, d.MaxArrayElements, nameof(MaxArrayElements)); Check(MaxStorageCells, d.MaxStorageCells, nameof(MaxStorageCells));
        Check(MaxStringData, d.MaxStringData, nameof(MaxStringData)); Check(MaxCallDepth, d.MaxCallDepth, nameof(MaxCallDepth));
        Check(MaxStatementsPerTime, d.MaxStatementsPerTime, nameof(MaxStatementsPerTime));
        Check(MaxStringLength, d.MaxStringLength, nameof(MaxStringLength)); Check(MaxSleepMilliseconds, d.MaxSleepMilliseconds, nameof(MaxSleepMilliseconds));
        Check(MaxRequestsPerExecution, d.MaxRequestsPerExecution, nameof(MaxRequestsPerExecution));
        Check(MaxCharactersPerInstance, d.MaxCharactersPerInstance, nameof(MaxCharactersPerInstance)); Check(MaxQueuedEvents, d.MaxQueuedEvents, nameof(MaxQueuedEvents));
        // the string length can only be lowered (§17, decision N.8)
        if (MaxStringLength > d.MaxStringLength)
            throw new ArgumentOutOfRangeException(nameof(MaxStringLength), MaxStringLength, $"{nameof(MaxStringLength)} must lie in 1 … {d.MaxStringLength} (CharacterScript.md §17).");
    }

    static void Check(int value, int defaultValue, string name)
    {
        if (value < 1 || value > 2L * defaultValue) throw new ArgumentOutOfRangeException(name, value, $"{name} must lie in 1 … {2L * defaultValue} (CharacterScript.md §17).");
    }
}
