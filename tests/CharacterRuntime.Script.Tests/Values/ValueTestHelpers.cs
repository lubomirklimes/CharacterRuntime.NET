using CharacterRuntime.Script.Values;
using Xunit;

namespace CharacterRuntime.Script.Tests.Values;

/// <summary>Short constructors and assertions for value-system tests.</summary>
internal static class V
{
    public static ScriptValue B(byte v) => ScriptValue.FromByte(v);
    public static ScriptValue I(short v) => ScriptValue.FromInteger(v);
    public static ScriptValue L(int v) => ScriptValue.FromLong(v);
    public static ScriptValue S(float v) => ScriptValue.FromSingle(v);
    public static ScriptValue D(double v) => ScriptValue.FromDouble(v);
    public static ScriptValue T(string v) => ScriptValue.FromString(v);
    public static ScriptValue Bool(bool v) => ScriptValue.FromBoolean(v);

    /// <summary>Asserts that the action raises the script error <paramref name="number"/>.</summary>
    public static void Error(int number, Func<object?> action)
    {
        var e = Assert.Throws<ScriptErrorException>(() => action());
        Assert.Equal(number, e.Number);
    }

    /// <summary>Asserts type and bits (Single/Double bit patterns, so −0 differs from 0).</summary>
    public static void Same(ScriptValue expected, ScriptValue actual) => Assert.True(expected.Equals(actual), $"expected {expected}, got {actual}");

    public static ulong Bits(double d) => (ulong)BitConverter.DoubleToInt64Bits(d);
    public static double FromBits(ulong b) => BitConverter.Int64BitsToDouble((long)b);
    public static uint Bits(float f) => (uint)BitConverter.SingleToInt32Bits(f);

    public static ScriptValue Call(BuiltinFunction f, params ScriptValue[] args) => Builtins.Evaluate(f, args);
}
