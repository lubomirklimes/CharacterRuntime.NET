using System.Text;
using Xunit;

namespace CharacterRuntime.Pack.Tests;

/// <summary>The strict manifest JSON reader, the RFC 8259 content check and the canonical serialization of Conformance.md §3.2.</summary>
public sealed class JsonTests
{
    static JValue Parse(string json) => StrictJson.Parse(Encoding.UTF8.GetBytes(json), 16);
    static string Canonical(string json) => Encoding.UTF8.GetString(CanonicalJson.Serialize(Parse(json)));

    [Theory]
    [InlineData("{}", "44136fa355b3678a1146ad16f7e8649e94fb4fc21fe77e8310c060f61caaff8a")]
    [InlineData("null", "74234e98afe7498fb5daf1f36ac2d78acc339464f950703b8c019892f982b90b")]
    [InlineData("[]", "4f53cda18c2baa0c0354bb5f9a3ecbe5ed12ab4d8e11ba873c2f11161202b945")]
    [InlineData(" { } ", "44136fa355b3678a1146ad16f7e8649e94fb4fc21fe77e8310c060f61caaff8a")]
    public void ConformanceCheckVectors(string json, string hash) => Assert.Equal(hash, CanonicalJson.Digest(Parse(json)));

    [Fact]
    public void TheConformanceObjectVector()
    {
        string json = "{\"b\": [1, -2, null, true, false], \"a\": \"x\\\"y\\\\z\\n\\u0001\u00e9\u2212\\ud83d\\ude00\", \"A\": {}, \"aa\": 0}";
        string expected = "{\"A\":{},\"a\":\"x\\\"y\\\\z\\u000a\\u0001é−😀\",\"aa\":0,\"b\":[1,-2,null,true,false]}";
        Assert.Equal(expected, Canonical(json));
        Assert.True(CanonicalJson.Serialize(Parse(json)).AsSpan().IndexOf((ReadOnlySpan<byte>)[0xC3, 0xA9, 0xE2, 0x88, 0x92, 0xF0, 0x9F, 0x98, 0x80]) > 0);
        Assert.Equal("50a61e5aa2cb3571489c8cd8cb0423626044929fe4925d001c5e708569ab0679", CanonicalJson.Digest(Parse(json)));
    }

    [Theory]
    [InlineData("\"\\/\"", "\"/\"")]
    [InlineData("\"\\u007f\"", "\"\u007f\"")]
    [InlineData("\"\\u001F\\b\\f\\r\\t\"", "\"\\u001f\\u0008\\u000c\\u000d\\u0009\"")]
    [InlineData("-0", "0")]
    [InlineData("[-9223372036854775808,9223372036854775807]", "[-9223372036854775808,9223372036854775807]")]
    [InlineData("{\"b\":1,\"B\":2,\"a\":{\"z\":[],\"y\":{}}}", "{\"B\":2,\"a\":{\"y\":{},\"z\":[]},\"b\":1}")]
    [InlineData("\"\\uFFFF\"", "\"\uffff\"")]
    public void CanonicalForms(string json, string canonical) => Assert.Equal(canonical, Canonical(json));

    [Fact]
    public void MembersSortByUtf16CodeUnits()
    {
        // U+FF5E (one unit, 0xFF5E) sorts after U+1F600 (units D83D DE00) in UTF-16 order, the opposite of code point order.
        Assert.Equal("{\"😀\":1,\"～\":2}", Canonical("{\"～\":2,\"😀\":1}"));
    }

    [Fact]
    public void TheStrictReaderKeepsDocumentOrderAndValues()
    {
        var o = Assert.IsType<JObject>(Parse("{\"z\":1,\"a\":[true,null,\"s\"]}"));
        Assert.Equal(["z", "a"], o.Members.Select(m => m.Key));
        Assert.Equal(1, Assert.IsType<JInteger>(o["z"]).Value);
        var a = Assert.IsType<JArray>(o["a"]);
        Assert.True(Assert.IsType<JBoolean>(a.Items[0]).Value);
        Assert.IsType<JNull>(a.Items[1]);
        Assert.Equal("s", Assert.IsType<JString>(a.Items[2]).Value);
        Assert.Null(o["missing"]);
    }

    [Fact]
    public void SyntaxErrorsNameTheirByte()
    {
        var ex = Assert.Throws<JsonSyntaxException>(() => Parse("{\"a\":1,\"a\":2}"));
        Assert.Contains("Duplicate key \"a\"", ex.Message);
        Assert.Contains("at byte 7", ex.Message);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("0")]
    [InlineData("-0.5e-3")]
    [InlineData("1E+400")]
    [InlineData("123456789012345678901234567890")]
    [InlineData("\"\\ud800\"")]
    [InlineData("{\"a\":1,\"a\":2}")]
    [InlineData(" \t\r\n[ 1 , {\"x\" : null} ] ")]
    [InlineData("\"é\"")]
    [InlineData("true")]
    public void Rfc8259AcceptsTheGrammar(string json) => Assert.True(Rfc8259.IsValid(Encoding.UTF8.GetBytes(json)));

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("{")]
    [InlineData("[1,]")]
    [InlineData("01")]
    [InlineData("1.")]
    [InlineData(".5")]
    [InlineData("1e")]
    [InlineData("+1")]
    [InlineData("\"\t\"")]
    [InlineData("\"\\x\"")]
    [InlineData("\"\\u12\"")]
    [InlineData("{a:1}")]
    [InlineData("[1] [2]")]
    [InlineData("NaN")]
    [InlineData("\u00a0{}")]
    public void Rfc8259RefusesEverythingElse(string json) => Assert.False(Rfc8259.IsValid(Encoding.UTF8.GetBytes(json)));

    [Fact]
    public void Rfc8259RefusesInvalidUtf8AndAByteOrderMark()
    {
        Assert.False(Rfc8259.IsValid([0xEF, 0xBB, 0xBF, (byte)'{', (byte)'}']));
        Assert.False(Rfc8259.IsValid([(byte)'"', 0xFF, (byte)'"']));
        Assert.False(Rfc8259.IsValid([(byte)'"', 0xED, 0xA0, 0x80, (byte)'"']));
    }

    [Fact]
    public void Rfc8259HandlesAnyDepthIteratively()
    {
        byte[] deep = Encoding.ASCII.GetBytes(new string('[', 1_000_000) + new string(']', 1_000_000));
        Assert.True(Rfc8259.IsValid(deep));
        Assert.False(Rfc8259.IsValid(deep[..^1]));
        byte[] objects = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("{\"a\":", 200_000)) + "1" + new string('}', 200_000));
        Assert.True(Rfc8259.IsValid(objects));
    }
}
