using System.Text;
using CharacterRuntime.Conformance.Fixtures;

// Conformance fixture generator. Usage: ConformanceFixtures <directory> [--check]
//   <directory>   the fixture set (conformance/): inputs/*.b64, fixtures/Cnn/*.json, manifest.json are written (stale files of those
//                 kinds are removed); --check writes nothing and reports files that differ from what the code generates (exit code 1).
if (args.Length < 1) { Console.Error.WriteLine("Usage: ConformanceFixtures <directory> [--check]"); return 64; }
string root = Path.GetFullPath(args[0]); bool check = args.Contains("--check");
var files = FixtureSuite.Files();
var encoding = new UTF8Encoding(false);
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
foreach (string folder in new[] { "inputs", "fixtures" })
{
    string directory = Path.Combine(root, folder);
    if (!Directory.Exists(directory)) continue;
    foreach (string full in Directory.GetFiles(directory, "*", SearchOption.AllDirectories))
    {
        string relative = Path.GetRelativePath(root, full).Replace(Path.DirectorySeparatorChar, '/');
        if (files.ContainsKey(relative) || !(relative.EndsWith(".json") || relative.EndsWith(".b64"))) continue;
        different++;
        if (check) Console.WriteLine("stale: " + relative); else File.Delete(full);
    }
}
Console.WriteLine($"{files.Count} files ({files.Keys.Count(k => k.StartsWith("fixtures/"))} fixtures, {files.Keys.Count(k => k.StartsWith("inputs/"))} inputs), {different} {(check ? "different" : "written or removed")}; {root}");
return check && different > 0 ? 1 : 0;
