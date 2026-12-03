using System.Text;
using CharacterRuntime.Conformance;
using CharacterRuntime.Conformance.Fixtures;
using CharacterRuntime.Conformance.Fixtures.Pack;
using CharacterRuntime.Conformance.Fixtures.Script;

// Conformance fixture generator and suite runner (conformance/specifications/Conformance.md §11, §12).
//   ConformanceFixtures <directory> [--check] [--suite runtime|script|pack] [--cross-check]
//       Writes the fixture sets into <directory> (the conformance repository): the runtime suite (inputs/*.b64, fixtures/Cnn/*.json,
//       manifest.json), the CharacterScript suite (script/) and the CharacterPack suite (pack/); stale files of those kinds are removed.
//       --check writes nothing and reports files that differ from what the code generates (exit code 1). --suite limits the work to
//       one suite. --cross-check also executes every script and pack fixture with this implementation and lists each result that
//       differs from the fixture's independent expectation (exit code 2 when there is one); neither side is changed.
//   ConformanceFixtures <directory> --run runtime|script|pack [--result <file>] [--full]
//       Runs the committed suite with the C# runner, prints the summary and every failure, and writes the result file (§8, §12.4).
//       Exit code 1 when a fixture fails.
if (args.Length < 1) { Console.Error.WriteLine("Usage: ConformanceFixtures <directory> [--check] [--suite runtime|script|pack] [--cross-check] | <directory> --run <suite> [--result <file>] [--full]"); return 64; }
string root = Path.GetFullPath(args[0]);
var encoding = new UTF8Encoding(false);
string? Option(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
ConformanceSuite? Suite(string? name) => name == null ? null : ConformanceSuite.Named(name) ?? throw new ArgumentException("Unknown suite: " + name);

if (Option("--run") is { } runName) return Run(Suite(runName)!, Option("--result"), args.Contains("--full"));

bool check = args.Contains("--check"), crossCheck = args.Contains("--cross-check");
var only = Suite(Option("--suite"));
int exit = 0, differences = 0;
var runtimeFiles = new Lazy<IReadOnlyDictionary<string, string>>(() => FixtureSuite.Files());
byte[] RuntimeInput(string name) => FixtureInputs.Base64(runtimeFiles.Value[FixtureInputs.PathOf(name)]);

foreach (var suite in ConformanceSuite.All.Where(s => only == null || s == only))
{
    IReadOnlyDictionary<string, string> files;
    if (suite == ConformanceSuite.Runtime) files = runtimeFiles.Value;
    else if (suite == ConformanceSuite.Script)
    {
        if (crossCheck) differences += CrossCheck("script", () => ScriptSuite.Files((kind, input) => ConformanceRunner.ExecuteGuarded(kind, input, RuntimeInput)));
        files = ScriptSuite.Files();
    }
    else
    {
        if (crossCheck) differences += CrossCheck("pack", () => PackSuite.Files((kind, input, inputs) => ConformanceRunner.ExecuteGuarded(kind, input, inputs)));
        files = PackSuite.Files();
    }
    int different = Write(suite, files);
    Console.WriteLine($"{suite.Name}: {files.Count} files ({files.Keys.Count(k => k.StartsWith(suite.Root + "fixtures/", StringComparison.Ordinal))} fixtures, " +
        $"{files.Keys.Count(k => k.StartsWith(suite.Root + "inputs/", StringComparison.Ordinal))} inputs), {different} {(check ? "different" : "written or removed")}; {Path.Combine(root, suite.Root)}");
    if (check && different > 0) exit = 1;
}
if (crossCheck) Console.WriteLine($"cross-check: {differences} fixture results differ from their expectations");
return exit != 0 ? exit : differences > 0 ? 2 : 0;

// Writes (or with --check compares) one suite's files; removes stale fixture and input files of the suite's folders.
int Write(ConformanceSuite suite, IReadOnlyDictionary<string, string> files)
{
    int different = 0;
    foreach (var (path, text) in files)
    {
        string full = Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar));
        bool same = File.Exists(full) && File.ReadAllText(full, encoding).Replace("\r\n", "\n") == text; // Git may check files out with CR LF
        if (same) continue;
        different++;
        if (check) { Console.WriteLine("differs: " + path); continue; }
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text, encoding);
    }
    foreach (string folder in suite.GeneratedFolders)
    {
        string directory = Path.Combine(root, folder.Replace('/', Path.DirectorySeparatorChar));
        if (!Directory.Exists(directory)) continue;
        foreach (string full in Directory.GetFiles(directory, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(root, full).Replace(Path.DirectorySeparatorChar, '/');
            if (files.ContainsKey(relative) || !(relative.EndsWith(".json", StringComparison.Ordinal) || relative.EndsWith(".b64", StringComparison.Ordinal))) continue;
            different++;
            if (check) Console.WriteLine("stale: " + relative); else File.Delete(full);
        }
    }
    return different;
}

// Builds a suite with the implementation as cross-checking runner; the generator reports every difference at once.
static int CrossCheck(string name, Action build)
{
    try { build(); return 0; }
    catch (InvalidOperationException ex) when (ex.Message.Contains("differ", StringComparison.Ordinal))
    {
        var lines = ex.Message.Split('\n').Skip(1).Where(l => l.Length > 0).ToArray();
        foreach (string line in lines) Console.WriteLine($"{name} difference: {line}");
        return lines.Length;
    }
}

// Runs a committed suite and writes its result file.
int Run(ConformanceSuite suite, string? resultPath, bool full)
{
    var result = ConformanceRunner.RunSuite(path => File.ReadAllBytes(Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar))), suite: suite);
    foreach (var f in result.Fixtures.Where(f => !f.Pass)) Console.WriteLine($"FAIL {f.Id}: {f.Difference}");
    Console.WriteLine($"{suite.Name}: {result.Passed}/{result.Fixtures.Count} passed; suiteSha256 {result.SuiteSha256}; expected {result.ExpectedSuiteSha256}");
    foreach (var b in result.Baselines)
    {
        var members = result.Fixtures.Where(f => b.Groups.Contains(f.Group)).ToArray();
        Console.WriteLine($"baseline {b.Name}: {members.Count(f => f.Pass)}/{members.Length} passed (expected digest {b.SuiteSha256})");
    }
    if (resultPath != null) File.WriteAllText(Path.GetFullPath(resultPath), result.ToJson(full), encoding);
    return result.Failed > 0 ? 1 : 0;
}
