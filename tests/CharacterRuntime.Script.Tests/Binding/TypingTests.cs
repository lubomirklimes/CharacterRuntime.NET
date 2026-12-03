using CharacterRuntime.Script.Binding;
using CharacterRuntime.Script.Values;
using Xunit;
using static CharacterRuntime.Script.Tests.Binding.BindingTestSupport;

namespace CharacterRuntime.Script.Tests.Binding;

/// <summary>The typing tables of CharacterScript.md §6.2–§6.6 and constant evaluation (§5.1).</summary>
public sealed class TypingTests
{
    const string Vars = "Dim Y As Byte, I As Integer, L As Long, S As Single, D As Double, T As String, F As Boolean\n";
    static readonly string[] Names = ["Y", "I", "L", "S", "D"];
    static readonly ScriptScalarType[] Types = [ScriptScalarType.Byte, ScriptScalarType.Integer, ScriptScalarType.Long, ScriptScalarType.Single, ScriptScalarType.Double];

    /// <summary>Binds <c>expression</c> in Main with the variables above and returns it without the conversion of the assignment.</summary>
    static BoundExpression Bind(string expression, string target = "Double")
    {
        var statements = MainStatements($"Dim R As {target}\nY = 1: I = 1: L = 1: S = 1: D = 1: T = \"\": F = False\nR = {expression}", Vars);
        var value = ((BoundAssignment)statements[^1]).Value;
        return value is BoundConversion { Kind: ConversionKind.Numeric } c && c.Syntax.Parent is CharacterRuntime.Script.Syntax.AssignmentStatement ? c.Operand : value;
    }

    static ScriptScalarType TypeOf(string expression, string target = "Double") => ((ScalarType)Bind(expression, target).Type).Scalar;

    static ScriptScalarType Rank(int a, int b) => (ScriptScalarType)Math.Max(a, b);

    [Fact]
    public void AddSubtractMultiply()
    {
        for (int a = 0; a < 5; a++)
            for (int b = 0; b < 5; b++)
            {
                var expected = (Types[a], Types[b]) is (ScriptScalarType.Single, ScriptScalarType.Long) or (ScriptScalarType.Long, ScriptScalarType.Single) ? ScriptScalarType.Double : Rank(a, b);
                foreach (var op in new[] { "+", "-", "*" })
                {
                    var e = (BoundBinary)Bind($"{Names[a]} {op} {Names[b]}");
                    Assert.Equal(expected, ((ScalarType)e.Type).Scalar);
                    Assert.Equal(expected, ((ScalarType)e.Left.Type).Scalar);
                    Assert.Equal(expected, ((ScalarType)e.Right.Type).Scalar);
                }
            }
    }

    [Fact]
    public void Division()
    {
        for (int a = 0; a < 5; a++)
            for (int b = 0; b < 5; b++)
            {
                bool single = Types[a] == ScriptScalarType.Single && b is 0 or 1 or 3 || Types[b] == ScriptScalarType.Single && a is 0 or 1 or 3;
                Assert.Equal(single ? ScriptScalarType.Single : ScriptScalarType.Double, TypeOf($"{Names[a]} / {Names[b]}"));
            }
    }

    [Fact]
    public void IntegerDivisionModuloAndBitwise()
    {
        for (int a = 0; a < 5; a++)
            for (int b = 0; b < 5; b++)
            {
                var expected = a == 0 && b == 0 ? ScriptScalarType.Byte : a <= 1 && b <= 1 ? ScriptScalarType.Integer : ScriptScalarType.Long;
                Assert.Equal(expected, TypeOf($"{Names[a]} \\ {Names[b]}"));
                Assert.Equal(expected, TypeOf($"{Names[a]} Mod {Names[b]}"));
                Assert.Equal(expected, TypeOf($"{Names[a]} And {Names[b]}"));
                Assert.Equal(expected, TypeOf($"{Names[a]} Xor {Names[b]}"));
            }
        Assert.Equal(ScriptScalarType.Boolean, TypeOf("F Or F", "Boolean"));
        Assert.Equal(ScriptScalarType.Boolean, TypeOf("F Imp F Eqv F", "Boolean"));
    }

    [Fact]
    public void UnaryOperators()
    {
        Assert.Equal(ScriptScalarType.Integer, TypeOf("-Y"));
        Assert.Equal(ScriptScalarType.Single, TypeOf("-S"));
        Assert.Equal(ScriptScalarType.Byte, TypeOf("Not Y"));
        Assert.Equal(ScriptScalarType.Long, TypeOf("Not D"));
        Assert.Equal(ScriptScalarType.Boolean, TypeOf("Not F", "Boolean"));
        var negate = (BoundUnary)Bind("-Y");
        Assert.Equal(UnaryOperator.Negate, negate.Operator);
        Assert.IsType<BoundConversion>(negate.Operand);
    }

    [Fact]
    public void PowerComparisonConcatenation()
    {
        var power = (BoundBinary)Bind("I ^ Y");
        Assert.Equal((ScriptBinaryOperator.Power, ScriptScalarType.Double, ScriptScalarType.Double), (power.Operator, ((ScalarType)power.Left.Type).Scalar, ((ScalarType)power.Right.Type).Scalar));
        var compare = (BoundBinary)Bind("S = D", "Boolean");
        Assert.Equal(ScriptBinaryOperator.Equal, compare.Operator);
        Assert.Equal(ScriptScalarType.Double, ((ScalarType)compare.Left.Type).Scalar);
        Assert.Equal(ScriptScalarType.Boolean, ((ScalarType)compare.Type).Scalar);
        var strings = (BoundBinary)Bind("T < T", "Boolean");
        Assert.Equal(ScriptScalarType.String, ((ScalarType)strings.Left.Type).Scalar);
        var join = (BoundBinary)Bind("T & L & F", "String");
        Assert.Equal(ScriptBinaryOperator.Concatenate, join.Operator);
        Assert.Equal(ConversionKind.Explicit, Assert.IsType<BoundConversion>(join.Right).Kind);
        Assert.Equal(ScriptBinaryOperator.Concatenate, ((BoundBinary)Bind("T + T", "String")).Operator);
        Assert.IsType<BoundIs>(Bind("Nothing Is Nothing", "Boolean"));
    }

    [Fact]
    public void AssignmentConvertsNumbersImplicitly()
    {
        var statements = MainStatements("Dim N As Integer, X As Double\nX = 2.5\nN = X", "");
        var value = Assert.IsType<BoundConversion>(((BoundAssignment)statements[1]).Value);
        Assert.Equal((ConversionKind.Numeric, ScriptScalarType.Integer), (value.Kind, value.Target.Scalar));
    }

    public static TheoryData<string, string, object> Constants => new()
    {
        { "Long", "7 \\ 2", 3L },
        { "Long", "-7 Mod 3", -1L },
        { "Double", "2 ^ 10", 1024.0 },
        { "Double", "7 / 2", 3.5 },
        { "Integer", "CInt(2.5)", 2L },
        { "Integer", "CInt(3.5)", 4L },
        { "Long", "&HFFFF", 65535L },
        { "Long", "&HFFFFFFFF", -1L },
        { "Long", "Not 10", -11L },
        { "Long", "Len(\"abc\") + Abs(-2)", 5L },
        { "String", "\"a\" & 1 & True", "a1True" },
        { "String", "Chr$(65) & vbTab", "A\t" },
        { "Boolean", "1 < 2 And Not False", true },
        { "Double", "Pi", Math.PI },
        { "Single", "CSng(0.1)", (double)0.1f },
        { "Byte", "CByte(255)", 255L },
    };

    [Theory, MemberData(nameof(Constants))]
    public void ConstantExpressionsAreEvaluated(string type, string expression, object expected)
    {
        var program = Program($"Const C As {type} = {expression}\nPublic Sub Main()\nDim X As {type}\nX = C\nEnd Sub\n");
        var value = ((BoundAssignment)program.Entry("Main")!.Body!.Statements[0]).Value;
        var constant = Assert.IsType<BoundLiteral>(value).Value;
        Assert.Equal(type, constant.Type.ToString());
        object actual = constant.Type switch
        {
            ScriptScalarType.String => constant.AsString,
            ScriptScalarType.Boolean => constant.AsBoolean,
            ScriptScalarType.Single or ScriptScalarType.Double => constant.NumericValue,
            _ => constant.IntegerValue,
        };
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void LiteralTypes()
    {
        Assert.Equal(ScriptScalarType.Integer, TypeOf("32767 + Y"));
        Assert.Equal(ScriptScalarType.Long, TypeOf("32768 + Y"));
        Assert.Equal(ScriptScalarType.Double, TypeOf("2147483648 + Y"));
        Assert.Equal(ScriptScalarType.Double, TypeOf("1.5 + Y"));
        Assert.Equal(ScriptScalarType.Long, TypeOf("&H1 + Y"));
    }

    [Fact]
    public void NonConstantBuiltinsAreBoundWithFilledDefaults()
    {
        var instr = Assert.IsType<BoundBuiltinCall>(Bind("InStr(T, \"a\")", "Long"));
        Assert.Equal(BuiltinFunction.InStr, instr.Function);
        Assert.Equal(3, instr.Arguments.Count);
        Assert.Equal(1, Assert.IsType<BoundLiteral>(instr.Arguments[0]).Value.AsLong);
        var rev = Assert.IsType<BoundBuiltinCall>(Bind("InStrRev(T, \"a\")", "Long"));
        Assert.Equal(-1, rev.Arguments[2].Constant!.Value.AsLong);
        var replace = Assert.IsType<BoundBuiltinCall>(Bind("Replace(T, \"a\", \"b\")", "String"));
        Assert.Equal(5, replace.Arguments.Count);
        var round = Assert.IsType<BoundBuiltinCall>(Bind("Round(S)", "Single"));
        Assert.Equal((ScriptScalarType.Single, 2), (((ScalarType)round.Type).Scalar, round.Arguments.Count));
        var mid = Assert.IsType<BoundBuiltinCall>(Bind("Mid$(T, 2)", "String"));
        Assert.Equal(2, mid.Arguments.Count);
        Assert.Equal(BuiltinFunction.StringOfCode, Assert.IsType<BoundBuiltinCall>(Bind("String$(3, 65)", "String")).Function);
        Assert.Equal(BuiltinFunction.StringOfString, Assert.IsType<BoundBuiltinCall>(Bind("String(3, T)", "String")).Function);
        Assert.Equal(ScriptScalarType.Integer, TypeOf("Sgn(D)", "Integer"));
        Assert.Equal(ScriptScalarType.Single, TypeOf("Int(S)", "Single"));
        Assert.Equal(Intrinsic.Rnd, Assert.IsType<BoundIntrinsicCall>(Bind("Rnd", "Single")).Intrinsic);
        Assert.Equal(ConversionKind.Explicit, Assert.IsType<BoundConversion>(Bind("CLng(T)", "Long")).Kind);
        Assert.Equal(ConversionKind.Explicit, Assert.IsType<BoundConversion>(Bind("CStr(D)", "String")).Kind);
    }
}
