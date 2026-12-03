using System.Numerics;

namespace CharacterRuntime.Script.Values;

// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
// Shared contract between the binder (static typing) and the value system (evaluation). The binder decides every static type
// (CharacterScript.md §6.3 result-type tables, §6.5, §6.6, §11) and inserts explicit conversion nodes, so every operation below
// receives operands that ALREADY have the operation type stated in its comment. The value system evaluates exactly, with the
// run-time errors of §12.3, raised as ScriptErrorException. Signatures in this file are fixed for the parallel implementation;
// bodies belong to the value system. Constant folding in the binder calls the same functions (§5.1 Const: "evaluated by the binder
// with the run-time rules").
// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>A catchable CharacterScript run-time error (CharacterScript.md §12.3): the VB6-style number and the non-normative
/// description. Raised by value operations and built-ins; the interpreter turns it into <c>Err</c>. Never used for cancellation.</summary>
internal sealed class ScriptErrorException(int number, string? description = null, string? source = null) : Exception(description ?? ScriptErrors.Describe(number))
{
    public int Number { get; } = number;
    public string Description => Message;
    public string? ErrorSource { get; } = source;
}

/// <summary>Error numbers and their non-normative descriptions (§12.3).</summary>
internal static class ScriptErrors
{
    public const int InvalidProcedureCall = 5, Overflow = 6, OutOfMemory = 7, SubscriptOutOfRange = 9, ArrayLocked = 10, DivisionByZero = 11,
        TypeMismatch = 13, OutOfStringSpace = 14, ResumeWithoutError = 20, OutOfStackSpace = 28, ObjectNotSet = 91, NotSupportedMember = 438,
        RequestCancelled = 1020, ObjectBusy = 1030, CharacterUnavailable = 1031, StorageInUse = 1032, ResourceNotFound = 1040,
        ResourceTypeMismatch = 1041, ResourceInvalid = 1042, LimitExceeded = 1050, HostCallFailed = 1060;

    public static string Describe(int number) => number switch
    {
        5 => "Invalid procedure call or argument", 6 => "Overflow", 7 => "Out of memory", 9 => "Subscript out of range",
        10 => "This array is fixed or temporarily locked", 11 => "Division by zero", 13 => "Type mismatch", 14 => "Out of string space",
        20 => "Resume without error", 28 => "Out of stack space", 91 => "Object variable not set", 438 => "Object doesn't support this property or method",
        1001 => "Animation not found", 1002 => "Animation unavailable", 1003 => "Animation invalid", 1004 => "State not found", 1005 => "State unusable",
        1006 => "Resource failure", 1007 => "Queue full", 1008 => "Update limit", 1009 => "Transition limit", 1010 => "Effect duration",
        1011 => "Random sample", 1012 => "Request refused", 1020 => "Request cancelled", 1030 => "Object busy", 1031 => "Character unavailable",
        1032 => "Storage in use by another branch", 1040 => "Resource not found", 1041 => "Resource type mismatch", 1042 => "Resource invalid",
        1050 => "Limit exceeded", 1060 => "Host call failed",
        _ => "Application-defined or object-defined error",
    };
}

/// <summary>Binary operators of §6.3–§6.6 (the binder maps the syntax to these after typing).</summary>
internal enum ScriptBinaryOperator { Add, Subtract, Multiply, Divide, IntegerDivide, Modulo, Power, Concatenate, Equal, NotEqual, Less, Greater, LessOrEqual, GreaterOrEqual, And, Or, Xor, Eqv, Imp }

/// <summary>Evaluation of operators. Every method documents the operand types the binder guarantees.</summary>
internal static class ScriptOperators
{
    /// <summary><c>+ - * /</c>, <c>\</c>, <c>Mod</c>: both operands have the operation type T chosen by the binder (§6.3): for
    /// <c>+ - *</c> T = R (Single with Long → Double); for <c>/</c> T = Single or Double; for <c>\</c> and <c>Mod</c> T = Byte, Integer or
    /// Long (operands already converted with Banker's rounding by an inserted conversion). The result has type T. Errors 6, 11.</summary>
    public static ScriptValue Arithmetic(ScriptBinaryOperator op, ScriptValue left, ScriptValue right) => OperatorEvaluation.Arithmetic(op, left, right);

    /// <summary><c>^</c> (§6.4): both operands Double; result Double, with the special cases and errors 5 and 6 of §6.4, using
    /// <see cref="Fdlibm.Pow"/> for the general case.</summary>
    public static ScriptValue Power(ScriptValue left, ScriptValue right) => OperatorEvaluation.Power(left, right);

    /// <summary>Unary minus: the operand has the result type (Byte was widened to Integer by the binder). Error 6 for the minimum
    /// Integer/Long.</summary>
    public static ScriptValue Negate(ScriptValue operand) => OperatorEvaluation.Negate(operand);

    /// <summary><c>&amp;</c> and String <c>+</c>: two Strings (the binder inserted <c>CStr</c> conversions for <c>&amp;</c>). Error 14 above 65,536 scalars.</summary>
    public static ScriptValue Concatenate(ScriptValue left, ScriptValue right) => OperatorEvaluation.Concatenate(left, right);

    /// <summary><c>= &lt;&gt; &lt; &gt; &lt;= &gt;=</c> (§6.5): both operands Double (numbers widened exactly), both String (scalar-value order) or
    /// both Boolean (<c>=</c>, <c>&lt;&gt;</c> only). Result Boolean.</summary>
    public static ScriptValue Compare(ScriptBinaryOperator op, ScriptValue left, ScriptValue right) => OperatorEvaluation.Compare(op, left, right);

    /// <summary><c>And Or Xor Eqv Imp</c>: both Boolean (logical), or both of one integer type Byte, Integer or Long (bitwise on two's
    /// complement; Single/Double operands were converted to Long by the binder). Result in the operand type.</summary>
    public static ScriptValue Logical(ScriptBinaryOperator op, ScriptValue left, ScriptValue right) => OperatorEvaluation.Logical(op, left, right);

    /// <summary><c>Not</c>: Boolean, or Byte (255 − b), Integer, Long (−1 − x).</summary>
    public static ScriptValue Not(ScriptValue operand) => OperatorEvaluation.Not(operand);
}

/// <summary>Conversions (§6.2, §11.2).</summary>
internal static class ScriptConversions
{
    /// <summary>Numeric conversion of a numeric value to a numeric type (assignment, ByVal arguments, indexes, CByte…CDbl of numbers):
    /// exact or Banker's rounding then range check (error 6); Single rounding with overflow error 6 and silent underflow.</summary>
    public static ScriptValue ToNumeric(ScriptValue value, ScriptScalarType target) => ConversionEvaluation.ToNumeric(value, target);

    /// <summary>The explicit conversion functions <c>CByte CInt CLng CSng CDbl CBool CStr</c> from any scalar (§11.2): numbers, Booleans
    /// (True → −1) and number strings (error 13 otherwise). <paramref name="target"/> selects the function.</summary>
    public static ScriptValue Explicit(ScriptValue value, ScriptScalarType target) => ConversionEvaluation.Explicit(value, target);

    /// <summary>Parses a number string (§11.2) to the nearest Double, or returns false. Hex and octal forms are 32-bit two's complement.
    /// A number string whose value rounds beyond the Double range (or an octal value above 32 bits) gives ±∞: callers raise error 6.</summary>
    public static bool TryParseNumberString(string text, out double value) => NumberText.TryParseNumberString(text, out value);

    /// <summary><c>Val(s)</c> (§11.2): Double.</summary>
    public static ScriptValue Val(string text) => ConversionEvaluation.Val(text);
}

/// <summary>Culture-invariant formatting (§11.3) and parsing of literals (§4.2).</summary>
internal static class ScriptFormatting
{
    /// <summary><c>CStr</c> of any scalar: integers in decimal, Single with 7 and Double with 15 significant digits by the exact rules of
    /// §11.3, Booleans "True"/"False", Strings unchanged.</summary>
    public static string ToText(ScriptValue value) => ConversionEvaluation.ToText(value);

    /// <summary>A decimal floating literal's text (§4.2, e.g. "1.5E-3", ".5", "2.") to the correctly rounded Double; false when it
    /// rounds to infinity (<c>invalid-number</c>).</summary>
    public static bool TryParseFloatLiteral(string text, out double value) => NumberText.TryParseFloatLiteral(text, out value);
}

/// <summary>Pure built-in functions (§11.1–§11.4). The binder resolves names, `$` forms and argument counts, checks argument types
/// statically, converts numeric arguments to the parameter types listed below (§6.2 assignment rules) and fills documented defaults,
/// so <see cref="Builtins.Evaluate"/> receives exactly the listed arguments. Optional trailing arguments without a default are passed
/// only when written.</summary>
internal enum BuiltinFunction
{
    // §11.1 Strings
    Len,        // (String) → Long
    Left,       // (String, Long n) → String
    Right,      // (String, Long n) → String
    Mid,        // (String, Long start[, Long length]) → String
    InStr,      // (Long start, String s, String find) → Long   (binder fills start = 1 when omitted)
    InStrRev,   // (String s, String find, Long start) → Long   (binder fills start = -1 when omitted)
    UCase,      // (String) → String
    LCase,      // (String) → String
    Trim, LTrim, RTrim, // (String) → String
    Space,      // (Long n) → String
    StringOfString,     // String$(Long n, String c) → String
    StringOfCode,       // String$(Long n, Long code) → String
    Replace,    // (String s, String find, String repl, Long start, Long count) → String (binder fills start = 1, count = -1)
    Asc,        // (String) → Long
    Chr,        // (Long) → String
    // §11.2 Conversion and parsing (CByte…CStr are ScriptConversions.Explicit)
    Str,        // (numeric, any numeric type) → String
    Val,        // (String) → Double
    Hex, Oct,   // (Long) → String
    // §11.4 Mathematics
    Abs,        // (numeric T) → T
    Sgn,        // (numeric) → Integer
    Int, Fix,   // (numeric T) → T
    Round,      // (numeric T, Long digits) → T   (binder fills digits = 0)
    Sqr, Sin, Cos, Tan, Atn, Log, Exp, // (Double) → Double
}

internal static class Builtins
{
    /// <summary>Evaluates a pure built-in (errors 5, 6, 13, 14 as §11 states).</summary>
    public static ScriptValue Evaluate(BuiltinFunction function, ReadOnlySpan<ScriptValue> arguments) => BuiltinEvaluation.Evaluate(function, arguments);
}

/// <summary>The instance's random generator (§11.5): xoshiro128** seeded through SplitMix64 exactly as Runtime.md §3.</summary>
internal sealed class ScriptRandom
{
    uint s0, s1, s2, s3;

    public ScriptRandom(long seed) => Reseed(seed);
    /// <summary><c>Rnd</c>: (u >> 8) ÷ 2^24 as a Single.</summary>
    public ScriptValue NextSingle() => ScriptValue.FromSingle((NextUInt32() >> 8) / 16777216f);   // exact: 24 bits times 2^-24
    /// <summary><c>Randomize seed</c> / <c>Randomize</c> (with the instance seed): reseed.</summary>
    public void Reseed(long seed)
    {
        // Runtime.md §3: the seed's 64-bit two's complement is the SplitMix64 state; two outputs give s0, s1 (low, high) and s2, s3.
        ulong state = unchecked((ulong)seed);
        ulong a = SplitMix64(ref state), b = SplitMix64(ref state);
        s0 = (uint)a; s1 = (uint)(a >> 32); s2 = (uint)b; s3 = (uint)(b >> 32);
        if ((s0 | s1 | s2 | s3) == 0) s0 = 1;
    }

    /// <summary>The generator state (s0, s1, s2, s3), for tests against vectors/RandomVectors.json.</summary>
    internal (uint, uint, uint, uint) State => (s0, s1, s2, s3);

    /// <summary>Runtime.md §3 xoshiro128** step.</summary>
    internal uint NextUInt32()
    {
        uint result = BitOperations.RotateLeft(s1 * 5, 7) * 9;
        uint t = s1 << 9;
        s2 ^= s0; s3 ^= s1; s1 ^= s2; s0 ^= s3; s2 ^= t;
        s3 = BitOperations.RotateLeft(s3, 11);
        return result;
    }

    internal static ulong SplitMix64(ref ulong state)
    {
        state += 0x9E3779B97F4A7C15UL;
        ulong z = state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}

/// <summary>The fdlibm 5.3 port (§11.4, D-14): binary64, no fused multiply-add, no extended precision, never platform Math functions
/// (except the correctly rounded square root). Domain errors are decided by the callers (§6.4, §11.4), not here.</summary>
internal static class Fdlibm
{
    public static double Sin(double x) => FdlibmPort.Sin(x);
    public static double Cos(double x) => FdlibmPort.Cos(x);
    public static double Tan(double x) => FdlibmPort.Tan(x);
    public static double Atan(double x) => FdlibmPort.Atan(x);
    public static double Log(double x) => FdlibmPort.Log(x);
    public static double Exp(double x) => FdlibmPort.Exp(x);
    public static double Pow(double x, double y) => FdlibmPort.Pow(x, y);
}
