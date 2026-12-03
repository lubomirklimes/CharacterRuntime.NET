using System.Text.Json.Nodes;
using CharacterRuntime.Pack.Tests.Kit;
using Xunit;

namespace CharacterRuntime.Pack.Tests;

/// <summary>Language tags (RFC 5646 well-formedness, CharacterPack.md §5.1) and language selection (§9, RFC 4647 lookup).</summary>
public sealed class LanguageTests
{
    [Theory]
    [InlineData("en")]
    [InlineData("EN")]
    [InlineData("cs-CZ")]
    [InlineData("zh-Hant-TW")]
    [InlineData("sr-Latn-RS")]
    [InlineData("es-419")]
    [InlineData("de-CH-1996")]
    [InlineData("sl-rozaj-biske")]
    [InlineData("zh-yue-HK")]
    [InlineData("ar-aao-bbb-ccc")]
    [InlineData("en-a-bbb-x-a-ccc")]
    [InlineData("en-x-private")]
    [InlineData("und")]
    [InlineData("qaa")]
    [InlineData("abcd")]
    [InlineData("abcdefgh")]
    [InlineData("en-US-u-ca-gregory")]
    [InlineData("hy-Latn-IT-arevela")]
    public void WellFormedTags(string tag) => Assert.True(LanguageTags.IsWellFormed(tag));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("e")]
    [InlineData("en-")]
    [InlineData("-en")]
    [InlineData("en--US")]
    [InlineData("en_US")]
    [InlineData("en US")]
    [InlineData("123")]
    [InlineData("e1")]
    [InlineData("abcdefghi")]
    [InlineData("en-US-US")]
    [InlineData("de-1996-1996")]
    [InlineData("de-CH-1996-1996")]
    [InlineData("en-a-bbb-a-ccc")]
    [InlineData("en-a")]
    [InlineData("en-a-x-y")]
    [InlineData("x-private")]
    [InlineData("i-klingon")]
    // RFC 5646 regular grandfathered tags match the langtag syntax but are not langtags: they are refused too.
    [InlineData("art-lojban")]
    [InlineData("cel-gaulish")]
    [InlineData("no-bok")]
    [InlineData("no-nyn")]
    [InlineData("zh-guoyu")]
    [InlineData("zh-hakka")]
    [InlineData("zh-min")]
    [InlineData("zh-min-nan")]
    [InlineData("zh-xiang")]
    [InlineData("ZH-Min-Nan")]
    [InlineData("en-x")]
    [InlineData("ar-aao-bbb-ccc-ddd")]
    [InlineData("en-ü")]
    [InlineData("en-Latn-Latn")]
    [InlineData("en-123456789")]
    public void MalformedTags(string? tag) => Assert.False(LanguageTags.IsWellFormed(tag));

    [Fact]
    public void TagsAreAtMost35Characters()
    {
        string tag = "en-x-" + string.Join('-', Enumerable.Repeat("abcdefg", 4)) + "-a";
        Assert.Equal(38, tag.Length);
        Assert.False(LanguageTags.IsWellFormed(tag));
        Assert.True(LanguageTags.IsWellFormed(tag[..35].TrimEnd('-')));
    }

    [Fact]
    public void ComparisonIgnoresCase()
    {
        Assert.True(LanguageTags.AreEqual("zh-hant-tw", "ZH-Hant-TW"));
        Assert.False(LanguageTags.AreEqual("en", "en-US"));
        Assert.True(LanguageTags.IsUndetermined("UND"));
        Assert.False(LanguageTags.IsUndetermined("und-x-a"));
        // Only ASCII letters fold (§6.2): no Unicode case mapping.
        Assert.False(LanguageTags.AreEqual("én", "ÉN"));
        Assert.True(LanguageTags.AreEqual("én", "éN"));
        Assert.False(LanguageTags.AreEqual("σ", "Σ"));
        Assert.True(LanguageTags.AreEqual(null, null));
        Assert.False(LanguageTags.AreEqual("en", null));
    }

    [Theory]
    [InlineData("de-CH-1996", "fr|de", 1)]
    [InlineData("de-CH", "de-CH|de", 0)]
    [InlineData("DE-ch", "de-CH|de", 0)]
    [InlineData("zh-Hant-CN-x-private1-private2", "zh-Hant-CN|zh", 0)]
    [InlineData("zh-Hant-CN-x-private1", "zh-Hant|zh-Hant-CN-x-private1", 1)]
    [InlineData("en-a-bbb-x", "en", 0)]
    [InlineData("en", "en-US", -1)]
    [InlineData("fr", "en|de", -1)]
    [InlineData("*", "en|*", -1)]
    [InlineData("sr-Latn-RS", "sr-Cyrl|sr-Latn", 1)]
    // Malformed preferred tags are looked up as given; a range left empty never matches the neutral variant (the "" tag) (§9).
    [InlineData("-", "|cs", -1)]
    [InlineData("-cs", "|cs", -1)]
    [InlineData("--", "|cs", -1)]
    [InlineData("-x-cs", "|cs", -1)]
    [InlineData("-c-s", "|cs", -1)]
    [InlineData("", "|cs", -1)]
    [InlineData("cs_CZ", "|cs", -1)]
    [InlineData("c", "|cs", -1)]
    [InlineData("čs", "|cs", -1)]
    [InlineData("CŠ", "|cs", -1)]
    [InlineData("cs-", "|cs", 1)]
    [InlineData("cs--", "|cs", 1)]
    [InlineData("cs-abcdefghijklmnopqrstuvwxyz", "|cs", 1)]
    public void LookupTruncatesTheRange(string preferred, string available, int expected)
    {
        var tags = available.Split('|');
        int k = LanguageTags.Lookup(preferred, tags);
        Assert.Equal(expected, k);
    }

    static CharacterPack Variants()
    {
        var p = TestPack.Minimal();
        p.Manifest["languages"] = new JsonArray("cs", "en", "de-AT");
        p.Resource("hi", "text/plain", "en"u8.ToArray(), "en");
        p.Resource("hi", "text/plain", "cs"u8.ToArray(), "cs");
        p.Resource("hi", "text/plain", "neutral"u8.ToArray());
        p.Resource("only", "text/plain", "de"u8.ToArray(), "de-AT");
        p.Resource("only", "text/plain", "en"u8.ToArray(), "EN");
        p.Script("s", "Public Sub Main()\nEnd Sub", "en");
        p.Script("s", "Public Sub Main()\nEnd Sub", "cs");
        return p.OpenValid();
    }

    [Fact]
    public void SelectionFollowsThePreferredLanguagesInOrder()
    {
        using var pack = Variants();
        Assert.Equal("en", pack.SelectResource("hi", ["en-GB", "cs"])!.Language);
        Assert.Equal("cs", pack.SelectResource("hi", ["fr", "cs-CZ", "en"])!.Language);
        Assert.Equal("cs", pack.SelectResource("hi", ["CS"])!.Language);
        Assert.Equal("de-AT", pack.SelectResource("only", ["de-AT-1901"])!.Language);
        Assert.Equal("cs", pack.SelectScript("s", ["cs"])!.Language);
    }

    [Fact]
    public void WithoutAMatchTheNeutralVariantThenThePackageLanguagesDecide()
    {
        using var pack = Variants();
        Assert.Null(pack.SelectResource("hi", ["fr"])!.Language);
        Assert.Null(pack.SelectResource("hi", [])!.Language);
        Assert.Null(pack.SelectResource("hi", ["*"])!.Language);
        // No neutral variant: the variant whose language comes first in the package's languages (cs, en, de-AT).
        Assert.Equal("EN", pack.SelectResource("only", ["fr"])!.Language);
        Assert.Equal("cs", pack.SelectScript("s", ["ja"])!.Language);
        // Default preferences: the package's languages.
        Assert.Equal("cs", pack.SelectResource("hi")!.Language);
        Assert.Equal("EN", pack.SelectResource("only")!.Language);
        Assert.Null(pack.SelectResource("missing"));
        Assert.Null(pack.SelectScript("missing"));
    }

    [Fact]
    public void AMalformedPreferredTagNeverSelectsTheNeutralVariant()
    {
        using var pack = Variants();
        Assert.Equal("cs", pack.SelectResource("hi", ["-cs", "cs"])!.Language);
        Assert.Equal("cs", pack.SelectResource("hi", ["-", "cs"])!.Language);
        Assert.Equal("cs", pack.SelectResource("hi", ["--", "-x-cs", "", "cs"])!.Language);
        Assert.Null(pack.SelectResource("hi", ["-cs"])!.Language);
        Assert.Null(pack.SelectResource("hi", ["cs_CZ", "c", "čs"])!.Language);
        Assert.Equal("EN", pack.SelectResource("only", ["-de-AT"])!.Language);
    }

    [Fact]
    public void ReadsUseTheSelectedVariant()
    {
        using var pack = Variants();
        Assert.Equal("cs"u8.ToArray(), pack.ReadResource("hi", ["cs"]).Bytes.ToArray());
        Assert.Equal("neutral"u8.ToArray(), pack.ReadResource("hi", ["ja"]).Bytes.ToArray());
        var script = pack.ReadScript("s", ["en-US"]);
        Assert.Equal("en", script.Language);
        Assert.Equal("scripts/en/s.charscript", script.Entry!.Path);
    }

    [Fact]
    public void LocalizedTextResolves()
    {
        var p = TestPack.Minimal();
        p.Manifest["languages"] = new JsonArray("cs", "en");
        p.Manifest["name"] = new JsonObject { ["en"] = "Robot", ["cs"] = "Robot CZ", ["de-AT"] = "Roboter" };
        using var pack = p.OpenValid();
        Assert.Equal("Robot CZ", pack.Manifest.Name.Resolve());
        Assert.Equal("Robot", pack.Manifest.Name.Resolve(["fr", "en-US"]));
        Assert.Equal("Roboter", pack.Manifest.Name.Resolve(["de-AT-1996"]));
        Assert.Equal("Robot CZ", pack.Manifest.Name.Resolve(["de"]));
        Assert.Equal("Robot CZ", pack.Manifest.Name.ToString());
    }
}
