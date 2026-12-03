using System.Text;
using CharacterRuntime.Conformance.Fixtures.Script;
using CharacterRuntime.Script;
using CharacterRuntime.Script.Values;
using Xunit;
using Map = System.Collections.Generic.IReadOnlyDictionary<string, object?>;

namespace CharacterRuntime.Conformance.Tests;

/// <summary>
/// The CharacterScript suite (Conformance.md §12, §13) on this implementation: the committed <c>script/</c> files are exactly what the
/// generator produces, the runner reproduces every expectation except the explicitly listed, triaged ones, and the result file has the
/// format of §12.4. The lists below may only shrink: a fixture that starts to pass, or a new failure, fails
/// <see cref="OnlyTheTriagedFixturesFail"/>.
/// </summary>
public sealed class ScriptConformanceTests
{
    static readonly Lazy<SuiteResult> Suite = new(() => ConformanceRunner.RunSuite(ConformanceSuiteTests.Read, suite: ConformanceSuite.Script));

    /// <summary>Fixtures whose implementation result differs from the independent expectation, by the owner the triage assigned
    /// (runner report, "Triage"). Neither side is changed; the list may only shrink, and every fixture passes now.</summary>
    internal static readonly string[] TriagedDifferences = [];

    [Fact]
    public void TheCommittedScriptSuiteIsExactlyWhatTheGeneratorProduces()
        => SuiteFiles.AssertCommitted(ScriptSuite.Files(), ConformanceSuite.Script);

    [Fact]
    public void OnlyTheTriagedFixturesFail()
    {
        var suite = Suite.Value;
        var failing = suite.Fixtures.Where(f => !f.Pass).Select(f => f.Id).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(TriagedDifferences.Order(StringComparer.Ordinal), failing);
        Assert.All(suite.Fixtures, f => Assert.DoesNotContain("runnerError", Canonical.Serialize(f.Actual)));
        Assert.Equal(354, suite.Fixtures.Count);
        Assert.Equal(354, suite.Passed);
    }

    [Fact]
    public void TheResultFileHasTheScriptFormatAndNoBaselines()
    {
        var suite = Suite.Value;
        var result = (Map)Canonical.Parse(suite.ToJson())!;
        Assert.Equal("characterscript-conformance-result/1", result["format"]);
        Assert.False(result.ContainsKey("baselines"));
        var manifest = ConformanceManifest.Parse(ConformanceSuiteTests.Read("script/manifest.json"), ConformanceSuite.Script);
        Assert.Equal(manifest.SuiteSha256, result["expectedSuiteSha256"]);
        Assert.Equal(suite.SuiteSha256, result["suiteSha256"]);
        Assert.Equal(["S01", "S02", "S03", "S04", "S05", "S06", "S07", "S08", "S09", "S10", "S11", "S12", "S13", "S14", "S15", "S16", "S17"], ((Map)result["groups"]!).Keys);
        // The runtime manifest is not a script manifest.
        Assert.Equal("manifest", Assert.Throws<ConformanceException>(() => ConformanceManifest.Parse(ConformanceSuiteTests.Read("manifest.json"), ConformanceSuite.Script)).Code);
    }

    [Fact]
    public void ParseAndValidateResultsAreCanonical()
    {
        static object? Run(string kind, params (string, object?)[] input) => ConformanceRunner.ExecuteGuarded(kind, Canonical.Obj(input), _ => []);
        var tree = (Map)Run("script-parse", ("source", "Version 1.0\nPublic Sub Main()\nEnd Sub\n"))!;
        Assert.IsAssignableFrom<Map>(tree["tree"]);
        Assert.Equal("{\"diagnostics\":[{\"code\":\"invalid-encoding\",\"column\":2,\"line\":2}]}",
            Canonical.Serialize(Run("script-parse", ("sourceBase64", Convert.ToBase64String([.. "Version 1.0\n'"u8, 0xFF])))));
        // A lower limit applies (CF §13.1): 3 statements allowed, 4 written.
        Assert.Contains("limit-exceeded", Canonical.Serialize(Run("script-validate", ("source", "Version 1.0\nPublic Sub Main()\n    Sleep 1\n    Sleep 1\n    Sleep 1\n    Sleep 1\nEnd Sub\n"),
            ("limits", Canonical.Obj(("statements", 3L)))))!);
        Assert.Equal("{\"diagnostics\":[{\"code\":\"unused-variable\",\"column\":9,\"line\":3,\"severity\":\"warning\"}]}",
            Canonical.Serialize(Run("script-validate", ("source", "Version 1.0\nPublic Sub Main()\n    Dim x As Long\nEnd Sub\n"))));
        // Fixture errors (CF §12.2): an unknown limit, a limit above twice its default, an unknown member, both source forms.
        Assert.Equal("{\"runnerError\":\"fixture\"}", Canonical.Serialize(Run("script-parse", ("source", "x"), ("limits", Canonical.Obj(("lines", 3L))))));
        Assert.Equal("{\"runnerError\":\"fixture\"}", Canonical.Serialize(Run("script-parse", ("source", "x"), ("limits", Canonical.Obj(("statements", 20_001L))))));
        Assert.Equal("{\"runnerError\":\"fixture\"}", Canonical.Serialize(Run("script-parse", ("source", "x"), ("seed", 1L))));
        Assert.Equal("{\"runnerError\":\"fixture\"}", Canonical.Serialize(Run("script-parse", ("source", "x"), ("sourceBase64", "eA=="))));
        // script-eval: a script with an error is its diagnostics. script-run: an unknown member and a script that does not parse are
        // fixture errors (CF §12.2, §13.5).
        Assert.Equal("{\"diagnostics\":[{\"code\":\"type-mismatch\",\"column\":9,\"line\":4,\"severity\":\"error\"}]}",
            Canonical.Serialize(Run("script-eval", ("source", "Version 1.0\nPublic Sub Main()\n    Dim N As Long\n    N = \"text\"\nEnd Sub\n"))));
        Assert.Equal("{\"runnerError\":\"fixture\"}", Canonical.Serialize(Run("script-run", ("source", "x"), ("seed", 1L))));
    }

    [Fact]
    public void TypedValuesKeepTheirBits()
    {
        Assert.Equal("[\"Single\",\"3dcccccd\"]", Canonical.Serialize(TypedValues.ToTyped(ScriptValue.FromSingle(0.1f))));
        Assert.Equal("[\"Single\",\"80000000\"]", Canonical.Serialize(TypedValues.ToTyped(ScriptValue.FromSingle(-0f))));
        Assert.Equal("[\"Double\",\"3fb999999999999a\"]", Canonical.Serialize(TypedValues.ToTyped(ScriptValue.FromDouble(0.1))));
        Assert.Equal("[\"Integer\",-32768]", Canonical.Serialize(TypedValues.ToTyped(ScriptValue.FromInteger(short.MinValue))));
        Assert.Equal("[\"String\",\"Ahoj, 😀\"]", Canonical.Serialize(TypedValues.ToTyped(ScriptValue.FromString("Ahoj, 😀"))));
        foreach (string typed in new[] { "[\"Byte\",255]", "[\"Long\",-2147483648]", "[\"Boolean\",true]", "[\"Double\",\"8000000000000000\"]", "[\"Single\",\"00000001\"]" })
            Assert.Equal(typed, Canonical.Serialize(TypedValues.ToTyped(TypedValues.FromTyped(Canonical.Parse(typed)))));
        foreach (string bad in new[] { "[\"Byte\",256]", "[\"Integer\",32768]", "[\"Single\",\"3DCCCCCD\"]", "[\"Single\",\"7f800000\"]", "[\"Double\",\"7ff8000000000000\"]", "[\"Variant\",1]", "[\"Long\"]" })
            Assert.Equal("fixture", Assert.Throws<ConformanceException>(() => TypedValues.FromTyped(Canonical.Parse(bad))).Code);
    }
}

/// <summary>Reproducibility of a generated suite (shared by the script and pack suites).</summary>
static class SuiteFiles
{
    /// <summary>The committed files of <paramref name="suite"/> equal the generator's output byte for byte (LF, UTF-8, no BOM), and its
    /// folders hold nothing else. Regenerate with tools/ConformanceFixtures and review the diff when this fails.</summary>
    public static void AssertCommitted(IReadOnlyDictionary<string, string> generated, ConformanceSuite suite)
    {
        Assert.All(generated.Keys, path => Assert.StartsWith(suite.Root, path, StringComparison.Ordinal));
        var different = Differences(ConformanceSuiteTests.Root(), generated, suite.GeneratedFolders);
        Assert.True(different.Count == 0, string.Join("\n", different.Take(20)));
    }

    /// <summary>Compares the files under <paramref name="root"/> with the generator's output: every generated file must exist with the
    /// same text (Git may check text files out with CR LF, so line ends are not compared), and <paramref name="folders"/> may hold no
    /// other file. Finder metadata (<c>.DS_Store</c>, which macOS creates in any folder it displays) is the only exception.</summary>
    public static List<string> Differences(string root, IReadOnlyDictionary<string, string> generated, IEnumerable<string> folders)
    {
        var different = new List<string>();
        foreach (var (path, text) in generated)
        {
            string full = Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full)) { different.Add("missing " + path); continue; }
            if (File.ReadAllText(full, Encoding.UTF8).Replace("\r\n", "\n") != text) different.Add("differs " + path);
        }
        foreach (string folder in folders)
        {
            string directory = Path.Combine(root, folder.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(directory)) continue;
            foreach (string full in Directory.GetFiles(directory, "*", SearchOption.AllDirectories))
                if (Path.GetFileName(full) != ".DS_Store" && !generated.ContainsKey(Path.GetRelativePath(root, full).Replace(Path.DirectorySeparatorChar, '/')))
                    different.Add("stale " + full);
        }
        return different;
    }
}
