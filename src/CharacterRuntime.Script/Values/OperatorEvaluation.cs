namespace CharacterRuntime.Script.Values;

/// <summary>The evaluation of <see cref="ScriptOperators"/> (CharacterScript.md §6.3–§6.6). Operands arrive with the operation type
/// the binder chose; a violation of that contract is an internal error (<see cref="ArgumentException"/>), never a script error.</summary>
internal static class OperatorEvaluation
{
    const string ContractViolation = "The operands do not have the operation type the binder guarantees.";

    static ScriptErrorException Error(int number) => new(number);

    /// <summary>§6.3: <c>+ - * / \ Mod</c> on two operands of the operation type.</summary>
    public static ScriptValue Arithmetic(ScriptBinaryOperator op, ScriptValue left, ScriptValue right)
    {
        if (left.Type != right.Type || !left.IsNumeric) throw new ArgumentException(ContractViolation);
        switch (left.Type)
        {
            case ScriptScalarType.Byte or ScriptScalarType.Integer or ScriptScalarType.Long:
                return IntegerArithmetic(op, left.Type, left.IntegerValue, right.IntegerValue);
            case ScriptScalarType.Single:
            {
                // §6.3: the correctly rounded binary32 value of the exact result. A binary64 operation rounded once to binary32 is
                // exactly that for + - * / (53 >= 2 × 24 + 2: the double rounding is innocuous; verified by the tests).
                double a = left.AsSingle, b = right.AsSingle;
                CheckDivision(op, a, b);
                float result = (float)FloatOperation(op, a, b);
                return float.IsFinite(result) ? ScriptValue.FromSingle(result) : throw Error(ScriptErrors.Overflow);
            }
            default:
            {
                double a = left.AsDouble, b = right.AsDouble;
                CheckDivision(op, a, b);
                double result = FloatOperation(op, a, b);
                return double.IsFinite(result) ? ScriptValue.FromDouble(result) : throw Error(ScriptErrors.Overflow);
            }
        }
    }

    static void CheckDivision(ScriptBinaryOperator op, double a, double b)
    {
        // §6.3 "/": a zero divisor is error 11 when the dividend is non-zero, error 6 when it is also zero.
        if (op == ScriptBinaryOperator.Divide && b == 0) throw Error(a == 0 ? ScriptErrors.Overflow : ScriptErrors.DivisionByZero);
    }

    static double FloatOperation(ScriptBinaryOperator op, double a, double b) => op switch
    {
        ScriptBinaryOperator.Add => a + b,
        ScriptBinaryOperator.Subtract => a - b,
        ScriptBinaryOperator.Multiply => a * b,
        ScriptBinaryOperator.Divide => a / b,
        _ => throw new ArgumentException($"{op} is not an arithmetic operator of Single or Double operands.", nameof(op)),
    };

    static ScriptValue IntegerArithmetic(ScriptBinaryOperator op, ScriptScalarType type, long a, long b)
    {
        long result;
        switch (op)
        {
            case ScriptBinaryOperator.Add: result = a + b; break;
            case ScriptBinaryOperator.Subtract: result = a - b; break;
            case ScriptBinaryOperator.Multiply: result = a * b; break;           // |a|, |b| ≤ 2^31: exact in 64 bits
            case ScriptBinaryOperator.IntegerDivide:
                if (b == 0) throw Error(ScriptErrors.DivisionByZero);
                result = a / b; break;                                        // truncates toward zero (−2^31 \ −1 = 2^31: error 6 below)
            case ScriptBinaryOperator.Modulo:
                if (b == 0) throw Error(ScriptErrors.DivisionByZero);
                result = a % b; break;                                        // the sign of the dividend
            default: throw new ArgumentException($"{op} is not an arithmetic operator of integer operands.", nameof(op));
        }
        return IntegerResult(type, result);
    }

    /// <summary>An exact integer as a value of an integer type, error 6 outside its range.</summary>
    public static ScriptValue IntegerResult(ScriptScalarType type, long value) => type switch
    {
        ScriptScalarType.Byte when value is >= 0 and <= byte.MaxValue => ScriptValue.FromByte((byte)value),
        ScriptScalarType.Integer when value is >= short.MinValue and <= short.MaxValue => ScriptValue.FromInteger((short)value),
        ScriptScalarType.Long when value is >= int.MinValue and <= int.MaxValue => ScriptValue.FromLong((int)value),
        ScriptScalarType.Byte or ScriptScalarType.Integer or ScriptScalarType.Long => throw Error(ScriptErrors.Overflow),
        _ => throw new ArgumentException("Not an integer type.", nameof(type)),
    };

    /// <summary>§6.4: <c>a ^ b</c> on two Doubles.</summary>
    public static ScriptValue Power(ScriptValue left, ScriptValue right)
    {
        if (left.Type != ScriptScalarType.Double || right.Type != ScriptScalarType.Double) throw new ArgumentException(ContractViolation);
        double a = left.AsDouble, b = right.AsDouble;
        if (b == 0) return ScriptValue.FromDouble(1.0);                                   // also 0 ^ 0
        if (a == 0 && b < 0) throw Error(ScriptErrors.InvalidProcedureCall);
        if (a < 0 && Math.Truncate(b) != b) throw Error(ScriptErrors.InvalidProcedureCall);
        double result = FdlibmPort.Pow(a, b);                                              // a = 0, b > 0 gives ±0 (−0 ^ odd = −0)
        return double.IsFinite(result) ? ScriptValue.FromDouble(result) : throw Error(ScriptErrors.Overflow);
    }

    /// <summary>Unary minus (§6.3): Integer, Long, Single or Double; error 6 for the minimum Integer and Long.</summary>
    public static ScriptValue Negate(ScriptValue operand) => operand.Type switch
    {
        ScriptScalarType.Integer or ScriptScalarType.Long => IntegerResult(operand.Type, -operand.IntegerValue),
        ScriptScalarType.Single => ScriptValue.FromSingle(-operand.AsSingle),
        ScriptScalarType.Double => ScriptValue.FromDouble(-operand.AsDouble),
        _ => throw new ArgumentException(ContractViolation),
    };

    /// <summary>§6.6: two Strings joined; error 14 above 65,536 scalar values.</summary>
    public static ScriptValue Concatenate(ScriptValue left, ScriptValue right)
    {
        string a = left.AsString, b = right.AsString;
        ScalarText.CheckLength((long)ScalarText.Length(a) + ScalarText.Length(b));
        return ScriptValue.FromString(string.Concat(a, b));
    }

    /// <summary>§6.5: numeric comparison on the exact values (−0 = 0), scalar-value order for Strings, <c>=</c>/<c>&lt;&gt;</c> for
    /// Booleans. Numeric operands of any numeric types are accepted (widening to Double is exact).</summary>
    public static ScriptValue Compare(ScriptBinaryOperator op, ScriptValue left, ScriptValue right)
    {
        int c;
        if (left.IsNumeric && right.IsNumeric)
        {
            double a = left.NumericValue, b = right.NumericValue;
            c = a < b ? -1 : a > b ? 1 : 0;
        }
        else if (left.Type == ScriptScalarType.String && right.Type == ScriptScalarType.String)
        {
            c = ScalarText.Compare(left.AsString, right.AsString);
        }
        else if (left.Type == ScriptScalarType.Boolean && right.Type == ScriptScalarType.Boolean && op is ScriptBinaryOperator.Equal or ScriptBinaryOperator.NotEqual)
        {
            c = left.AsBoolean == right.AsBoolean ? 0 : 1;
        }
        else throw new ArgumentException(ContractViolation);
        return ScriptValue.FromBoolean(op switch
        {
            ScriptBinaryOperator.Equal => c == 0,
            ScriptBinaryOperator.NotEqual => c != 0,
            ScriptBinaryOperator.Less => c < 0,
            ScriptBinaryOperator.Greater => c > 0,
            ScriptBinaryOperator.LessOrEqual => c <= 0,
            ScriptBinaryOperator.GreaterOrEqual => c >= 0,
            _ => throw new ArgumentException($"{op} is not a comparison operator.", nameof(op)),
        });
    }

    /// <summary>§6.5: <c>And Or Xor Eqv Imp</c> on two Booleans (logical) or two values of one integer type (bitwise on the two's
    /// complement representation of that type).</summary>
    public static ScriptValue Logical(ScriptBinaryOperator op, ScriptValue left, ScriptValue right)
    {
        if (left.Type != right.Type) throw new ArgumentException(ContractViolation);
        if (left.Type == ScriptScalarType.Boolean)
        {
            bool a = left.AsBoolean, b = right.AsBoolean;
            return ScriptValue.FromBoolean(op switch
            {
                ScriptBinaryOperator.And => a & b,
                ScriptBinaryOperator.Or => a | b,
                ScriptBinaryOperator.Xor => a ^ b,
                ScriptBinaryOperator.Eqv => a == b,
                ScriptBinaryOperator.Imp => !a | b,
                _ => throw new ArgumentException($"{op} is not a logical operator.", nameof(op)),
            });
        }
        if (!left.IsInteger) throw new ArgumentException(ContractViolation);
        long x = left.IntegerValue, y = right.IntegerValue;
        long bits = op switch
        {
            ScriptBinaryOperator.And => x & y,
            ScriptBinaryOperator.Or => x | y,
            ScriptBinaryOperator.Xor => x ^ y,
            ScriptBinaryOperator.Eqv => ~(x ^ y),
            ScriptBinaryOperator.Imp => ~x | y,
            _ => throw new ArgumentException($"{op} is not a logical operator.", nameof(op)),
        };
        return left.Type switch
        {
            ScriptScalarType.Byte => ScriptValue.FromByte((byte)bits),
            ScriptScalarType.Integer => ScriptValue.FromInteger((short)bits),
            _ => ScriptValue.FromLong((int)bits),
        };
    }

    /// <summary>§6.5 <c>Not</c>: Boolean; Byte 255 − b; Integer and Long −1 − x.</summary>
    public static ScriptValue Not(ScriptValue operand) => operand.Type switch
    {
        ScriptScalarType.Boolean => ScriptValue.FromBoolean(!operand.AsBoolean),
        ScriptScalarType.Byte => ScriptValue.FromByte((byte)(255 - operand.AsByte)),
        ScriptScalarType.Integer => ScriptValue.FromInteger((short)~operand.AsInteger),
        ScriptScalarType.Long => ScriptValue.FromLong(~operand.AsLong),
        _ => throw new ArgumentException(ContractViolation),
    };
}
