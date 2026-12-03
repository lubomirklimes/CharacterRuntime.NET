using CharacterRuntime.Script.Binding;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script.Execution;

internal sealed partial class ScriptInstance
{
    // ─────────────────────────────────────────── expressions (§6, §6.8) ───────────────────────────────────────────

    /// <summary>
    /// Evaluates an expression, operands left to right (§6.8). The result is a <see cref="Slot"/>: a scalar in
    /// <see cref="Slot.Value"/>, an object (or null for <c>Nothing</c>) or a record in <see cref="Slot.Ref"/>. A record read from a
    /// designator is the live record of that location (assignment copies it, §5.3). Expressions the binder folded carry their value.
    /// Unfolded constant-like expressions (decision I.5) are evaluated here like any other and raise their run-time errors.
    /// </summary>
    ScriptTask<Slot> Eval(Activation act, BoundExpression e)
    {
        // literals and folded constants are checked against a lowered string length limit where evaluated (decision M.2)
        if (e.Constant is { } constant) return ScriptTask<Slot>.FromResult(Slot.Of(CheckLength(constant)));
        switch (e)
        {
            case BoundLiteral l: return ScriptTask<Slot>.FromResult(Slot.Of(CheckLength(l.Value)));
            case BoundNothing: return ScriptTask<Slot>.FromResult(default);
            case BoundVariableReference v: return ScriptTask<Slot>.FromResult(Variable(act.Frame, v.Variable).Location.Slot);
            case BoundWithReference w: return ScriptTask<Slot>.FromResult(ResolvePath(act, w, NoPath, null).Location.Slot);
            default: return EvalAsync(act, e);
        }
    }

    async ScriptTask<Slot> EvalAsync(Activation act, BoundExpression e)
    {
        switch (e)
        {
            case BoundConversion c:
                {
                    var v = (await Eval(act, c.Operand)).Value;
                    return Slot.Of(c.Kind == ConversionKind.Numeric ? ScriptConversions.ToNumeric(v, c.Target.Scalar) : CheckLength(ScriptConversions.Explicit(v, c.Target.Scalar)));
                }
            case BoundUnary u:
                {
                    var v = (await Eval(act, u.Operand)).Value;
                    return Slot.Of(u.Operator == UnaryOperator.Negate ? ScriptOperators.Negate(v) : ScriptOperators.Not(v));
                }
            case BoundBinary b:
                {
                    var left = (await Eval(act, b.Left)).Value;
                    var right = (await Eval(act, b.Right)).Value;
                    return Slot.Of(Binary(b.Operator, left, right));
                }
            case BoundIs i:
                {
                    var left = (await Eval(act, i.Left)).Ref;
                    var right = (await Eval(act, i.Right)).Ref;
                    return Slot.Of(ScriptValue.FromBoolean(ReferenceEquals(left, right)));
                }
            case BoundBuiltinCall call:
                {
                    var args = new ScriptValue[call.Arguments.Count];
                    for (int i = 0; i < args.Length; i++) args[i] = (await Eval(act, call.Arguments[i])).Value;
                    var result = CheckLength(Builtins.Evaluate(call.Function, args));
                    // a string built-in is one bulk operation (§17 work units): the result's length plus the length of every string
                    // argument, in scalar values, summed before ⌊n / 1,024⌋ is taken (decision N.1)
                    Work(StringBuiltinWork(result, args));
                    return Slot.Of(result);
                }
            case BoundIntrinsicCall intrinsic: return await EvalIntrinsic(act, intrinsic);
            case BoundProcedureCall call: return await CallProcedure(act, call);
            case BoundMemberCall call: return await CallMember(act, call);
            case BoundPropertyRead read:
                {
                    var target = await EvalObject(act, read.Target);
                    var value = Host.GetProperty(act.Context, target, read.Member);
                    return Slot.Of(CheckLength(value));
                }
            case BoundReference reference:
                {
                    var path = await PrepareReference(act, reference);
                    return ResolvePath(act, reference, path, null).Location.Slot;
                }
            default:
                throw new InvalidOperationException($"The expression {e.GetType().Name} cannot be evaluated (the program is not executable).");
        }
    }

    ScriptValue Binary(ScriptBinaryOperator op, ScriptValue left, ScriptValue right)
    {
        if (op <= ScriptBinaryOperator.Modulo) return ScriptOperators.Arithmetic(op, left, right);
        if (op == ScriptBinaryOperator.Power) return ScriptOperators.Power(left, right);
        if (op == ScriptBinaryOperator.Concatenate)
        {
            var result = CheckLength(ScriptOperators.Concatenate(left, right));
            Work(StringWork(result));
            return result;
        }
        if (op <= ScriptBinaryOperator.GreaterOrEqual) return ScriptOperators.Compare(op, left, right);
        return ScriptOperators.Logical(op, left, right);
    }

    /// <summary>The size of a string built-in call for <see cref="Work"/>: the scalar values of its result and of all its string arguments
    /// together. A total under 1,024 UTF-16 code units has fewer than 1,024 scalar values and costs no unit, so it is not counted.</summary>
    static long StringBuiltinWork(ScriptValue result, ScriptValue[] args)
    {
        long utf16 = result.Type == ScriptScalarType.String ? result.AsString.Length : 0;
        foreach (var a in args) if (a.Type == ScriptScalarType.String) utf16 += a.AsString.Length;
        if (utf16 < 1024) return 0;
        long n = result.Type == ScriptScalarType.String ? ScalarText.Length(result.AsString) : 0;
        foreach (var a in args) if (a.Type == ScriptScalarType.String) n += ScalarText.Length(a.AsString);
        return n;
    }

    /// <summary>The scalar values of a string value for a single-string bulk operation (concatenation) for <see cref="Work"/> (0 for
    /// strings under 1,024 UTF-16 code units and other values: they cost no unit).</summary>
    static long StringWork(ScriptValue value) =>
        value.Type == ScriptScalarType.String && value.AsString.Length >= 1024 ? ScalarText.Length(value.AsString) : 0;

    /// <summary>The string length limit when the host lowered it (§17: error 14). The value system enforces the default itself.</summary>
    ScriptValue CheckLength(ScriptValue value)
    {
        if (Limits.MaxStringLength < ScalarText.MaxLength && value.Type == ScriptScalarType.String && ScalarText.Length(value.AsString) > Limits.MaxStringLength)
            throw new ScriptErrorException(ScriptErrors.OutOfStringSpace);
        return value;
    }

    /// <summary>An object operand: <c>Nothing</c> is error 91 (§6.1).</summary>
    async ScriptTask<ScriptObject> EvalObject(Activation act, BoundExpression e) =>
        (await Eval(act, e)).Object ?? throw new ScriptErrorException(ScriptErrors.ObjectNotSet);

    async ScriptTask<Slot> EvalIntrinsic(Activation act, BoundIntrinsicCall call)
    {
        var err = act.Fiber.Err;
        switch (call.Intrinsic)
        {
            case Intrinsic.Rnd: return Slot.Of(Random.NextSingle());
            case Intrinsic.Randomize:
                if (call.Arguments[0] is { } seed) Random.Reseed((await Eval(act, seed)).Value.AsLong);
                else Random.Reseed(Seed);
                return default;
            case Intrinsic.LBound or Intrinsic.UBound:
                {
                    var reference = (BoundReference)call.Arguments[0]!;
                    var path = await PrepareReference(act, reference);
                    int dimension = call.Arguments[1] is { } d ? (await Eval(act, d)).Value.AsLong : 1;
                    var array = ResolvePath(act, reference, path, null).Location.Slot.Array;
                    if (!array.HasStorage || dimension < 1 || dimension > array.Rank) throw new ScriptErrorException(ScriptErrors.SubscriptOutOfRange);
                    return Slot.Of(ScriptValue.FromLong(call.Intrinsic == Intrinsic.LBound ? array.Lower![dimension - 1] : array.Upper(dimension - 1)));
                }
            case Intrinsic.LoadCharacter: return Slot.OfObject(Host.LoadCharacter(act.Context, call.Name!));
            case Intrinsic.HostCharacter: return Slot.OfObject(Host.HostCharacter(act.Context, call.Name!));
            case Intrinsic.HostObject: return Slot.OfObject(Host.HostObject(act.Context, call.Name!, call.Interface!));
            case Intrinsic.LoadResource: return Slot.OfObject(Host.LoadResource(act.Context, call.Name!));
            case Intrinsic.LoadResString: return Slot.Of(CheckLength(ScriptValue.FromString(Host.LoadResString(act.Context, call.Name!))));
            case Intrinsic.ErrNumber: return Slot.Of(ScriptValue.FromLong(err.Number));
            case Intrinsic.ErrDescription: return Slot.Of(ScriptValue.FromString(err.Description));
            case Intrinsic.ErrSource: return Slot.Of(ScriptValue.FromString(err.Source));
            case Intrinsic.ErrClear: err.Clear(); return default;
            case Intrinsic.ErrRaise:
                {
                    int number = (await Eval(act, call.Arguments[0]!)).Value.AsLong;
                    string source = call.Arguments.Count > 1 && call.Arguments[1] is { } s ? (await Eval(act, s)).Value.AsString : "";
                    string description = call.Arguments.Count > 2 && call.Arguments[2] is { } t ? (await Eval(act, t)).Value.AsString : "";
                    if (number < 1 || number > 65535) throw new ScriptErrorException(ScriptErrors.InvalidProcedureCall);
                    throw new ScriptErrorException(number, description, source);
                }
            default: throw new InvalidOperationException($"Unknown intrinsic {call.Intrinsic}.");
        }
    }

    // ─────────────────────────────────────────── object members (§8.3, §10.2) ───────────────────────────────────────────

    /// <summary>
    /// A member call: the target (error 91 for <c>Nothing</c>), the arguments in written order (then the filled defaults), the request
    /// limit (1050), the branch lease (§9.4, 1030), then the host call. A pending operation is a blocking point (§9.2); its failure is
    /// raised when the statement resumes. A host function's value is converted to the declared type (1060 when it does not convert).
    /// </summary>
    async ScriptTask<Slot> CallMember(Activation act, BoundMemberCall call)
    {
        var target = await EvalObject(act, call.Target);
        var member = call.Member;
        var args = new object?[member.Parameters.Count];
        var done = new bool[args.Length];
        foreach (int i in call.EvaluationOrder) { args[i] = await Argument(act, call.Arguments[i]); done[i] = true; }
        for (int i = 0; i < args.Length; i++) if (!done[i]) args[i] = await Argument(act, call.Arguments[i]);
        if (member.IsRequest && ++act.Fiber.Execution.Requests > Limits.MaxRequestsPerExecution)
            throw new ScriptErrorException(ScriptErrors.LimitExceeded);
        if (IsOrdinary(member)) Lease(act.Fiber, target);
        var context = act.Context;
        var operation = Host.Invoke(context, target, member, args);
        if (operation.IsPending) await act.Fiber.Block(new OperationWait(operation, member.IsHostCall));
        switch (operation.State)
        {
            case ScriptOperationState.Failed:
                throw new ScriptErrorException(operation.ErrorNumber, operation.ErrorDescription ?? ScriptErrors.Describe(operation.ErrorNumber), operation.ErrorSource);
            case ScriptOperationState.Completed:
                break;
            default:
                throw new ScriptAbort(act.Fiber.Execution.EndRequested);
        }
        if (member.ValueType is not ScalarType type) return default;
        if (operation.Result is { } result && ConvertForEntry(result, type) is { } converted) return Slot.Of(CheckLength(converted));
        throw new ScriptErrorException(ScriptErrors.HostCallFailed, null, target.SourceName);

        async ScriptTask<object?> Argument(Activation act, BoundExpression? e)
        {
            if (e is null) return null;
            var slot = await Eval(act, e);
            return e.Type.IsObject ? slot.Object : slot.Value;
        }
    }

    /// <summary>An ordinary operation (§9.4) leases its object: requests, property writes, <c>DismissBalloon</c> and host methods.</summary>
    static bool IsOrdinary(ObjectMember member) =>
        member.IsRequest || member.IsHostCall || member.Character == CharacterMember.DismissBalloon;

    /// <summary>Leases a character or host object to the branch (§9.4): free, held by this branch or by an enclosing one (which passes it
    /// in), or error 1030 when another branch of the execution holds it.</summary>
    void Lease(ScriptFiber fiber, ScriptObject target)
    {
        var leases = fiber.Execution.Leases;
        if (leases.TryGetValue(target, out var holder) && !ReferenceEquals(holder, fiber) && !holder.IsAncestorOf(fiber))
            throw new ScriptErrorException(ScriptErrors.ObjectBusy, null, target.SourceName);
        leases[target] = fiber;
    }
}
