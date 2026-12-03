using CharacterRuntime.Script.Syntax;
using CharacterRuntime.Script.Values;
using static CharacterRuntime.Script.ScriptDiagnosticCodes;

namespace CharacterRuntime.Script.Binding;

internal sealed partial class Binder
{
    // ───────────────────────────── argument lists (§7.3) ─────────────────────────────

    /// <summary>Places arguments on parameters: positional first, then named; each parameter at most once
    /// (<c>duplicate-argument</c>, <c>unknown-argument</c>, <c>too-many-arguments</c>, <c>missing-argument</c>).</summary>
    ArgumentNode?[]? PlaceArguments(IReadOnlyList<string> names, IReadOnlyList<bool> optional, IReadOnlyList<ArgumentNode> arguments, ScriptNode syntax, string what, List<int> order)
    {
        var slots = PlaceArguments(names, optional, arguments, syntax, what, order, out bool valid);
        if (valid) return slots;
        foreach (var a in slots) if (a is not null) BindExpression(a.Value);
        return null;
    }

    ArgumentNode?[] PlaceArguments(IReadOnlyList<string> names, IReadOnlyList<bool> optional, IReadOnlyList<ArgumentNode> arguments, ScriptNode syntax, string what, List<int> order, out bool valid)
    {
        var slots = new ArgumentNode?[names.Count];
        valid = true;
        int position = 0;
        foreach (var a in arguments)
        {
            int index;
            if (a.Name is { } name)
            {
                index = -1;
                for (int i = 0; i < names.Count; i++) if (names[i].Equals(name.Text, StringComparison.OrdinalIgnoreCase)) { index = i; break; }
                if (index < 0)
                {
                    Report(UnknownArgument, name, $"{Capitalize(what)} has no parameter '{name.Text}' (CharacterScript.md §7.3).");
                    valid = false; BindExpression(a.Value); continue;
                }
            }
            else
            {
                index = position++;
                if (index >= names.Count)
                {
                    if (index == names.Count) Report(TooManyArguments, a, $"{Capitalize(what)} takes {names.Count} argument(s) (CharacterScript.md §7.3).");
                    valid = false; BindExpression(a.Value); continue;
                }
            }
            if (slots[index] is not null)
            {
                Report(DuplicateArgument, a, $"The parameter '{names[index]}' is given twice (CharacterScript.md §7.3).");
                valid = false; BindExpression(a.Value); continue;
            }
            slots[index] = a;
            order.Add(index);
        }
        for (int i = 0; i < names.Count; i++)
        {
            if (slots[i] is not null || optional[i]) continue;
            Report(MissingArgument, syntax, $"{Capitalize(what)} needs the argument '{names[i]}' (CharacterScript.md §7.3).");
            valid = false;
        }
        return slots;
    }

    /// <summary>A call of a script procedure (§7.3, §7.4) with <c>ByVal</c>, <c>ByRef</c>, array and omitted optional arguments.</summary>
    BoundExpression BindProcedureCall(ProcedureSymbol p, IReadOnlyList<ArgumentNode> arguments, ScriptNode syntax)
    {
        var order = new List<int>();
        var slots = PlaceArguments([.. p.Parameters.Select(x => x.Name)], [.. p.Parameters.Select(x => x.IsOptional)], arguments, syntax, $"'{p.Name}'", order);
        if (slots is null) return new BoundError(syntax);
        var bound = new BoundArgument[p.Parameters.Count];
        var kinds = new ArgumentKind[p.Parameters.Count];
        var roots = new VariableSymbol?[p.Parameters.Count];
        var argumentSyntax = new ScriptNode?[p.Parameters.Count];
        bool valid = true;
        for (int i = 0; i < bound.Length; i++)
        {
            var parameter = p.Parameters[i];
            if (slots[i] is not { } argument)
            {
                bound[i] = new BoundArgument(ArgumentKind.Default, null, parameter.Default);
                kinds[i] = ArgumentKind.Default;
                continue;
            }
            var value = BindExpression(argument.Value);
            argumentSyntax[i] = argument.Value;
            roots[i] = (value as BoundReference)?.Root;
            var result = BindArgument(parameter, argument.Value, value);
            if (result is null) { valid = false; continue; }
            bound[i] = result;
            kinds[i] = result.Kind;
            if (result.Kind == ArgumentKind.Reference && parameter.Type is ObjectType && roots[i] is { } root) sourceUnknown.Add(root);
        }
        if (!valid) return new BoundError(syntax);
        RecordCall(new CallSite(p, kinds, roots, syntax, argumentSyntax));
        return new BoundProcedureCall(syntax, p, bound, order);
    }

    BoundArgument? BindArgument(VariableSymbol parameter, ScriptExpression syntax, BoundExpression value)
    {
        if (value.Type.IsLenient || parameter.Type.IsLenient) return new BoundArgument(ArgumentKind.Temporary, value);
        string what = $"the parameter '{parameter.Name}'";
        switch (parameter.Passing)
        {
            case ParameterPassing.Array:
                {
                    var element = ((ArrayType)parameter.Type).Element;
                    if (Assignable(value, syntax) && value.Type is ArrayType a && TypeFacts.SameType(a.Element, element)) return new BoundArgument(ArgumentKind.Array, value);
                    Report(ByRefTypeMismatch, syntax, $"{Capitalize(what)} is an array of {element.Name}: pass an array variable or field of exactly that element type (CharacterScript.md §5.2).");
                    return null;
                }
            case ParameterPassing.ByVal:
                {
                    var v = RequireValue(value, syntax);
                    if (v.Type is ArrayType) { Report(TypeMismatch, syntax, "A whole array can only be passed to an array parameter (CharacterScript.md §5.2)."); return null; }
                    var converted = ConvertAssignment(v, parameter.Type, syntax, what);
                    return converted is BoundError ? null : new BoundArgument(ArgumentKind.Value, converted);
                }
            default:
                {
                    if (Assignable(value, syntax))
                    {
                        if (TypeFacts.SameType(value.Type, parameter.Type) && value.Type is not ArrayType) return new BoundArgument(ArgumentKind.Reference, value);
                        Report(ByRefTypeMismatch, syntax, $"A {value.Type.Name} variable cannot be passed to the ByRef parameter '{parameter.Name}' of type {parameter.Type.Name}; pass (expression) to pass a converted copy, or declare the parameter ByVal (CharacterScript.md §7.4).");
                        return null;
                    }
                    var v = RequireValue(value, syntax);
                    if (v.Type is ArrayType) { Report(TypeMismatch, syntax, "A whole array can only be passed to an array parameter (CharacterScript.md §5.2)."); return null; }
                    var converted = ConvertAssignment(v, parameter.Type, syntax, what);
                    return converted is BoundError ? null : new BoundArgument(ArgumentKind.Temporary, converted);
                }
        }
    }

    /// <summary>By-value arguments of members and events: converted as for assignment; null for an omitted optional parameter without
    /// default; defaults filled.</summary>
    List<BoundExpression?>? BindValueArguments(IReadOnlyList<MemberParameter> parameters, IReadOnlyList<ArgumentNode> arguments, ScriptNode syntax, string what, out List<int> order)
    {
        order = [];
        var slots = PlaceArguments([.. parameters.Select(x => x.Name)], [.. parameters.Select(x => x.IsOptional)], arguments, syntax, what, order);
        if (slots is null) return null;
        var values = new List<BoundExpression?>();
        bool valid = true;
        for (int i = 0; i < parameters.Count; i++)
        {
            var parameter = parameters[i];
            if (slots[i] is not { } argument)
            {
                values.Add(parameter.Default is { } d ? Literal(syntax, d) : null);
                continue;
            }
            var converted = ConvertAssignment(BindValue(argument.Value), parameter.Type, argument.Value, $"the parameter '{parameter.Name}'");
            if (converted is BoundError) valid = false;
            values.Add(converted);
        }
        return valid ? values : null;
    }

    BoundExpression BindMemberCall(ScriptNode syntax, BoundExpression target, ObjectMember member, IReadOnlyList<ArgumentNode> arguments)
    {
        var values = BindValueArguments(member.Parameters, arguments, syntax, $"'{member.Name}'", out var order);
        if (values is null) return new BoundError(syntax);
        var call = new BoundMemberCall(syntax, target, member, values, order);
        if (member.IsRequest || member.Character == CharacterMember.DismissBalloon || member.Owner == ObjectKind.Host) RecordLease(target, syntax);
        if (member.Character is CharacterMember.Play or CharacterMember.PlayState or CharacterMember.Speak) requestChecks.Add((call, currentStatement));
        return call;
    }

    // ───────────────────────────── built-in functions (§11) ─────────────────────────────

    /// <summary>A built-in function, constant or sub by name (the <c>$</c> form means the same, §11). Arguments are positional only
    /// (decision B.2: a named argument is <c>unknown-argument</c>).</summary>
    BoundExpression BindBuiltin(string spelling, IReadOnlyList<ArgumentNode> arguments, ScriptNode syntax, bool statement, bool parenthesized)
    {
        string name = spelling.TrimEnd('$');
        foreach (var a in arguments)
        {
            if (a.Name is null) continue;
            Report(UnknownArgument, a.Name, $"Built-in functions take positional arguments only (CharacterScript.md §11, decision B.2).");
            BindArgumentsForErrors(arguments);
            return new BoundError(syntax);
        }
        bool Count(int min, int max)
        {
            if (arguments.Count < min) { Report(MissingArgument, syntax, $"{name} needs {(min == max ? $"{min}" : $"at least {min}")} argument(s) (CharacterScript.md §11)."); BindArgumentsForErrors(arguments); return false; }
            if (arguments.Count > max) { Report(TooManyArguments, arguments[max], $"{name} takes {(min == max ? $"{max}" : $"at most {max}")} argument(s) (CharacterScript.md §11)."); BindArgumentsForErrors(arguments); return false; }
            return true;
        }
        BoundExpression? Typed(int i, char kind)
        {
            var e = arguments[i].Value;
            var v = BindValue(e);
            if (v.Type.IsLenient) return null;
            switch (kind)
            {
                case 'S':
                    if (v.Type.Is(ScriptScalarType.String)) return v;
                    Report(TypeMismatch, e, $"{name} needs a String here, not {v.Type.Name}; use CStr (CharacterScript.md §11)."); return null;
                case 'L' or 'D':
                    if (v.Type.IsNumeric()) return Convert(v, kind == 'L' ? ScalarType.Long : ScalarType.Double, e);
                    Report(TypeMismatch, e, $"{name} needs a number here, not {v.Type.Name} (CharacterScript.md §11)."); return null;
                case 'N':
                    if (v.Type.IsNumeric()) return v;
                    Report(TypeMismatch, e, $"{name} needs a number, not {v.Type.Name} (CharacterScript.md §11)."); return null;
                default:
                    if (v.Type is ScalarType) return v;
                    Report(TypeMismatch, e, $"{name} needs a scalar value, not {v.Type.Name} (CharacterScript.md §11)."); return null;
            }
        }
        BoundExpression Pure(BuiltinFunction function, string kinds, BoundType? result = null, int optionalFrom = int.MaxValue, params ScriptValue[] fills)
        {
            if (!Count(Math.Min(optionalFrom, kinds.Length), kinds.Length)) return new BoundError(syntax);
            var values = new List<BoundExpression>();
            bool valid = true;
            for (int i = 0; i < arguments.Count; i++) { var v = Typed(i, kinds[i]); if (v is null) valid = false; else values.Add(v); }
            if (!valid) return new BoundError(syntax);
            for (int i = arguments.Count; i < kinds.Length && i - optionalFrom < fills.Length; i++) values.Add(Literal(syntax, fills[i - optionalFrom]));
            var type = result ?? values[0].Type;
            bool constant = function is BuiltinFunction.Len or BuiltinFunction.Chr or BuiltinFunction.Abs && values.All(v => v.Constant is not null);
            if (constant) return Fold(syntax, () => Builtins.Evaluate(function, [.. values.Select(v => v.Constant!.Value)]), () => new BoundBuiltinCall(syntax, function, values, type));
            return new BoundBuiltinCall(syntax, function, values, type);
        }
        BoundExpression Conversion(ScalarType target, bool constant)
        {
            if (!Count(1, 1)) return new BoundError(syntax);
            var v = Typed(0, 'X');
            return v is null ? new BoundError(syntax) : Convert(v, target, syntax, ConversionKind.Explicit, constant);
        }
        BoundExpression Value(ScriptValue value)
        {
            if (arguments.Count > 0 || parenthesized && syntax is InvocationExpression) { Report(TooManyArguments, syntax, $"{name} is a constant and takes no arguments (CharacterScript.md §11)."); BindArgumentsForErrors(arguments); return new BoundError(syntax); }
            return Literal(syntax, value);
        }
        var S = ScalarType.String; var L = ScalarType.Long; var D = ScalarType.Double;
        switch (name.ToUpperInvariant())
        {
            case "LEN": return Pure(BuiltinFunction.Len, "S", L);
            case "LEFT": return Pure(BuiltinFunction.Left, "SL", S);
            case "RIGHT": return Pure(BuiltinFunction.Right, "SL", S);
            case "MID": return Pure(BuiltinFunction.Mid, "SLL", S, optionalFrom: 2);
            case "INSTR":
                if (arguments.Count == 2) return Pure(BuiltinFunction.InStr, "SS", L) is BoundBuiltinCall c2 ? new BoundBuiltinCall(syntax, BuiltinFunction.InStr, [Literal(syntax, ScriptValue.FromLong(1)), .. c2.Arguments], L) : new BoundError(syntax);
                return Pure(BuiltinFunction.InStr, "LSS", L, optionalFrom: 2);
            case "INSTRREV": return Pure(BuiltinFunction.InStrRev, "SSL", L, 2, ScriptValue.FromLong(-1));
            case "UCASE": return Pure(BuiltinFunction.UCase, "S", S);
            case "LCASE": return Pure(BuiltinFunction.LCase, "S", S);
            case "TRIM": return Pure(BuiltinFunction.Trim, "S", S);
            case "LTRIM": return Pure(BuiltinFunction.LTrim, "S", S);
            case "RTRIM": return Pure(BuiltinFunction.RTrim, "S", S);
            case "SPACE": return Pure(BuiltinFunction.Space, "L", S);
            case "STRING":
                {
                    if (!Count(2, 2)) return new BoundError(syntax);
                    var n = Typed(0, 'L');
                    var c = BindValue(arguments[1].Value);
                    if (n is null || c.Type.IsLenient) return new BoundError(syntax);
                    if (c.Type.Is(ScriptScalarType.String)) return new BoundBuiltinCall(syntax, BuiltinFunction.StringOfString, [n, c], S);
                    if (c.Type.IsNumeric()) return new BoundBuiltinCall(syntax, BuiltinFunction.StringOfCode, [n, Convert(c, L, arguments[1].Value)], S);
                    Report(TypeMismatch, arguments[1].Value, $"String$ repeats a String or a character code, not {c.Type.Name} (CharacterScript.md §11.1).");
                    return new BoundError(syntax);
                }
            case "REPLACE": return Pure(BuiltinFunction.Replace, "SSSLL", S, 3, ScriptValue.FromLong(1), ScriptValue.FromLong(-1));
            case "ASC": return Pure(BuiltinFunction.Asc, "S", L);
            case "CHR": return Pure(BuiltinFunction.Chr, "L", S);
            case "STR": return Pure(BuiltinFunction.Str, "N", S);
            case "VAL": return Pure(BuiltinFunction.Val, "S", D);
            case "HEX": return Pure(BuiltinFunction.Hex, "L", S);
            case "OCT": return Pure(BuiltinFunction.Oct, "L", S);
            case "ABS": return Pure(BuiltinFunction.Abs, "N");
            case "SGN": return Pure(BuiltinFunction.Sgn, "N", ScalarType.Integer);
            case "INT": return Pure(BuiltinFunction.Int, "N");
            case "FIX": return Pure(BuiltinFunction.Fix, "N");
            case "ROUND": return Pure(BuiltinFunction.Round, "NL", null, 1, ScriptValue.FromLong(0));
            case "SQR": return Pure(BuiltinFunction.Sqr, "D", D);
            case "SIN": return Pure(BuiltinFunction.Sin, "D", D);
            case "COS": return Pure(BuiltinFunction.Cos, "D", D);
            case "TAN": return Pure(BuiltinFunction.Tan, "D", D);
            case "ATN": return Pure(BuiltinFunction.Atn, "D", D);
            case "LOG": return Pure(BuiltinFunction.Log, "D", D);
            case "EXP": return Pure(BuiltinFunction.Exp, "D", D);
            case "CBYTE": return Conversion(ScalarType.Byte, true);
            case "CINT": return Conversion(ScalarType.Integer, true);
            case "CLNG": return Conversion(ScalarType.Long, true);
            case "CSNG": return Conversion(ScalarType.Single, true);
            case "CDBL": return Conversion(ScalarType.Double, true);
            case "CBOOL": return Conversion(ScalarType.Boolean, false);
            case "CSTR": return Conversion(ScalarType.String, false);
            case "PI": return Value(ScriptValue.FromDouble(Math.PI));
            case "VBCRLF": return Value(ScriptValue.FromString("\r\n"));
            case "VBLF": return Value(ScriptValue.FromString("\n"));
            case "VBTAB": return Value(ScriptValue.FromString("\t"));
            case "RND":
                if (!Count(0, 0)) return new BoundError(syntax);
                return new BoundIntrinsicCall(syntax, Intrinsic.Rnd, [], ScalarType.Single);
            case "RANDOMIZE":
                {
                    if (!Count(0, 1)) return new BoundError(syntax);
                    if (arguments.Count == 0) return new BoundIntrinsicCall(syntax, Intrinsic.Randomize, [null], VoidType.Instance);
                    var seed = Typed(0, 'X');
                    return seed is null ? new BoundError(syntax) : new BoundIntrinsicCall(syntax, Intrinsic.Randomize, [Convert(seed, L, arguments[0].Value, ConversionKind.Explicit, false)], VoidType.Instance);
                }
            case "LBOUND" or "UBOUND":
                {
                    if (!Count(1, 2)) return new BoundError(syntax);
                    var array = BindExpression(arguments[0].Value);
                    BoundExpression? dimension = arguments.Count == 2 ? Typed(1, 'L') : null;
                    if (array.Type.IsLenient || arguments.Count == 2 && dimension is null) return new BoundError(syntax);
                    if (array is not BoundReference || array.Type is not ArrayType)
                    {
                        Report(TypeMismatch, arguments[0].Value, $"{name} needs an array (CharacterScript.md §5.2).");
                        return new BoundError(syntax);
                    }
                    return new BoundIntrinsicCall(syntax, name.Equals("LBound", StringComparison.OrdinalIgnoreCase) ? Intrinsic.LBound : Intrinsic.UBound, [array, dimension], L);
                }
            case "LOADCHARACTER" or "HOSTCHARACTER" or "LOADRESOURCE" or "LOADRESSTRING":
                {
                    if (!Count(1, 1)) return new BoundError(syntax);
                    var id = ConstantName(arguments[0].Value, name);
                    if (id is null) return new BoundError(syntax);
                    var intrinsic = name.ToUpperInvariant() switch
                    {
                        "LOADCHARACTER" => Intrinsic.LoadCharacter, "HOSTCHARACTER" => Intrinsic.HostCharacter,
                        "LOADRESOURCE" => Intrinsic.LoadResource, _ => Intrinsic.LoadResString,
                    };
                    ResolveObjectName(intrinsic, id, arguments[0].Value);
                    BoundType type = intrinsic switch { Intrinsic.LoadResource => ObjectType.Resource, Intrinsic.LoadResString => S, _ => ObjectType.Character };
                    return new BoundIntrinsicCall(syntax, intrinsic, [], type) { Name = id };
                }
            case "HOSTOBJECT":
                BindArgumentsForErrors(arguments);
                Report(TypeMismatch, syntax, "HostObject(\"name\") is assigned with Set to a variable of a host interface type, which gives the interface (CharacterScript.md §10.2).");
                return new BoundError(syntax);
            case "ERR":
                BindArgumentsForErrors(arguments);
                Report(TypeMismatch, syntax, "Err is used through its members: Err.Number, Err.Description, Err.Source, Err.Raise, Err.Clear (CharacterScript.md §12.2).");
                return new BoundError(syntax);
            default:
                BindArgumentsForErrors(arguments);
                Report(UnknownName, syntax, $"'{spelling}' is not declared.");
                return new BoundError(syntax);
        }
    }

    /// <summary>The constant String argument of <c>LoadCharacter</c>, <c>HostCharacter</c>, <c>HostObject</c>, <c>LoadResource</c> and
    /// <c>LoadResString</c> (§8.1, §10.3: <c>dynamic-name</c> otherwise).</summary>
    string? ConstantName(ScriptExpression syntax, string function)
    {
        var value = BindValue(syntax);
        if (value.Type.IsLenient) return null;
        if (!value.Type.Is(ScriptScalarType.String))
        {
            Report(TypeMismatch, syntax, $"{function} takes a String (CharacterScript.md §8.1, §10.3).");
            return null;
        }
        if (value.Constant is not { } constant)
        {
            Report(DynamicName, syntax, $"The argument of {function} must be a constant String expression, so that tools know every name without running the script (CharacterScript.md §8.1, §10.3).");
            return null;
        }
        return constant.AsString;
    }

    /// <summary><c>Set x = HostObject("name")</c> (§10.2): the object takes the interface type of the target.</summary>
    BoundExpression BindHostObject(InvocationExpression invocation, ObjectType target)
    {
        if (invocation.Target is NameExpression hostObjectName) NoteBuiltin(hostObjectName.Name, "HostObject");
        foreach (var a in invocation.Arguments)
        {
            if (a.Name is null) continue;
            Report(UnknownArgument, a.Name, "Built-in functions take positional arguments only (CharacterScript.md §11, decision B.2).");
            return new BoundError(invocation);
        }
        if (invocation.Arguments.Count != 1)
        {
            BindArgumentsForErrors(invocation.Arguments);
            Report(invocation.Arguments.Count == 0 ? MissingArgument : TooManyArguments, invocation, "HostObject takes one argument, the binding name (CharacterScript.md §10.2).");
            return new BoundError(invocation);
        }
        var name = ConstantName(invocation.Arguments[0].Value, "HostObject");
        if (name is null) return new BoundError(invocation);
        if (target.Kind != ObjectKind.Host)
        {
            Report(TypeMismatch, invocation, target.Kind == ObjectKind.Character
                ? "HostObject gives host objects; a character bound by the host is obtained with HostCharacter (CharacterScript.md §8.1)."
                : $"HostObject gives host objects, not {target.Name} (CharacterScript.md §10.2).");
            return new BoundError(invocation);
        }
        if (!hostObjects.Any(h => h.Name == name && h.Interface.Equals(target.Name, StringComparison.OrdinalIgnoreCase))) hostObjects.Add((name, target.Name));
        if (env?.HostObjects is { } bindings)
        {
            var binding = bindings.FirstOrDefault(b => b.Name == name);
            if (binding is null)
                Report(HostObjectMissing, invocation.Arguments[0].Value, $"The host binds no object named \"{name}\" (CharacterScript.md §10.1, §10.2).");
            else if (env.Interfaces is { } interfaces && !interfaces.Any(i => string.Equals(i.Name, binding.Interface, StringComparison.OrdinalIgnoreCase)))
                Report(UnknownInterface, invocation.Arguments[0].Value, $"The host object \"{name}\" has the interface {binding.Interface}, which the environment does not describe (CharacterScript.md §10.2, decision J.1).");
            else if (!binding.Interface.Equals(target.Name, StringComparison.OrdinalIgnoreCase))
                Report(InterfaceMismatch, invocation.Arguments[0].Value, $"The host object \"{name}\" has the interface {binding.Interface}, not {target.Name} (CharacterScript.md §10.2).");
        }
        return new BoundIntrinsicCall(invocation, Intrinsic.HostObject, [], target) { Name = name, Interface = target.Name };
    }

    // ───────────────────────────── Err (§12.2) ─────────────────────────────

    BoundExpression BindErr(MemberAccessExpression m, IReadOnlyList<ArgumentNode>? arguments, bool statement, ScriptNode syntax)
    {
        arguments ??= [];
        string member = m.Member.Text;
        if (m.Target is NameExpression errName) NoteBuiltin(errName.Name, "Err");
        if (SemanticCatalog.ErrMember(member) is { } errMember) Note(m.Member, errMember);
        Intrinsic? property = member.ToUpperInvariant() switch { "NUMBER" => Intrinsic.ErrNumber, "DESCRIPTION" => Intrinsic.ErrDescription, "SOURCE" => Intrinsic.ErrSource, _ => null };
        if (property is { } p)
        {
            if (arguments.Count > 0) { BindArgumentsForErrors(arguments); Report(TooManyArguments, arguments[0], $"Err.{member} takes no arguments."); return new BoundError(syntax); }
            if (statement) { Report(TypeMismatch, m, $"Err.{member} is a property, not a statement (CharacterScript.md §12.2)."); return new BoundError(syntax); }
            return new BoundIntrinsicCall(syntax, p, [], p == Intrinsic.ErrNumber ? ScalarType.Long : ScalarType.String);
        }
        if (member.Equals("Clear", StringComparison.OrdinalIgnoreCase))
        {
            if (arguments.Count > 0) { BindArgumentsForErrors(arguments); Report(TooManyArguments, arguments[0], "Err.Clear takes no arguments."); return new BoundError(syntax); }
            return new BoundIntrinsicCall(syntax, Intrinsic.ErrClear, [], VoidType.Instance);
        }
        if (member.Equals("Raise", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var a in arguments)
            {
                if (a.Name is null) continue;
                BindArgumentsForErrors(arguments);
                Report(UnknownArgument, a.Name, "Err.Raise takes positional arguments only: number[, source[, description]] (CharacterScript.md §12.2, coordinator decision E.4).");
                return new BoundError(syntax);
            }
            if (arguments.Count == 0) { Report(MissingArgument, syntax, "Err.Raise needs an error number (CharacterScript.md §12.2)."); return new BoundError(syntax); }
            if (arguments.Count > 3) { BindArgumentsForErrors(arguments); Report(TooManyArguments, arguments[3], "Err.Raise takes number[, source[, description]] (CharacterScript.md §12.2)."); return new BoundError(syntax); }
            var values = new List<BoundExpression?>();
            bool valid = true;
            for (int i = 0; i < 3; i++)
            {
                if (i >= arguments.Count) { values.Add(null); continue; }
                var e = arguments[i].Value;
                var v = BindValue(e);
                if (v.Type.IsLenient) { valid = false; continue; }
                if (i == 0 ? !v.Type.IsNumeric() : !v.Type.Is(ScriptScalarType.String))
                {
                    Report(TypeMismatch, e, i == 0 ? "The error number is a number (CharacterScript.md §12.2)." : "The source and description are Strings (CharacterScript.md §12.2).");
                    valid = false; continue;
                }
                values.Add(i == 0 ? Convert(v, ScalarType.Long, e) : v);
            }
            return valid ? new BoundIntrinsicCall(syntax, Intrinsic.ErrRaise, values, VoidType.Instance) : new BoundError(syntax);
        }
        BindArgumentsForErrors(arguments);
        Report(UnknownMember, m.Member, $"Err has no member '{member}'; it has Number, Description, Source, Raise and Clear (CharacterScript.md §12.2).");
        return new BoundError(syntax);
    }
}
