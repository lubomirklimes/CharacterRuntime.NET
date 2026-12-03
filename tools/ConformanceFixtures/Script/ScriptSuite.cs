using System.Text;
using static CharacterRuntime.Conformance.Canonical;
using Map = System.Collections.Generic.SortedDictionary<string, object?>;

namespace CharacterRuntime.Conformance.Fixtures.Script;

/// <summary>
/// The CharacterScript conformance suite (Integration.md §7.3; protocol <c>characterscript-conformance/1</c>, coordinator decision §D):
/// <c>script-parse</c> diagnostics (S01) and canonical trees (S02), <c>script-validate</c> (S01, S03 and the static parts of S07–S09, S15) and <c>script-eval</c>
/// (S01, S04–S09, S14, S15). Every expected result is written by hand from CharacterScript.md (CS); floating-point values were computed
/// with an independent exact reference (rational arithmetic for class-1 operations, the netlib fdlibm 5.3 sources compiled without
/// contraction for class-2 functions, CS §6.9, §11.4) and are written here as bit patterns. No CharacterScript implementation is
/// involved. When a runner is supplied to <see cref="Files"/>, every fixture is also executed and must reproduce its expectation.
/// </summary>
public static partial class ScriptSuite
{
    public const string Format = "characterscript-conformance/1", Label = "characterscript", Root = "script/";

    public sealed record Definition(string Id, string Group, string Kind, string Title, string[] Rules, Map Input, object? Expected);

    /// <summary>Executes one fixture input (kind and input) and returns the actual canonical result.</summary>
    public delegate object? Runner(string kind, Map input);

    /// <summary>
    /// Maps a source and a (1-based line, 1-based ordinal on that line) to a statement id (CS §16.1). Expectations name statements by
    /// position (<see cref="Stmt"/>); the ids are computed when the suite is built, so the numbering rule can be replaced in one place.
    /// The default is <see cref="StatementIds.Resolve"/>.
    /// </summary>
    public static Func<string, int, int, long> StatementId { get; set; } = StatementIds.Resolve;

    static readonly List<Definition> list = [];

    public static IReadOnlyList<Definition> Build()
    {
        lock (list)
        {
            if (list.Count > 0) return list;
            Lexical(); Syntax(); Static(); Numeric(); Mathematics(); Strings(); Procedures(); Arrays(); Records(); Errors(); Limits(); Runs();
            BasicCBoolAscii(); BasicStringWorkUnits();
            list.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var d in list)
                if (!ids.Add(d.Id)) throw new InvalidOperationException("duplicate fixture id " + d.Id);
            return list;
        }
    }

    /// <summary>The suite as files (path relative to the conformance repository → UTF-8 text with LF line ends): <c>script/manifest.json</c>
    /// and <c>script/fixtures/Snn/&lt;id&gt;.json</c>, the same shape as <c>FixtureSuite.Files()</c>.</summary>
    public static IReadOnlyDictionary<string, string> Files(Runner? runner = null)
    {
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var entries = new List<object?>();
        var digest = new StringBuilder();
        var failures = new List<string>();
        foreach (var d in Build())
        {
            string hash = Hash(d.Expected), file = $"{Root}fixtures/{d.Group}/{d.Id}.json";
            files[file] = Pretty(Obj(("format", Format), ("id", d.Id), ("group", d.Group), ("kind", d.Kind), ("title", d.Title),
                ("rules", ListOf(d.Rules)), ("label", Label), ("input", d.Input), ("expected", d.Expected), ("expectedSha256", hash)));
            entries.Add(Obj(("id", d.Id), ("file", file), ("sha256", hash)));
            digest.Append(d.Id).Append(' ').Append(hash).Append('\n');
            if (runner != null)
            {
                object? actual;
                try { actual = runner(d.Kind, d.Input); }
                catch (Exception e) { failures.Add(d.Id + ": " + e.GetType().Name + " " + e.Message); continue; }
                string? difference = FirstDifference(d.Expected, actual);
                if (difference != null) failures.Add(d.Id + ": " + difference);
            }
        }
        if (failures.Count > 0) throw new InvalidOperationException(failures.Count + " script fixtures differ:\n" + string.Join("\n", failures));
        foreach (var (name, bytes) in Inputs) files[Root + "inputs/" + name + ".b64"] = FixtureInputs.ToBase64Text(bytes);
        files[Root + "manifest.json"] = Pretty(Obj(("format", Format), ("suiteSha256", Sha256(Encoding.UTF8.GetBytes(digest.ToString()))),
            ("fixtures", entries), ("inputs", Inputs.Select(i => (object?)Obj(("name", i.Key), ("file", Root + "inputs/" + i.Key + ".b64"),
                ("sha256", Sha256(i.Value)), ("length", (long)i.Value.Length))).ToList())));
        return files;
    }

    // ------------------------------------------------------------------ typed values (decision §D)
    static List<object?> V(string type, object value) => List(type, value);
    static List<object?> B(long n) => V("Byte", n);
    static List<object?> I(long n) => V("Integer", n);
    static List<object?> L(long n) => V("Long", n);
    static List<object?> Sg(string bits) => V("Single", bits);
    static List<object?> D(string bits) => V("Double", bits);
    static List<object?> T(bool b) => V("Boolean", b);
    static List<object?> S(string s) => V("String", s);

    /// <summary>One <c>RaiseEvent</c> of the result's <c>raised</c> list.</summary>
    static List<object?> R(string name, params List<object?>[] args) => List(name, ListOf(args));

    /// <summary>A statement named by position: the <paramref name="ordinal"/>-th statement that starts on <paramref name="line"/>.</summary>
    sealed record Stmt(int Line, int Ordinal = 1);

    /// <summary>A <c>script-error</c> event (CS §16.4) as the eval result lists it.</summary>
    static Map Er(long number, int line, bool handled, int ordinal = 1)
        => Obj(("number", number), ("statement", new Stmt(line, ordinal)), ("handled", handled));

    /// <summary>The error that failed the execution.</summary>
    static Map Fail(long number, int line, int ordinal = 1) => Obj(("number", number), ("statement", new Stmt(line, ordinal)));

    static Map Diag(string code, string severity, long line, long column) => Obj(("code", code), ("severity", severity), ("line", line), ("column", column));
    static Map PDiag(string code, long line, long column) => Obj(("code", code), ("line", line), ("column", column));

    static void Add(string id, string kind, string title, string[] rules, Map input, object? expected)
    {
        string source = input.TryGetValue("source", out var s) ? (string)s! : Encoding.UTF8.GetString(Convert.FromBase64String((string)input["sourceBase64"]!));
        list.Add(new Definition(id, id[..3], kind, title, rules, input, ResolveStatements(expected, source)));
    }

    static object? ResolveStatements(object? value, string source) => value switch
    {
        Stmt s => StatementId(source, s.Line, s.Ordinal),
        Map m => new Map(m.ToDictionary(p => p.Key, p => ResolveStatements(p.Value, source)), StringComparer.Ordinal),
        List<object?> l => l.Select(v => ResolveStatements(v, source)).ToList(),
        _ => value,
    };

    /// <summary>A <c>script-eval</c> fixture (decision §D): the result lists every <c>RaiseEvent</c>, every <c>script-error</c> event and the
    /// execution's error.</summary>
    static void Eval(string id, string title, string[] rules, string source, object?[] raised, Map[]? errors = null, Map? error = null,
        long? seed = null, string? entry = null, object? arguments = null, Map? limits = null, string? status = null)
    {
        var input = Obj(("source", source));
        if (entry != null) input["entry"] = entry;
        if (arguments != null) input["arguments"] = arguments;
        if (seed != null) input["seed"] = seed.Value;
        if (limits != null) input["limits"] = limits;
        Add(id, "script-eval", title, rules, input, Obj(("status", status ?? (error == null ? "completed" : "failed")), ("raised", ListOf(raised)),
            ("errors", ListOf(errors ?? [])), ("error", error)));
    }

    /// <summary>A <c>script-eval</c> fixture whose start is refused by <c>createInstance</c> or <c>run</c> (CF §13.4): the sorted codes.</summary>
    static void Refuse(string id, string title, string[] rules, string source, string[] codes, Map? limits = null, string? entry = null, object? arguments = null)
    {
        var input = Obj(("source", source));
        if (entry != null) input["entry"] = entry;
        if (arguments != null) input["arguments"] = arguments;
        if (limits != null) input["limits"] = limits;
        Add(id, "script-eval", title, rules, input, Obj(("refused", ListOf(codes.Order(StringComparer.Ordinal).Cast<object?>()))));
    }

    /// <summary>A <c>script-validate</c> fixture: all diagnostics, sorted by line, column, code.</summary>
    static void Validate(string id, string title, string[] rules, string source, Map[] diagnostics, Map? environment = null)
    {
        var input = Obj(("source", source));
        if (environment != null) input["environment"] = environment;
        Add(id, "script-validate", title, rules, input, Obj(("diagnostics", ListOf(Sorted(diagnostics)))));
    }

    /// <summary>A <c>script-parse</c> fixture that fails: all parse diagnostics, sorted by line, column, code.</summary>
    static void ParseFails(string id, string title, string[] rules, Map input, Map[] diagnostics)
        => Add(id, "script-parse", title, rules, input, Obj(("diagnostics", ListOf(Sorted(diagnostics)))));

    /// <summary>A <c>script-parse</c> fixture that succeeds: the canonical tree (CS §16.5), written as canonical JSON text.</summary>
    static void Tree(string id, string title, string[] rules, string source, string tree)
        => Add(id, "script-parse", title, rules, Obj(("source", source)), Obj(("tree", Parse(tree.Trim()))));

    static IEnumerable<Map> Sorted(Map[] diagnostics) => diagnostics.OrderBy(d => (long)d["line"]!).ThenBy(d => (long)d["column"]!)
        .ThenBy(d => (string)d["code"]!, StringComparer.Ordinal);

    static string B64(byte[] bytes) => Convert.ToBase64String(bytes);

    /// <summary>A fixture source: the text of a raw string literal plus the final line end.</summary>
    static string Src(string text) => text + "\n";
}
