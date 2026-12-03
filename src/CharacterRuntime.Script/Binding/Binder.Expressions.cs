using CharacterRuntime.Script.Syntax;
using CharacterRuntime.Script.Values;
using static CharacterRuntime.Script.ScriptDiagnosticCodes;

namespace CharacterRuntime.Script.Binding;

internal sealed partial class Binder
{
    // ───────────────────────────── entry points ─────────────────────────────

    /// <summary>Binds an expression in any position (values, references, arrays, calls without value).</summary>
    BoundExpression BindExpression(ScriptExpression e)
    {
        switch (e)
        {
            case LiteralExpression l: return BindLiteral(l);
            case ParenthesizedExpression p: return BindExpression(p.Expression);
            case NameExpression n: return BindName(n);
            case MemberAccessExpression m:
                {
                    if (IsErr(m.Target)) return BindErr(m, null, statement: false, m);
                    var target = MemberTarget(m);
                    return target is null ? new BoundError(m) : BindMemberAccess(m, target, null, statement: false, m);
                }
            case InvocationExpression i: return BindCall(i.Target, i.Arguments, i, statement: false);
            case UnaryExpression u: return BindUnary(u);
            case BinaryExpression b: return BindBinary(b);
            default: return new BoundError(e);
        }
    }

    /// <summary>A value: not a call without value (§7.3) and not a whole array (§5.2).</summary>
    BoundExpression BindValue(ScriptExpression e)
    {
        var bound = RequireValue(BindExpression(e), e);
        if (bound.Type is ArrayType)
        {
            Report(TypeMismatch, e, "A whole array cannot be used here; index it, or pass it to an array parameter (CharacterScript.md §5.2).");
            return new BoundError(e);
        }
        return bound;
    }

    BoundExpression RequireValue(BoundExpression bound, ScriptNode at)
    {
        if (bound.Type is not VoidType) return bound;
        Report(TypeMismatch, at, "This call returns no value: a Sub or a method can only be called as a statement (CharacterScript.md §7.3).");
        return new BoundError(at);
    }

    static bool IsErr(ScriptExpression? target) =>
        target is NameExpression { Name.Kind: ScriptTokenKind.Identifier } n && n.Identifier.Equals("Err", StringComparison.OrdinalIgnoreCase);

    /// <summary>A designator that names storage (§7.4 "assignable arguments"): variables, elements, fields of assignable records and the
    /// reference held by a record <c>With</c>; never a parenthesized expression.</summary>
    static bool Assignable(BoundExpression bound, ScriptExpression syntax) =>
        syntax is not ParenthesizedExpression && bound is BoundReference r && IsAssignable(r);

    static bool IsAssignable(BoundReference r) => r switch
    {
        BoundVariableReference => true,
        BoundElementReference e => IsAssignable(e.Array),
        BoundFieldReference f => f.Record is BoundReference record && IsAssignable(record),
        BoundWithReference w => w.With.IsReference,
        _ => false,
    };

    static BoundLiteral Literal(ScriptNode at, ScriptValue value) => new(at, value) { Constant = value };

    BoundExpression BindLiteral(LiteralExpression l) => l.Token.Kind switch
    {
        ScriptTokenKind.StringLiteral => Literal(l, ScriptValue.FromString(l.Token.StringValue!)),
        ScriptTokenKind.True => Literal(l, ScriptValue.FromBoolean(true)),
        ScriptTokenKind.False => Literal(l, ScriptValue.FromBoolean(false)),
        ScriptTokenKind.Nothing => new BoundNothing(l),
        _ => l.Token.Value is { } v ? Literal(l, v) : new BoundError(l),
    };

    // ───────────────────────────── names ─────────────────────────────

    BoundExpression BindName(NameExpression n)
    {
        if (n.Name.Kind != ScriptTokenKind.Identifier) { NoteBuiltin(n.Name, n.Identifier); return BindBuiltin(n.Identifier, [], n, statement: false, parenthesized: false); }
        var symbol = Lookup(n.Identifier);
        Note(n.Name, symbol);
        if (symbol is null) NoteBuiltin(n.Name, n.Identifier);
        switch (symbol)
        {
            case VariableSymbol v:
                v.Referenced = true;
                return new BoundVariableReference(n, v);
            case ConstantSymbol c:
                c.Referenced = true;
                EvaluateConstant(c);
                return c.Value is { } value ? Literal(n, value) : new BoundError(n);
            case ProcedureSymbol p when ReferenceEquals(p, proc) && p.Result is not null:
                return new BoundVariableReference(n, p.Result);
            case ProcedureSymbol p:
                return BindProcedureCall(p, [], n);
            case null when BuiltinNames.Contains(n.Identifier):
                return BindBuiltin(n.Identifier, [], n, statement: false, parenthesized: false);
            case null:
                Report(UnknownName, n, $"'{n.Identifier}' is not declared; declare it with Dim or Const (CharacterScript.md §5.1).");
                return new BoundError(n);
            default:
                Report(TypeMismatch, n, $"'{symbol.Name}' is not a value.");
                return new BoundError(n);
        }
    }

    /// <summary>A call, an array index or the index of an array field (§15.5 rule 3), decided from the declaration; in statement
    /// position only procedures, methods and built-in subs (§7.3).</summary>
    BoundExpression BindCall(ScriptExpression callee, IReadOnlyList<ArgumentNode> arguments, ScriptNode syntax, bool statement)
    {
        switch (callee)
        {
            case NameExpression n:
                {
                    if (n.Name.Kind != ScriptTokenKind.Identifier) { NoteBuiltin(n.Name, n.Identifier); return BindBuiltin(n.Identifier, arguments, syntax, statement, parenthesized: !statement); }
                    var symbol = Lookup(n.Identifier);
                    Note(n.Name, symbol);
                    if (symbol is null) NoteBuiltin(n.Name, n.Identifier);
                    switch (symbol)
                    {
                        case ProcedureSymbol p: return BindProcedureCall(p, arguments, syntax);
                        case VariableSymbol v when !statement && v.Type is ArrayType:
                            v.Referenced = true;
                            return Index(new BoundVariableReference(n, v), arguments, syntax);
                        case null when BuiltinNames.Contains(n.Identifier): return BindBuiltin(n.Identifier, arguments, syntax, statement, parenthesized: !statement);
                        case null:
                            BindArgumentsForErrors(arguments);
                            Report(UnknownName, n, $"'{n.Identifier}' is not declared (CharacterScript.md §5.1, §7.3).");
                            return new BoundError(syntax);
                        default:
                            BindArgumentsForErrors(arguments);
                            if (symbol is VariableSymbol variable) variable.Referenced = true;
                            Report(TypeMismatch, n, statement ? $"'{symbol.Name}' is not a procedure." : $"'{symbol.Name}' is neither an array nor a function.");
                            return new BoundError(syntax);
                    }
                }
            case MemberAccessExpression m:
                {
                    if (IsErr(m.Target)) return BindErr(m, arguments, statement, syntax);
                    var target = MemberTarget(m);
                    if (target is null) { BindArgumentsForErrors(arguments); return new BoundError(syntax); }
                    return BindMemberAccess(m, target, arguments, statement, syntax);
                }
            default:
                {
                    var bound = BindExpression(callee);
                    BindArgumentsForErrors(arguments);
                    if (!bound.Type.IsLenient) Report(TypeMismatch, callee, statement ? "This is not a procedure." : "Only arrays and functions take arguments in parentheses.");
                    return new BoundError(syntax);
                }
        }
    }

    void BindArgumentsForErrors(IReadOnlyList<ArgumentNode> arguments) { foreach (var a in arguments) BindExpression(a.Value); }

    /// <summary><c>a(i, …)</c> (§5.2): positional Long indexes; for arrays of known rank the count must match (<c>index-count</c>).</summary>
    BoundExpression Index(BoundExpression array, IReadOnlyList<ArgumentNode> arguments, ScriptNode syntax)
    {
        var type = (ArrayType)array.Type;
        bool valid = true;
        foreach (var a in arguments)
        {
            if (a.Name is null) continue;
            Report(UnknownArgument, a.Name, "Array indexes are positional (CharacterScript.md §5.2).");
            valid = false;
        }
        if (invalidArrays.Contains(type)) valid = false;
        else if (type.Rank is int rank && rank != arguments.Count)
        {
            Report(IndexCount, syntax, $"The array has {rank} dimension(s); give {rank} index(es) (CharacterScript.md §5.2).");
            valid = false;
        }
        else if (arguments.Count is 0 or > 8)
        {
            Report(IndexCount, syntax, "An array is indexed with 1 to 8 indexes (CharacterScript.md §5.2).");
            valid = false;
        }
        var indexes = arguments.Select(a => LongValue(a.Value, "an array index")).ToList();
        if (!valid || array is not BoundReference reference) return new BoundError(syntax);
        return new BoundElementReference(syntax, reference, indexes);
    }

    /// <summary><c>target.Member[(args)]</c>: a record field (§5.3) or a member of <c>Character</c>, <c>Resource</c> or a host interface
    /// (§8.3, §10.2, §10.3).</summary>
    BoundExpression BindMemberAccess(MemberAccessExpression m, BoundExpression target, IReadOnlyList<ArgumentNode>? arguments, bool statement, ScriptNode syntax)
    {
        string name = m.Member.Text;
        switch (target.Type)
        {
            case RecordType record:
                {
                    if (record.Field(name) is not { } field)
                    {
                        if (arguments is not null) BindArgumentsForErrors(arguments);
                        Report(UnknownMember, m.Member, $"The record '{record.Name}' has no field '{name}' (CharacterScript.md §5.3).");
                        return new BoundError(syntax);
                    }
                    Note(m.Member, field);
                    var reference = new BoundFieldReference(m, target, field);
                    if (statement)
                    {
                        if (arguments is not null) BindArgumentsForErrors(arguments);
                        Report(TypeMismatch, m.Member, $"'{field.Name}' is a field, not a procedure.");
                        return new BoundError(syntax);
                    }
                    if (arguments is null) return reference;
                    if (field.Type is ArrayType) return Index(reference, arguments, syntax);
                    BindArgumentsForErrors(arguments);
                    Report(TypeMismatch, syntax, $"The field '{field.Name}' is not an array.");
                    return new BoundError(syntax);
                }
            case ObjectType type:
                {
                    var member = MemberCatalog.Find(type, name);
                    Note(m.Member, member);
                    if (member is null)
                    {
                        if (arguments is not null) BindArgumentsForErrors(arguments);
                        if (type.Kind == ObjectKind.Host && type.Interface is null)
                        {
                            Unchecked(m, type);
                            if (arguments is not null && arguments.Count > limits.MaxHostCallArguments)
                                Report(LimitExceeded, arguments[limits.MaxHostCallArguments], $"A host call has at most {limits.MaxHostCallArguments} arguments (CharacterScript.md §17).");
                            if (target is BoundReference) RecordLease(target, syntax);
                            return new BoundUnchecked(syntax);
                        }
                        Report(UnknownMember, m.Member, $"'{type.Name}' has no member '{name}' (CharacterScript.md §8.3, §10.2, §10.3).");
                        return new BoundError(syntax);
                    }
                    if (member.Kind == MemberKind.Property)
                    {
                        if (arguments is { Count: > 0 })
                        {
                            BindArgumentsForErrors(arguments);
                            Report(TooManyArguments, arguments[0], $"The property '{member.Name}' takes no arguments.");
                            return new BoundError(syntax);
                        }
                        if (statement)
                        {
                            Report(TypeMismatch, m.Member, $"'{member.Name}' is a property: read it in an expression or assign it (CharacterScript.md §7.1).");
                            return new BoundError(syntax);
                        }
                        return new BoundPropertyRead(syntax, target, member);
                    }
                    return BindMemberCall(syntax, target, member, arguments ?? []);
                }
            default:
                if (arguments is not null) BindArgumentsForErrors(arguments);
                if (target.Type is UncheckedType) return new BoundUnchecked(syntax);
                if (!target.Type.IsLenient) Report(TypeMismatch, m.Member, $"A value of type {target.Type.Name} has no members.");
                return new BoundError(syntax);
        }
    }

    /// <summary>A member of an interface without description: accepted with the warning <c>unchecked-member</c> (§10.2, §16.3).</summary>
    void Unchecked(MemberAccessExpression m, ObjectType type)
    {
        uncheckedMembers = true;
        Warn(UncheckedMember, m.Member, $"The interface '{type.Name}' is not described: '{m.Member.Text}' is not checked (CharacterScript.md §10.2).");
    }

    // ───────────────────────────── conversions (§6.2) ─────────────────────────────

    /// <summary>A conversion to a scalar type (numeric conversion or a conversion function), folded when the operand is constant.</summary>
    BoundExpression Convert(BoundExpression e, ScalarType target, ScriptNode at, ConversionKind kind = ConversionKind.Numeric, bool foldable = true)
    {
        if (e.Type.IsLenient) return e;
        if (e.Type is ScalarType s && s.Scalar == target.Scalar) return e;
        if (foldable && e.Constant is { } c)
            return Fold(at, () => kind == ConversionKind.Numeric ? ScriptConversions.ToNumeric(c, target.Scalar) : ScriptConversions.Explicit(c, target.Scalar),
                () => new BoundConversion(at, e, target, kind));
        return new BoundConversion(at, e, target, kind);
    }

    /// <summary>Evaluates a constant expression with the run-time rules (§5.1, §6.3). A run-time error is <c>constant-error</c> in a
    /// <c>Const</c> value, a declared bound or an <c>Optional</c> default; elsewhere the expression is left to run time
    /// (<paramref name="runtime"/>), where it raises the error (decision I.5).</summary>
    BoundExpression Fold(ScriptNode at, Func<ScriptValue> evaluate, Func<BoundExpression> runtime)
    {
        try { return Literal(at, evaluate()); }
        catch (ScriptErrorException error)
        {
            if (!constantContext) return runtime();
            Report(ConstantError, at, $"Evaluating this constant expression fails with error {error.Number} ({error.Description}) (CharacterScript.md §5.1).");
            return new BoundError(at);
        }
    }

    /// <summary>Implicit conversion as for assignment (§6.2): numeric to numeric (narrowing included), String, Boolean and records only
    /// to their own type, objects to the same object type or from <c>Nothing</c>.</summary>
    BoundExpression ConvertAssignment(BoundExpression value, BoundType target, ScriptNode at, string what)
    {
        if (target.IsLenient || value.Type.IsLenient) return value;
        switch (target)
        {
            case ScalarType t when value.Type is ScalarType s:
                if (s.IsNumeric && t.IsNumeric) return Convert(value, t, at);
                if (s.Scalar == t.Scalar) return value;
                Report(TypeMismatch, at, $"A {s.Name} cannot be assigned to {what} of type {t.Name} without a conversion; use {Hint(s, t)} (CharacterScript.md §6.2).");
                return new BoundError(at);
            case ObjectType o when value.Type is NothingType || value.Type is ObjectType vo && vo.SameAs(o):
                return value;
            case RecordType r when ReferenceEquals(value.Type, r):
                return value;
        }
        Report(TypeMismatch, at, $"A {value.Type.Name} cannot be assigned to {what} of type {target.Name} (CharacterScript.md §6.2).");
        return new BoundError(at);
    }

    static string Hint(ScalarType from, ScalarType to) => to.Scalar switch
    {
        ScriptScalarType.String => "CStr or &",
        ScriptScalarType.Boolean => "CBool or a comparison",
        _ when from.Scalar == ScriptScalarType.String => "CLng, CDbl or Val",
        _ => "CInt or CLng",
    };

    // ───────────────────────────── operators (§6.3–§6.6) ─────────────────────────────

    BoundExpression BindUnary(UnaryExpression u)
    {
        var operand = BindValue(u.Operand);
        if (operand.Type.IsLenient) return new BoundError(u);
        if (u.Operator.Kind == ScriptTokenKind.Minus)
        {
            if (operand.Type is not ScalarType { IsNumeric: true } t)
            {
                Report(TypeMismatch, u, $"Unary minus needs a number, not {operand.Type.Name} (CharacterScript.md §6.3).");
                return new BoundError(u);
            }
            var type = t.Scalar == ScriptScalarType.Byte ? ScalarType.Integer : t;
            var converted = Convert(operand, type, u.Operand);
            return converted.Constant is { } c ? Fold(u, () => ScriptOperators.Negate(c), () => new BoundUnary(u, UnaryOperator.Negate, converted)) : converted.Type.IsLenient ? converted : new BoundUnary(u, UnaryOperator.Negate, converted);
        }
        BoundExpression value;
        switch (operand.Type)
        {
            case ScalarType { Scalar: ScriptScalarType.Boolean or ScriptScalarType.Byte or ScriptScalarType.Integer or ScriptScalarType.Long }: value = operand; break;
            case ScalarType { Scalar: ScriptScalarType.Single or ScriptScalarType.Double }: value = Convert(operand, ScalarType.Long, u.Operand); break;
            default:
                Report(TypeMismatch, u, $"Not needs a Boolean or a number, not {operand.Type.Name} (CharacterScript.md §6.5).");
                return new BoundError(u);
        }
        return value.Constant is { } v ? Fold(u, () => ScriptOperators.Not(v), () => new BoundUnary(u, UnaryOperator.Not, value)) : value.Type.IsLenient ? value : new BoundUnary(u, UnaryOperator.Not, value);
    }

    BoundExpression BindBinary(BinaryExpression b)
    {
        var left = BindValue(b.Left);
        var right = BindValue(b.Right);
        if (left.Type.IsLenient || right.Type.IsLenient) return new BoundError(b);
        var kind = b.Operator.Kind;
        if (kind == ScriptTokenKind.Is) return BindIs(b, left, right);
        if (kind == ScriptTokenKind.Ampersand)
        {
            if (left.Type is not ScalarType || right.Type is not ScalarType) return Mismatch(b, left, right, "& joins scalar values");
            return MakeBinary(b, ScriptBinaryOperator.Concatenate, Convert(left, ScalarType.String, b.Left, ConversionKind.Explicit), Convert(right, ScalarType.String, b.Right, ConversionKind.Explicit), ScalarType.String);
        }
        var lt = left.Type as ScalarType;
        var rt = right.Type as ScalarType;
        switch (kind)
        {
            case ScriptTokenKind.Plus or ScriptTokenKind.Minus or ScriptTokenKind.Asterisk:
                {
                    var op = kind == ScriptTokenKind.Plus ? ScriptBinaryOperator.Add : kind == ScriptTokenKind.Minus ? ScriptBinaryOperator.Subtract : ScriptBinaryOperator.Multiply;
                    if (kind == ScriptTokenKind.Plus && lt?.Scalar == ScriptScalarType.String && rt?.Scalar == ScriptScalarType.String)
                        return MakeBinary(b, ScriptBinaryOperator.Concatenate, left, right, ScalarType.String);
                    if (lt is not { IsNumeric: true } || rt is not { IsNumeric: true })
                        return Mismatch(b, left, right, kind == ScriptTokenKind.Plus ? "+ adds two numbers or joins two Strings; use & to join other values" : "arithmetic needs numbers");
                    var type = ArithmeticType(lt, rt);
                    return MakeBinary(b, op, Convert(left, type, b.Left), Convert(right, type, b.Right), type);
                }
            case ScriptTokenKind.Slash:
                {
                    if (lt is not { IsNumeric: true } || rt is not { IsNumeric: true }) return Mismatch(b, left, right, "/ needs numbers");
                    var type = DivisionType(lt, rt);
                    return MakeBinary(b, ScriptBinaryOperator.Divide, Convert(left, type, b.Left), Convert(right, type, b.Right), type);
                }
            case ScriptTokenKind.Backslash or ScriptTokenKind.Mod:
                {
                    if (lt is not { IsNumeric: true } || rt is not { IsNumeric: true }) return Mismatch(b, left, right, "\\ and Mod need numbers");
                    var type = IntegerDivisionType(lt, rt);
                    return MakeBinary(b, kind == ScriptTokenKind.Mod ? ScriptBinaryOperator.Modulo : ScriptBinaryOperator.IntegerDivide, Convert(left, type, b.Left), Convert(right, type, b.Right), type);
                }
            case ScriptTokenKind.Caret:
                if (lt is not { IsNumeric: true } || rt is not { IsNumeric: true }) return Mismatch(b, left, right, "^ needs numbers");
                return MakeBinary(b, ScriptBinaryOperator.Power, Convert(left, ScalarType.Double, b.Left), Convert(right, ScalarType.Double, b.Right), ScalarType.Double);
            case ScriptTokenKind.Equals or ScriptTokenKind.NotEquals or ScriptTokenKind.Less or ScriptTokenKind.Greater or ScriptTokenKind.LessOrEqual or ScriptTokenKind.GreaterOrEqual:
                {
                    var op = ComparisonOperator(kind);
                    if (lt is { IsNumeric: true } && rt is { IsNumeric: true })
                        return MakeBinary(b, op, Convert(left, ScalarType.Double, b.Left), Convert(right, ScalarType.Double, b.Right), ScalarType.Boolean);
                    if (lt?.Scalar == ScriptScalarType.String && rt?.Scalar == ScriptScalarType.String) return MakeBinary(b, op, left, right, ScalarType.Boolean);
                    if (lt?.Scalar == ScriptScalarType.Boolean && rt?.Scalar == ScriptScalarType.Boolean)
                    {
                        if (op is ScriptBinaryOperator.Equal or ScriptBinaryOperator.NotEqual) return MakeBinary(b, op, left, right, ScalarType.Boolean);
                        return Mismatch(b, left, right, "Booleans compare with = and <> only");
                    }
                    return Mismatch(b, left, right, left.Type.IsObject || right.Type.IsObject ? "objects are compared with Is" : "comparison needs two numbers, two Strings or two Booleans");
                }
            default:
                {
                    var op = kind switch
                    {
                        ScriptTokenKind.And => ScriptBinaryOperator.And, ScriptTokenKind.Or => ScriptBinaryOperator.Or, ScriptTokenKind.Xor => ScriptBinaryOperator.Xor,
                        ScriptTokenKind.Eqv => ScriptBinaryOperator.Eqv, _ => ScriptBinaryOperator.Imp,
                    };
                    if (lt?.Scalar == ScriptScalarType.Boolean && rt?.Scalar == ScriptScalarType.Boolean) return MakeBinary(b, op, left, right, ScalarType.Boolean);
                    if (lt is not { IsNumeric: true } || rt is not { IsNumeric: true }) return Mismatch(b, left, right, "logical operators need two Booleans or two numbers");
                    var type = !lt.IsIntegral || !rt.IsIntegral ? ScalarType.Long : IntegerDivisionType(lt, rt);
                    return MakeBinary(b, op, Convert(left, type, b.Left), Convert(right, type, b.Right), type);
                }
        }
    }

    BoundExpression Mismatch(BinaryExpression b, BoundExpression left, BoundExpression right, string rule)
    {
        Report(TypeMismatch, b, $"Type mismatch: {left.Type.Name} {b.Operator.Text} {right.Type.Name} — {rule} (CharacterScript.md §6.2–§6.6).");
        return new BoundError(b);
    }

    BoundExpression BindIs(BinaryExpression b, BoundExpression left, BoundExpression right)
    {
        bool compatible = (left.Type, right.Type) switch
        {
            (NothingType, NothingType) or (NothingType, ObjectType) or (ObjectType, NothingType) => true,
            (ObjectType l, ObjectType r) => l.SameAs(r),
            _ => false,
        };
        if (!compatible) return Mismatch(b, left, right, "Is compares two references of the same object type or Nothing");
        return new BoundIs(b, left, right);
    }

    BoundExpression MakeBinary(BinaryExpression b, ScriptBinaryOperator op, BoundExpression left, BoundExpression right, ScalarType type)
    {
        if (left.Type.IsLenient || right.Type.IsLenient) return new BoundError(b);
        if (left.Constant is { } l && right.Constant is { } r) return Fold(b, () => Evaluate(op, l, r), () => new BoundBinary(b, op, left, right, type));
        return new BoundBinary(b, op, left, right, type);
    }

    /// <summary>The evaluation the Values contract defines for each operator.</summary>
    internal static ScriptValue Evaluate(ScriptBinaryOperator op, ScriptValue left, ScriptValue right) => op switch
    {
        <= ScriptBinaryOperator.Modulo => ScriptOperators.Arithmetic(op, left, right),
        ScriptBinaryOperator.Power => ScriptOperators.Power(left, right),
        ScriptBinaryOperator.Concatenate => ScriptOperators.Concatenate(left, right),
        <= ScriptBinaryOperator.GreaterOrEqual => ScriptOperators.Compare(op, left, right),
        _ => ScriptOperators.Logical(op, left, right),
    };

    /// <summary><c>+ - *</c> (§6.3): the higher rank, except Single with Long gives Double.</summary>
    internal static ScalarType ArithmeticType(ScalarType a, ScalarType b)
    {
        if (a.Scalar == ScriptScalarType.Single && b.Scalar == ScriptScalarType.Long || a.Scalar == ScriptScalarType.Long && b.Scalar == ScriptScalarType.Single) return ScalarType.Double;
        return a.Scalar >= b.Scalar ? a : b;
    }

    /// <summary><c>/</c> (§6.3): Single when one operand is Single and the other Byte, Integer or Single; otherwise Double.</summary>
    internal static ScalarType DivisionType(ScalarType a, ScalarType b)
    {
        static bool Small(ScalarType t) => t.Scalar is ScriptScalarType.Byte or ScriptScalarType.Integer or ScriptScalarType.Single;
        return a.Scalar == ScriptScalarType.Single && Small(b) || b.Scalar == ScriptScalarType.Single && Small(a) ? ScalarType.Single : ScalarType.Double;
    }

    /// <summary><c>\</c>, <c>Mod</c> and bitwise operators (§6.3, §6.5): Byte when both are Byte, Integer when both are Byte or Integer,
    /// otherwise Long.</summary>
    internal static ScalarType IntegerDivisionType(ScalarType a, ScalarType b)
    {
        if (a.Scalar == ScriptScalarType.Byte && b.Scalar == ScriptScalarType.Byte) return ScalarType.Byte;
        if (a.Scalar <= ScriptScalarType.Integer && b.Scalar <= ScriptScalarType.Integer) return ScalarType.Integer;
        return ScalarType.Long;
    }
}
