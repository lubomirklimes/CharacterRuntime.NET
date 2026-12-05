using CharacterRuntime.Conformance.Fixtures.Pack;
using Xunit;
using Map = System.Collections.Generic.IReadOnlyDictionary<string, object?>;

namespace CharacterRuntime.Conformance.Tests;

/// <summary>
/// The CharacterPack suite (Conformance.md §12, §14) on this implementation, with the pack bridge's script checker for
/// <c>pack-validate</c>: the committed <c>pack/</c> files are exactly what the generator produces, the runner reproduces every
/// expectation except the explicitly listed, triaged ones, and the result file has the format of §12.4. The list may only shrink.
/// </summary>
public sealed class PackConformanceTests
{
    static readonly Lazy<SuiteResult> Suite = new(() => ConformanceRunner.RunSuite(ConformanceSuiteTests.Read, suite: ConformanceSuite.Pack));

    /// <summary>Fixtures whose implementation result differs from the independent expectation (runner report, "Triage"); the list may only shrink, and every fixture passes now.</summary>
    internal static readonly string[] TriagedDifferences = [];

    [Fact]
    public void TheCommittedPackSuiteIsExactlyWhatTheGeneratorProduces() => SuiteFiles.AssertCommitted(PackSuite.Files(), ConformanceSuite.Pack);

    [Fact]
    public void OnlyTheTriagedFixturesFail()
    {
        var suite = Suite.Value;
        var failing = suite.Fixtures.Where(f => !f.Pass).Select(f => f.Id).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(TriagedDifferences.Order(StringComparer.Ordinal), failing);
        Assert.All(suite.Fixtures, f => Assert.DoesNotContain("runnerError", Canonical.Serialize(f.Actual)));
        Assert.Equal(272, suite.Fixtures.Count);
        for (int g = 1; g <= 7; g++) Assert.True(suite.ByGroup["P0" + g].Total >= 5, "P0" + g);
    }

    [Fact]
    public void TheResultFileHasThePackFormatAndNoBaselines()
    {
        var suite = Suite.Value;
        var result = (Map)Canonical.Parse(suite.ToJson())!;
        Assert.Equal("characterpack-conformance-result/1", result["format"]);
        Assert.False(result.ContainsKey("baselines"));
        var manifest = ConformanceManifest.Parse(ConformanceSuiteTests.Read("pack/manifest.json"), ConformanceSuite.Pack);
        Assert.Equal(manifest.SuiteSha256, result["expectedSuiteSha256"]);
        Assert.Equal(["P01", "P02", "P03", "P04", "P05", "P06", "P07"], ((Map)result["groups"]!).Keys);
        // Archives are named inputs of the pack manifest (CF §12.1), not of inputs/.
        Assert.All(manifest.Inputs, i => Assert.Equal("pack/inputs/" + i.Name + ".b64", manifest.InputFile(i.Name)));
    }

    [Fact]
    public void ArchiveHashesAndCheckerDeclarationsAreChecked()
    {
        var manifest = ConformanceManifest.Parse(ConformanceSuiteTests.Read("pack/manifest.json"), ConformanceSuite.Pack);
        var basic = manifest.Inputs.Single(i => i.Name == "pack-basic");
        byte[] Named(string name) => FixtureInputs.Base64(System.Text.Encoding.ASCII.GetString(ConformanceSuiteTests.Read(manifest.InputFile(name))));
        object? Run(params (string, object?)[] input) => ConformanceRunner.ExecuteGuarded("pack-validate", Canonical.Obj(input), Named);
        Assert.Equal("{\"runnerError\":\"input-hash\"}", Canonical.Serialize(Run(("archive", "pack-basic"), ("archiveSha256", new string('0', 64)),
            ("level", "structure"), ("scriptChecker", "none"))));
        Assert.Equal("{\"runnerError\":\"fixture\"}", Canonical.Serialize(Run(("archive", "pack-basic"), ("archiveSha256", basic.Sha256),
            ("level", "structure"), ("scriptChecker", Canonical.Obj(("supportedVersion", "one"))))));
        Assert.Equal("{\"runnerError\":\"fixture\"}", Canonical.Serialize(Run(("archive", "pack-basic"), ("archiveSha256", basic.Sha256),
            ("level", "everything"), ("scriptChecker", "none"))));
        Assert.Equal("{\"diagnostics\":[],\"result\":\"valid\"}", Canonical.Serialize(Run(("archive", "pack-basic"), ("archiveSha256", basic.Sha256),
            ("level", "deep"), ("scriptChecker", Canonical.Obj(("supportedVersion", "1.0"))))));
    }
}
