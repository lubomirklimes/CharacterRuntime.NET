using System.Globalization;
using System.Text;
using CharacterRuntime.Conformance.Fixtures.Script;
using Xunit;
using Map = System.Collections.Generic.IReadOnlyDictionary<string, object?>;

namespace CharacterRuntime.Conformance.Tests;

/// <summary>
/// Integrity of the generated CharacterScript conformance suite (Conformance.md §12, §13; groups of CF §15): manifest digests, fixture
/// shapes, typed values (CF §12.3), sorted diagnostics (CF §13.1), coverage of the diagnostic codes of CharacterScript.md §16.3, and the
/// statement numbering (decision G.1). No CharacterScript implementation is involved.
/// </summary>
public sealed class ScriptSuiteTests
{
    static readonly Lazy<IReadOnlyDictionary<string, string>> files = new(() => ScriptSuite.Files());
    static Map Json(string path) => (Map)Canonical.Parse(files.Value[path])!;
    static IEnumerable<Map> Items(Map map, string key) => ((IEnumerable<object?>)map[key]!).Cast<Map>();
    static IEnumerable<Map> Fixtures() => Items(Json("script/manifest.json"), "fixtures").Select(f => Json((string)f["file"]!));

    [Fact]
    public void TheManifestDigestsAgreeWithTheFixtures()
    {
        var manifest = Json("script/manifest.json");
        Assert.Equal(ScriptSuite.Format, manifest["format"]);
        var lines = new StringBuilder(); var ids = new List<string>();
        foreach (var entry in Items(manifest, "fixtures"))
        {
            string id = (string)entry["id"]!, file = (string)entry["file"]!;
            var fixture = Json(file);
            Assert.Equal(id, fixture["id"]);
            Assert.Equal($"script/fixtures/{fixture["group"]}/{id}.json", file);
            Assert.Equal(id[..3], fixture["group"]);
            Assert.Equal(ScriptSuite.Format, fixture["format"]);
            Assert.Equal(ScriptSuite.Label, fixture["label"]);
            string hash = Canonical.Hash(fixture["expected"]);
            Assert.Equal(hash, fixture["expectedSha256"]);
            Assert.Equal(hash, entry["sha256"]);
            lines.Append(id).Append(' ').Append(hash).Append('\n');
            ids.Add(id);
        }
        Assert.Equal(ids.Order(StringComparer.Ordinal), ids);
        Assert.Equal(Canonical.Sha256(Encoding.UTF8.GetBytes(lines.ToString())), manifest["suiteSha256"]);
        // The run fixtures name two inputs: the runtime-services character and the behaviour character (CF §13.5, CS §9.1 case 4).
        var inputs = ((IEnumerable<object?>)manifest["inputs"]!).Cast<Map>().ToList();
        Assert.Equal(["behavior", "runtime"], inputs.Select(i => (string)i["name"]!));
        Assert.All(inputs, i => Assert.True(files.Value.ContainsKey((string)i["file"]!)));
        Assert.Equal(1 + inputs.Count + ids.Count, files.Value.Count);
    }

    [Fact]
    public void TheGeneratorIsDeterministic()
    {
        var again = ScriptSuite.Files();
        Assert.Equal(files.Value.Count, again.Count);
        foreach (var (path, text) in files.Value) Assert.True(again[path] == text, path);
    }

    /// <summary>Every result has the shape of its kind (CF §13.2–§13.4); typed values are well formed; diagnostics are sorted.</summary>
    [Fact]
    public void EveryResultHasTheShapeOfItsKind()
    {
        foreach (var f in Fixtures())
        {
            string id = (string)f["id"]!, kind = (string)f["kind"]!;
            var input = (Map)f["input"]!; var expected = (Map)f["expected"]!;
            Assert.True(input.ContainsKey("source") ^ input.ContainsKey("sourceBase64"), id);
            switch (kind)
            {
                case "script-eval" when expected.ContainsKey("refused"):
                    Assert.Single(expected);
                    var codes = ((IEnumerable<object?>)expected["refused"]!).Cast<string>().ToList();
                    Assert.NotEmpty(codes);
                    Assert.Equal(codes.Order(StringComparer.Ordinal), codes);
                    break;
                case "script-eval":
                    Assert.Contains((string)expected["status"]!, new[] { "completed", "failed", "ended", "running" });
                    Assert.Equal((string)expected["status"]! == "failed", expected["error"] != null);
                    foreach (var raised in (IEnumerable<object?>)expected["raised"]!)
                    {
                        var r = (IList<object?>)raised!;
                        Assert.IsType<string>(r[0]);
                        foreach (var v in (IEnumerable<object?>)r[1]!) CheckTyped((IList<object?>)v!, id);
                    }
                    foreach (var e in Items(expected, "errors"))
                    {
                        Assert.IsType<long>(e["statement"]); Assert.IsType<bool>(e["handled"]);
                        Assert.InRange((long)e["number"]!, 1, 65535);
                    }
                    if (expected["error"] is Map error)
                    {
                        // The final error of a failed execution is the last unhandled script-error.
                        var last = Items(expected, "errors").Last(e => !(bool)e["handled"]!);
                        Assert.Equal(last["number"], error["number"]); Assert.Equal(last["statement"], error["statement"]);
                    }
                    break;
                case "script-parse" when expected.ContainsKey("tree"):
                    Assert.Single(expected);
                    CheckTree(id, (string)((Map)f["input"]!)["source"]!, (Map)expected["tree"]!);
                    break;
                case "script-validate":
                case "script-parse":
                    var diagnostics = Items(expected, "diagnostics").ToList();
                    Assert.True(diagnostics.Count > 0 || kind == "script-validate", id);
                    var sorted = diagnostics.OrderBy(d => (long)d["line"]!).ThenBy(d => (long)d["column"]!).ThenBy(d => (string)d["code"]!, StringComparer.Ordinal).ToList();
                    Assert.Equal(sorted, diagnostics);
                    foreach (var d in diagnostics)
                    {
                        Assert.True((long)d["line"]! >= 1 && (long)d["column"]! >= 1, id);
                        Assert.Equal(kind == "script-validate", d.ContainsKey("severity"));
                    }
                    break;
                case "script-run":
                    // CF §13.5: the run members; script events in time order, each with a time and a type; one record per execution.
                    // inspections only in fixtures with a debugInspect step (CF §13.5 Inspection)
                    bool inspects = ((IEnumerable<object?>)input["steps"]!).Any(s => s is Map step && (string?)step.GetValueOrDefault("op") == "debugInspect");
                    Assert.Equal(inspects
                        ? ["audio", "calls", "end", "events", "executions", "final", "frames", "images", "inspections", "requests", "script"]
                        : ["audio", "calls", "end", "events", "executions", "final", "frames", "images", "requests", "script"], expected.Keys);
                    var times = Items(expected, "script").Select(e => { Assert.IsType<string>(e["type"]); return (long)e["t"]!; }).ToList();
                    Assert.Equal(times.Order(), times);
                    var executions = Items(expected, "executions").Select(e => (long)e["execution"]!).ToList();
                    Assert.Equal(executions.Distinct().Count(), executions.Count);
                    Assert.All(Items(expected, "executions"), e => Assert.Contains((string)e["status"]!, new[] { "completed", "failed", "cancelled", "ended", "running" }));
                    break;
                case "script-semantic":
                    // CF §13.7: completeness, the declared symbols in text order, the query results (and the built-in names on request)
                    Assert.Equal(input.ContainsKey("builtins") ? ["builtins", "complete", "queries", "symbols"] : ["complete", "queries", "symbols"], expected.Keys);
                    var lines = Items(expected, "symbols").Select(s => ((long)s["line"]!, (long)s["column"]!)).ToList();
                    Assert.Equal(lines.Order(), lines);
                    Assert.All(Items(expected, "symbols"), s => Assert.Equal(15, s.Count));
                    Assert.Equal(((IEnumerable<object?>)input["queries"]!).Count(), ((IEnumerable<object?>)expected["queries"]!).Count());
                    break;
                default: Assert.Fail(id + " has kind " + kind); break;
            }
        }
    }

    static readonly HashSet<string> IdKinds =
    [
        "ConstStatement", "DimStatement", "StaticStatement", "ReDimStatement", "EraseStatement", "AssignmentStatement", "SetStatement", "CallStatement",
        "ExitStatement", "OnErrorStatement", "ResumeStatement", "RaiseEventStatement", "SleepStatement", "WaitForStatement", "UnloadStatement",
        "DoEventsStatement", "EndStatement", "SingleLineIf", "IfBlock", "ElseIfClause", "ElseClause", "SelectBlock", "CaseClause", "CaseElseClause",
        "ForBlock", "DoBlock", "WhileBlock", "WithBlock", "ParallelBlock", "BranchClause",
    ];

    /// <summary>A canonical tree (CS §16.5): every node has kind, line and column; exactly the id kinds carry <c>id</c> (null only outside
    /// procedures); the ids written in the tree agree with <see cref="ScriptSuite.StatementId"/> applied to the source (decision G.1), and
    /// inside each procedure they are consecutive in pre-order.</summary>
    static void CheckTree(string id, string source, Map script)
    {
        Assert.Equal("Script", script["kind"]);
        var perLine = new Dictionary<long, int>();
        string[] physical = source.Split('\n');
        long next = 0;
        void Walk(Map node, bool inProcedure)
        {
            string kind = (string)node["kind"]!;
            Assert.IsType<long>(node["line"]); Assert.IsType<long>(node["column"]);
            Assert.True(IdKinds.Contains(kind) == node.ContainsKey("id"), id + ": " + kind);
            if (node.TryGetValue("id", out var value))
            {
                if (!inProcedure) Assert.Null(value);
                else
                {
                    long line = (long)node["line"]!;
                    while (line > 1 && physical[line - 2].EndsWith(" _", StringComparison.Ordinal)) line--;   // the logical line's first physical line
                    int ordinal = perLine[line] = perLine.GetValueOrDefault(line) + 1;
                    Assert.Equal(next++, (long)value!);
                    Assert.Equal(ScriptSuite.StatementId(source, (int)line, ordinal), (long)value!);
                }
            }
            bool inner = inProcedure || kind is "SubProcedure" or "FunctionProcedure";
            var children = node.Values.SelectMany(v => v switch { Map m => [m], List<object?> l => l.OfType<Map>(), _ => [] })
                .OrderBy(c => (long)c["line"]!).ThenBy(c => (long)c["column"]!);
            foreach (var child in children) Walk(child, inner);
        }
        Walk(script, false);
    }

    static void CheckTyped(IList<object?> value, string id)
    {
        Assert.Equal(2, value.Count);
        switch ((string)value[0]!)
        {
            case "Byte": Assert.InRange((long)value[1]!, 0, 255); break;
            case "Integer": Assert.InRange((long)value[1]!, -32768, 32767); break;
            case "Long": Assert.InRange((long)value[1]!, int.MinValue, int.MaxValue); break;
            case "Boolean": Assert.IsType<bool>(value[1]); break;
            case "String": Assert.IsType<string>(value[1]); break;
            case "Single":
                Assert.Matches("^[0-9a-f]{8}$", (string)value[1]!);
                Assert.True(float.IsFinite(BitConverter.Int32BitsToSingle(int.Parse((string)value[1]!, NumberStyles.HexNumber, CultureInfo.InvariantCulture))), id);
                break;
            case "Double":
                Assert.Matches("^[0-9a-f]{16}$", (string)value[1]!);
                Assert.True(double.IsFinite(BitConverter.Int64BitsToDouble(long.Parse((string)value[1]!, NumberStyles.HexNumber, CultureInfo.InvariantCulture))), id);
                break;
            default: Assert.Fail(id + ": type " + value[0]); break;
        }
    }

    [Fact]
    public void EveryGroupWithoutTheRuntimeHasFixtures()
    {
        var groups = Fixtures().GroupBy(f => (string)f["group"]!).ToDictionary(g => g.Key, g => g.Count());
        foreach (string g in new[] { "S01", "S03", "S04", "S05", "S06", "S07", "S08", "S09", "S14", "S15" })
            Assert.True(groups.GetValueOrDefault(g) >= 3, g);
    }

    /// <summary>The parse and static codes of CS §16.3 that a fixture without runtime can produce are all exercised.</summary>
    [Fact]
    public void TheStaticAndParseCodesAreExercised()
    {
        string[] codes =
        [
            "invalid-encoding", "invalid-character", "line-too-long", "unterminated-string", "invalid-number", "type-suffix", "unexpected-token",
            "missing-version", "unsupported-version", "reserved-word", "not-supported", "label-not-alone", "call-parentheses", "nested-single-line-if",
            "block-mismatch", "missing-type", "duplicate-declaration", "shadowed-name", "unknown-name", "unknown-member", "unknown-type", "type-mismatch",
            "byref-type-mismatch", "array-byval", "record-byval", "array-fixed", "redim-fixed", "index-count", "recursive-type", "set-required",
            "set-not-allowed", "read-only", "loop-variable-assigned", "invalid-exit", "invalid-entry", "unknown-label", "missing-argument",
            "unknown-argument", "duplicate-argument", "too-many-arguments", "dynamic-name", "with-required", "handler-signature",
            "event-observed-twice", "character-conflict", "branch-assignment", "invalid-in-branch", "invalid-doevents", "constant-required",
            "constant-error", "limit-exceeded", "unreachable-code", "unused-variable", "unchecked-member", "state-preempted",
            "character-unresolved", "unknown-animation", "unknown-state", "resource-unresolved",
        ];
        var seen = Fixtures().Where(f => (string)f["kind"]! != "script-eval" && ((Map)f["expected"]!).ContainsKey("diagnostics"))
            .SelectMany(f => Items((Map)f["expected"]!, "diagnostics")).Select(d => (string)d["code"]!).ToHashSet();
        var missing = codes.Where(c => !seen.Contains(c)).ToList();
        Assert.True(missing.Count == 0, string.Join(", ", missing));
    }

    /// <summary>The run-group designs (CF §13.5) are well formed: unique ids in S10–S13 and S16, sources whose statements resolve, and
    /// a checker that accepts a result satisfying a key and rejects one that does not.</summary>
    [Fact]
    public void TheRunScenarioDesignsAreWellFormed()
    {
        var all = ScriptScenarios.All();
        Assert.Equal(all.Count, all.Select(s => s.Id).Distinct().Count());
        foreach (string g in new[] { "S10", "S11", "S12", "S13", "S16" }) Assert.True(all.Count(s => s.Group == g) >= 4, g);
        Assert.All(all, s => Assert.NotEmpty(s.Keys));
        var raise = all.Single(s => s.Id == "S12-raise-event");
        var good = (Map)Canonical.Parse("""{"executions":[{"execution":1,"status":"completed","error":null}],"script":[{"t":0,"type":"script-raised","event":"Done","arguments":[["Long",7],["String","x"]]}]}""")!;
        Assert.Empty(ScriptScenarios.Check(raise, good));
        var bad = (Map)Canonical.Parse("""{"executions":[{"execution":1,"status":"failed","error":null}],"script":[]}""")!;
        Assert.Equal(3, ScriptScenarios.Check(raise, bad).Count);
    }

    /// <summary>The statement numbering of decision G.1: 0-based over the script, source order; Dim, block statements, ElseIf, Else,
    /// Case and the parts of a single-line If count; labels, procedure headers, module declarations and block ends do not.</summary>
    [Fact]
    public void TheStatementNumbering()
    {
        const string source = "Version 1.0\nDim G As Long\nPublic Sub Main()\n    Dim x As Long: x = 1\n    If x = 1 Then\n        G = 2\n" +
            "    ElseIf x = 2 Then\n        G = 3\n    End If\n    Select Case x\n    Case 1\n        G = 4\n    End Select\n" +
            "    If x > 0 Then G = 5 Else G = 6\nHere:\n    For x = 1 To 2 ' a loop\n    Next\nEnd Sub\n\nPrivate Sub P()\n    G = _\n        7\nEnd Sub\n";
        long Id(int line, int ordinal = 1) => StatementIds.Resolve(source, line, ordinal);
        Assert.Equal(0, Id(4)); Assert.Equal(1, Id(4, 2)); Assert.Equal(2, Id(5)); Assert.Equal(3, Id(6)); Assert.Equal(4, Id(7));
        Assert.Equal(5, Id(8)); Assert.Equal(6, Id(10)); Assert.Equal(7, Id(11)); Assert.Equal(8, Id(12)); Assert.Equal(9, Id(14));
        Assert.Equal(10, Id(14, 2)); Assert.Equal(11, Id(14, 3)); Assert.Equal(12, Id(16)); Assert.Equal(13, Id(21));
        Assert.Throws<InvalidOperationException>(() => Id(9));
        Assert.Throws<InvalidOperationException>(() => Id(15));
    }
}
