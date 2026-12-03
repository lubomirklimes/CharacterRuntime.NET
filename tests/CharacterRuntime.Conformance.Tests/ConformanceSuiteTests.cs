using System.Runtime.CompilerServices;
using System.Text;
using CharacterRuntime.Conformance.Fixtures;
using Xunit;
using Map = System.Collections.Generic.IReadOnlyDictionary<string, object?>;

namespace CharacterRuntime.Conformance.Tests;

/// <summary>
/// The conformance check of the C# runtime: every committed fixture passes, and the committed fixture set is exactly what
/// the generator produces from code.
/// </summary>
public sealed class ConformanceSuiteTests
{
    internal static string Root([CallerFilePath] string path = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", "..", "conformance"));
    internal static byte[] Read(string relative) => File.ReadAllBytes(Path.Combine(Root(), relative.Replace('/', Path.DirectorySeparatorChar)));
    internal static readonly Lazy<SuiteResult> Suite = new(() => ConformanceRunner.RunSuite(Read));
    internal static readonly Lazy<Dictionary<string, ConformanceFixture>> Fixtures = new(() =>
        ConformanceManifest.Parse(Read(ConformanceManifest.FileName)).Fixtures.ToDictionary(f => f.Id, f => ConformanceFixture.Parse(Read(f.File))));
    internal static Map Expected(string id) => (Map)Fixtures.Value[id].Expected!;
    internal static IEnumerable<Map> Events(string id, string? type = null)
        => ((IEnumerable<object?>)Expected(id)["events"]!).Cast<Map>().Where(e => type == null || (string)e["type"]! == type);

    [Fact]
    public void EveryCommittedFixturePassesOnThisRuntime()
    {
        var suite = Suite.Value;
        Assert.True(suite.Failed == 0, string.Join("\n", suite.Fixtures.Where(f => !f.Pass).Select(f => f.Id + ": " + f.Difference)));
        Assert.Equal(suite.ExpectedSuiteSha256, suite.SuiteSha256);
        // The manifest carries the digest a conforming implementation must reproduce (Conformance.md §8).
        Assert.Equal(suite.SuiteSha256, ConformanceManifest.Parse(Read(ConformanceManifest.FileName)).SuiteSha256);
        Assert.Contains("\"suiteSha256\": \"" + suite.SuiteSha256 + "\"", System.Text.Encoding.UTF8.GetString(Read(ConformanceManifest.FileName)));
        Assert.True(suite.Fixtures.Count >= 300, "fixture count " + suite.Fixtures.Count);
    }

    [Fact]
    public void EveryCatalogueGroupHasFixtures()
    {
        var groups = Suite.Value.ByGroup;
        for (int g = 1; g <= 17; g++) Assert.True(groups.TryGetValue("C" + g, out var count) && count.Total >= 5 && count.Passed == count.Total, "C" + g);
    }

    /// <summary>Reproducibility: the generator's output equals the committed files byte for byte (LF, UTF-8, no byte-order mark), and
    /// nothing else lies in the fixture folders. Regenerate with tools/ConformanceFixtures and review the diff when this fails.</summary>
    [Fact]
    public void TheCommittedFixtureSetIsExactlyWhatTheGeneratorProduces()
    {
        var different = SuiteFiles.Differences(Root(), FixtureSuite.Files(), ["inputs", "fixtures"]);
        Assert.True(different.Count == 0, string.Join("\n", different.Take(20)));
    }

    /// <summary>The fixture-set comparison ignores Finder metadata and nothing else.</summary>
    [Fact]
    public void TheFixtureSetComparisonIgnoresOnlyFinderMetadata()
    {
        string root = Path.Combine(Path.GetTempPath(), "fixture-set-" + Guid.NewGuid().ToString("N"));
        var generated = new Dictionary<string, string> { ["fixtures/C01/a.json"] = "{\"a\":1}\n", ["inputs/b.b64"] = "QQ==\n" };
        string[] folders = ["inputs", "fixtures"];
        string Full(string relative) => Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        try
        {
            foreach (var (path, text) in generated) { Directory.CreateDirectory(Path.GetDirectoryName(Full(path))!); File.WriteAllText(Full(path), text); }
            Assert.Empty(SuiteFiles.Differences(root, generated, folders));                                       // clean

            File.WriteAllBytes(Full("fixtures/.DS_Store"), [0, 0, 0, 1]);
            File.WriteAllBytes(Full("fixtures/C01/.DS_Store"), [0, 0, 0, 1]);
            Assert.Empty(SuiteFiles.Differences(root, generated, folders));                                       // Finder metadata

            File.WriteAllText(Full("fixtures/C01/extra.json"), "{}\n");
            Assert.Equal(["stale " + Full("fixtures/C01/extra.json")], SuiteFiles.Differences(root, generated, folders));   // unexpected
            File.Delete(Full("fixtures/C01/extra.json"));

            File.WriteAllText(Full("fixtures/C01/a.json"), "{\"a\":2}\n");
            Assert.Equal(["differs fixtures/C01/a.json"], SuiteFiles.Differences(root, generated, folders));      // modified

            File.Delete(Full("fixtures/C01/a.json"));
            Assert.Equal(["missing fixtures/C01/a.json"], SuiteFiles.Differences(root, generated, folders));      // missing
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void InputsMatchTheirManifestHashesAndStayCompact()
    {
        var manifest = ConformanceManifest.Parse(Read(ConformanceManifest.FileName));
        Assert.All(manifest.Inputs, input =>
        {
            byte[] bytes = FixtureInputs.Read(Read, input.Name);
            Assert.Equal(input.Sha256, Canonical.Sha256(bytes));
            Assert.Equal(input.Length, bytes.Length);
            Assert.True(bytes.Length < 16 * 1024, input.Name);   // synthetic characters only
        });
        // The repository's own metadata is not part of the fixture set (a clone has a .git directory, a submodule a .git file).
        string git = Path.Combine(Root(), ".git");
        long total = Directory.GetFiles(Root(), "*", SearchOption.AllDirectories)
            .Where(f => f != git && !f.StartsWith(git + Path.DirectorySeparatorChar, StringComparison.Ordinal)).Sum(f => new FileInfo(f).Length);
        Assert.True(total < 9 * 1024 * 1024 / 2, "fixture set " + total + " bytes");   // 4.5 MiB: the debugger and semantic group S17 added ~130 KB
    }

    [Fact]
    public void AChangedExpectationIsReportedWithItsPath()
    {
        var fixture = Fixtures.Value["C10-queue-fifo"];
        var expected = (SortedDictionary<string, object?>)Canonical.Parse(Canonical.Serialize(fixture.Expected))!;
        var events = (List<object?>)expected["events"]!;
        int at = events.FindIndex(e => (string)((Map)e!)["type"]! == "request-completed");    // Greet ends at 300 ms
        ((SortedDictionary<string, object?>)events[at]!)["t"] = 310_000L;
        var result = ConformanceRunner.Run(fixture with { Expected = expected, ExpectedSha256 = Canonical.Hash(expected) }, Read);
        Assert.False(result.Pass);
        Assert.Equal($"$.events[{at}].t: expected 310000, actual 300000", result.Difference);
        // A fixture whose hash was not updated with its expected value is reported too.
        Assert.False(ConformanceRunner.Run(fixture with { ExpectedSha256 = new string('0', 64) }, Read).Pass);
        // An input that does not match its recorded hash is a fixture problem, never a silent pass.
        var input = new SortedDictionary<string, object?>(fixture.Input.ToDictionary(p => p.Key, p => p.Value), StringComparer.Ordinal);
        var agent = new SortedDictionary<string, object?>(((Map)((List<object?>)input["agents"]!)[0]!).ToDictionary(p => p.Key, p => p.Value), StringComparer.Ordinal) { ["characterSha256"] = new string('1', 64) };
        input["agents"] = new List<object?> { agent };
        Assert.Contains("runnerError", Canonical.Serialize(ConformanceRunner.Run(fixture with { Input = input }, Read).Actual));
    }

    [Fact]
    public void ResultFilesCarryPerFixtureHashesAndOneSuiteDigest()
    {
        var suite = Suite.Value;
        var parsed = (Map)Canonical.Parse(suite.ToJson())!;
        Assert.Equal("characterruntime-conformance-result/1", parsed["format"]);
        Assert.Equal(suite.SuiteSha256, parsed["suiteSha256"]);
        Assert.Equal((long)suite.Fixtures.Count, parsed["total"]);
        // The digest does not depend on the platform description.
        Assert.Equal(suite.SuiteSha256, (suite with { Platform = "elsewhere", Implementation = "other" }).SuiteSha256);
    }
}

/// <summary>The canonical serialization (conformance/specifications/Conformance.md §3): fixed vectors a second implementation can check.</summary>
public sealed class CanonicalFormatTests
{
    [Fact]
    public void SerializationIsSortedCompactAndMinimallyEscaped()
    {
        var value = Canonical.Obj(("b", Canonical.List(1, -2, null, true, false)), ("a", "x\"y\\z\n\u0001é−😀"), ("A", Canonical.Obj()), ("aa", 0));
        string text = Canonical.Serialize(value);
        Assert.Equal("{\"A\":{},\"a\":\"x\\\"y\\\\z\\u000a\\u0001é−😀\",\"aa\":0,\"b\":[1,-2,null,true,false]}", text);
        Assert.Equal(Canonical.Sha256(Encoding.UTF8.GetBytes(text)), Canonical.Hash(value));
        Assert.Equal("50a61e5aa2cb3571489c8cd8cb0423626044929fe4925d001c5e708569ab0679", Canonical.Hash(value));   // check vector 4 of the format document
        // The readable form parses back to the same value.
        Assert.Equal(text, Canonical.Serialize(Canonical.Parse(Canonical.Pretty(value))));
        Assert.Equal(text, Canonical.Serialize(Canonical.Parse(Canonical.Pretty(value, 10))));
    }

    [Fact]
    public void KnownHashes()
    {
        // SHA-256 of the UTF-8 bytes of the canonical text; lowercase hexadecimal.
        Assert.Equal("44136fa355b3678a1146ad16f7e8649e94fb4fc21fe77e8310c060f61caaff8a", Canonical.Hash(Canonical.Obj()));           // {}
        Assert.Equal("74234e98afe7498fb5daf1f36ac2d78acc339464f950703b8c019892f982b90b", Canonical.Hash(null));                      // null
        Assert.Equal("4f53cda18c2baa0c0354bb5f9a3ecbe5ed12ab4d8e11ba873c2f11161202b945", Canonical.Hash(Canonical.List()));           // []
        Assert.Equal(Canonical.Sha256("{\"error\":\"bounds\"}"u8), Canonical.Hash(Canonical.Obj(("error", "bounds"))));
    }

    [Theory]
    [InlineData(0.0, 0), InlineData(0.49, 0), InlineData(0.51, 1), InlineData(-0.49, 0), InlineData(-0.51, -1), InlineData(2.75, 3), InlineData(-2.75, -3), InlineData(1e9, 1000000000)]
    public void RoundingIsHalfUp(double value, long expected) => Assert.Equal(expected, Canonical.Round(value));

    [Fact]
    public void TiesNonFiniteValuesAndFloatsAreRefused()
    {
        Assert.Equal("rounding-tie", Assert.Throws<ConformanceException>(() => Canonical.Round(144.5)).Code);
        Assert.Equal(144_500, Canonical.Milli(144.5));
        Assert.Equal("non-finite", Assert.Throws<ConformanceException>(() => Canonical.Round(double.NaN)).Code);
        Assert.Equal("value-type", Assert.Throws<ConformanceException>(() => Canonical.Serialize(Canonical.List(1.5))).Code);
        Assert.Equal("value-type", Assert.Throws<ConformanceException>(() => Canonical.Parse("[1.0]")).Code);
        Assert.Equal("value-type", Assert.Throws<ConformanceException>(() => Canonical.Parse("{\"a\":1,\"a\":2}")).Code);
    }

    [Fact]
    public void MutationsAreAppliedInOrder()
    {
        byte[] source = [0, 1, 2, 3, 4, 5, 6, 7];
        static Map Op(params (string, object?)[] m) => Canonical.Obj(m);
        byte[] result = ConformanceRunner.Mutate(source, [Op(("op", "set"), ("offset", 1L), ("hex", "aabb")), Op(("op", "u16"), ("offset", 4L), ("value", 0x1234L)),
            Op(("op", "truncate"), ("length", 6L)), Op(("op", "append"), ("hex", "ff")), Op(("op", "u32"), ("offset", 0L), ("value", 0x04030201L)), Op(("op", "insert"), ("offset", 0L), ("hex", "77"))]);
        Assert.Equal(new byte[] { 0x77, 1, 2, 3, 4, 0x34, 0x12, 0xff }, result);
        Assert.Equal(8, source.Length);
    }
}
