using System.Text;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Tests;
using static CharacterRuntime.Conformance.Canonical;
using Map = System.Collections.Generic.SortedDictionary<string, object?>;

namespace CharacterRuntime.Conformance.Fixtures;

/// <summary>
/// The definitions of the portable conformance fixtures C1–C17 (conformance/specifications/Conformance.md §10). A definition is an input; the expected
/// result is what the reference runtime produces for it (<see cref="ConformanceRunner.Execute"/>), reviewed against the specification
/// and pinned by the fixture's hash. Regenerating must reproduce the committed files byte for byte (ConformanceSuiteTests).
/// </summary>
public static partial class FixtureSuite
{
    public sealed record Definition(string Id, string Group, string Kind, string Title, string[] Rules, string Label, Map Input);

    /// <summary>Evidence labels of a fixture's rules (conformance/specifications/Conformance.md §1).</summary>
    public const string Native = "verified-native", Fact = "binary-fact", Cr = "characterruntime", Mixed = "verified-native+characterruntime";

    static readonly List<Definition> list = [];
    static IReadOnlyDictionary<string, byte[]> characters = null!;

    public static (IReadOnlyDictionary<string, byte[]> Inputs, IReadOnlyList<Definition> Definitions) Build()
    {
        lock (list)
        {
            // Nothing here may depend on the machine's regional settings.
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
            list.Clear();
            characters = FixtureCharacters.All();
            Parse(); Malformed(); Lz(); Images(); Composition(); Mouths(); Audio(); Branching(); Requests(); ExitsAndReturns(); States(); Speech(); Timing(); Limits(); Extensions();
            foreach (var d in list) Stamp(d.Input);
            var duplicate = list.GroupBy(d => d.Id).FirstOrDefault(g => g.Count() > 1);
            if (duplicate != null) throw new InvalidOperationException("Duplicate fixture id " + duplicate.Key);
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var d in list) Collect(d.Input, used);
            return (characters.Where(c => used.Contains(c.Key)).ToDictionary(c => c.Key, c => c.Value), list.OrderBy(d => d.Id, StringComparer.Ordinal).ToArray());
        }
    }

    /// <summary>Every file of the fixture set by its relative path (LF text, UTF-8 without a byte-order mark).</summary>
    public static IReadOnlyDictionary<string, string> Files()
    {
        var (inputs, definitions) = Build();
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, bytes) in inputs) files[FixtureInputs.PathOf(name)] = FixtureInputs.ToBase64Text(bytes);
        var manifest = new List<(string, string, string)>();
        foreach (var d in definitions)
        {
            object? expected;
            try { expected = ConformanceRunner.Execute(d.Kind, d.Input, name => inputs[name]); }
            catch (ConformanceException ex) { throw new InvalidOperationException($"Fixture {d.Id} cannot be generated ({ex.Code}): {ex.Message}", ex); }
            var fixture = new ConformanceFixture(d.Id, d.Group, d.Kind, d.Title, d.Rules, d.Label, d.Input, expected, Hash(expected));
            string path = $"fixtures/{d.Id[..3]}/{d.Id}.json";
            files[path] = fixture.ToJson(); manifest.Add((d.Id, path, fixture.ExpectedSha256));
        }
        files[ConformanceManifest.FileName] = new ConformanceManifest(manifest,
            inputs.OrderBy(i => i.Key, StringComparer.Ordinal).Select(i => (i.Key, FixtureInputs.PathOf(i.Key), Sha256(i.Value), (long)i.Value.Length)).ToArray())
            { Baselines = [Runtime10] }.ToJson();
        return files;
    }

    // ---------------------------------------------------------------- helpers
    static void Add(string id, string kind, string title, string label, string[] rules, Map input)
        => list.Add(new(id, "C" + int.Parse(id.AsSpan(1, 2)).ToString(System.Globalization.CultureInfo.InvariantCulture), kind, title, rules, label, input));
    /// <summary>Adds the SHA-256 of every named input next to its name.</summary>
    static void Stamp(Map o)
    {
        if (o.GetValueOrDefault("character") is string name) o["characterSha256"] = Sha256(characters[name]);
        foreach (var value in o.Values.ToArray())
            if (value is Map m) Stamp(m);
            else if (value is IEnumerable<object?> items && value is not string) foreach (var item in items.OfType<Map>()) Stamp(item);
    }
    static void Collect(Map o, HashSet<string> used)
    {
        if (o.GetValueOrDefault("character") is string name) used.Add(name);
        foreach (var value in o.Values)
            if (value is Map m) Collect(m, used);
            else if (value is IEnumerable<object?> items && value is not string) foreach (var item in items.OfType<Map>()) Collect(item, used);
    }
    static Map O(params (string Key, object? Value)[] members)
    {
        var map = new Map(StringComparer.Ordinal);
        foreach (var (key, value) in members) if (value != null || key is "speechEnabled") map[key] = value is int i ? (long)i : value;
        return map;
    }
    static List<object?> L(params object?[] items) => items.Select(i => i is int n ? (object?)(long)n : i).ToList();
    static string B64(byte[] bytes) => Convert.ToBase64String(bytes);

    // Script building blocks.
    static Map Agent(string character, string id = "a", long seed = 0, bool visible = true, object? idle = null, int[]? samples = null, bool speechProvider = false,
        bool? speechEnabled = null, bool setSpeechEnabled = false, bool? balloon = null, string? voice = null, int x = 0, int y = 0, bool soundEffects = true, int? speed = null, int at = 0)
    {
        var a = O(("id", id), ("character", character), ("seed", seed), ("visible", visible), ("idle", idle), ("samples", samples == null ? null : L(samples.Cast<object?>().ToArray())),
            ("speechProvider", speechProvider ? true : null), ("balloon", balloon), ("voice", voice), ("x", x == 0 ? null : x), ("y", y == 0 ? null : y),
            ("soundEffects", soundEffects ? null : false), ("speed", speed), ("at", at == 0 ? null : at));
        if (setSpeechEnabled || speechEnabled != null) a["speechEnabled"] = speechEnabled; else a.Remove("speechEnabled");
        return a;
    }
    static Map Script(object agents, params Map[] steps) => O(("agents", agents is Map one ? L(one) : agents), ("steps", steps.Cast<object?>().ToList()));
    static Map Op(string op, string? agent, params (string Key, object? Value)[] more)
    { var m = O(more); m["op"] = op; if (agent != null) m["agent"] = agent; return m; }
    static Map Play(string animation, bool interrupt = false, string? agent = null) => Op("play", agent, ("animation", animation), ("interrupt", interrupt ? true : null));
    static Map PlayState(string state, string? agent = null) => Op("playState", agent, ("state", state));
    static Map Show(bool fast = false, string? agent = null) => Op("show", agent, ("fast", fast ? true : null));
    static Map Hide(bool fast = false, string? agent = null) => Op("hide", agent, ("fast", fast ? true : null));
    static Map MoveTo(int x, int y, int? speed = null, string? agent = null) => Op("moveTo", agent, ("x", x), ("y", y), ("speed", speed));
    static Map GestureAt(int x, int y, string? agent = null) => Op("gestureAt", agent, ("x", x), ("y", y));
    static Map Think(string text, string? agent = null) => Op("think", agent, ("text", text));
    static Map Speak(string text, Map? speech = null, bool recorded = false, bool? balloon = null, bool interrupt = false, string? agent = null)
        => Op("speak", agent, ("text", text), ("speech", speech), ("recorded", recorded ? true : null), ("balloon", balloon), ("interrupt", interrupt ? true : null));
    static Map Speech(int durationMs, object? words = null, object? visemes = null, bool audio = false, bool fail = false, bool deferred = false, object? phonemes = null)
        => O(("durationMs", durationMs), ("words", words), ("visemes", visemes), ("phonemes", phonemes), ("audio", audio ? true : null), ("fail", fail ? true : null), ("deferred", deferred ? true : null));
    static Map Wait(long request, string? targetAgent = null, string? agent = null)
        => Op("wait", agent, ("target", targetAgent == null ? request : O(("agent", targetAgent), ("request", request))));
    static Map Cancel(long request, string? agent = null) => Op("cancel", agent, ("request", request));
    static Map StopAll(object? kinds = null, string? agent = null) => Op("stopAll", agent, ("kinds", kinds));
    static Map Advance(int ms) => Op("advance", null, ("ms", ms));
    static Map Run(int ms, int step = 10) => Op("run", null, ("ms", ms), ("step", step));
    static Map RunUntilIdle(int step = 10, int maxMs = 30_000) => Op("runUntilIdle", null, ("step", step), ("maxMs", maxMs));
    static Map Simple(string op, string? agent = null) => Op(op, agent);

    static Character Parsed(string name) => AcsReader.Read(characters[name]);
    static Map Set(long offset, string hex) => O(("op", "set"), ("offset", offset), ("hex", hex));
    static Map U16(long offset, long value) => O(("op", "u16"), ("offset", offset), ("value", value));
    static Map U32(long offset, long value) => O(("op", "u32"), ("offset", offset), ("value", value));
    static Map Truncate(long length) => O(("op", "truncate"), ("length", length));

    // ---------------------------------------------------------------- C1
    static void Parse()
    {
        void P(string id, string name, string title, string label = Fact)
            => Add(id, "parse", title, label, name.StartsWith("acs15") ? ["ACS15 §2–§6"] : ["ACS §2–§7", "ACS §11"], O(("character", name)));
        P("C01-parse-baseline", "baseline", "ACS 2.1: layers, branches, exits, returns, states, mouth records, three sound formats");
        P("C01-parse-runtime", "runtime", "ACS 2.1: the runtime-services character (states for every runtime request kind)");
        P("C01-parse-behavior", "behavior", "ACS 2.1: exit values below -2, out-of-range targets, branch sums above 100, four branch records, return type 3");
        P("C01-parse-meta", "meta", "ACS 2.1: TTS block, balloon block, icon, two localized names, non-zero key index, file trailer");
        P("C01-parse-meta-nopace", "meta-nopace", "ACS 2.1: Style bits NoAutoHide and NoAutoPace");
        P("C01-parse-state-names-differ-in-case", "state-case", "States whose names differ only in case are distinct entries (only identical names are duplicates)");
        P("C01-parse-duplicate-animation-names", "duplicate-animation", "Two animations whose names differ only in case: the file parses", Cr);
        P("C01-parse-acs15-131", "acs15-fixture131", "ACS 1.5 (1.31): compound file, TTS and balloon, inline mouths, shared images, a zero-frame animation", Cr);
        P("C01-parse-acs15-130", "acs15-fixture130", "ACS 1.5 (1.30): three-byte balloon tail, Style bit 0x1000", Cr);
        P("C01-parse-acs15-plain", "acs15-plain131", "ACS 1.5 (1.31) without TTS and balloon", Cr);
        P("C01-parse-acs15-damaged", "acs15-damaged131", "ACS 1.5: damaged animation streams are listed as unavailable, the character still loads", Cr);
    }

    // ---------------------------------------------------------------- C2
    static void Malformed()
    {
        var c = Parsed("baseline"); long header = c.Sections[0].Offset, index = c.Sections[1].Offset, body = c.Animations[0].SourceBlock!.Offset;
        long paletteCount = header + 41, states = paletteCount + 4 + c.Palette.Length * 4 + 1;
        void M(string id, string title, string name, params Map[] mutations)
            => Add(id, "parse", title, Cr, name.StartsWith("acs15") ? ["ACS15 §7"] : ["ACS §10"], O(("character", name), ("mutations", mutations.Cast<object?>().ToList())));
        M("C02-empty-file", "An empty file", "baseline", Truncate(0));
        M("C02-truncated-signature", "Three bytes", "baseline", Truncate(3));
        M("C02-truncated-directory", "A directory cut after 35 bytes", "baseline", Truncate(35));
        M("C02-bad-signature", "An unknown signature", "baseline", Set(0, "00000000"));
        M("C02-acf-signature", "The ACF signature C4 AB CD AB", "baseline", Set(0, "c4abcdab"));
        M("C02-legacy-inner-signature", "The ACS 1.5 inner signature C1 AB CD AB at offset 0", "baseline", Set(0, "c1abcdab"));
        M("C02-major-version-3", "Header major version 3", "baseline", U16(header + 2, 3));
        M("C02-major-version-1", "Header major version 1", "baseline", U16(header + 2, 1));
        M("C02-header-locator-out-of-file", "A header locator beyond the end of the file", "baseline", U32(8, 0x7fffffff));
        M("C02-header-inside-directory", "A header locator inside the 36-byte directory", "baseline", U32(4, 8));
        M("C02-names-locator-out-of-file", "A names locator beyond the end of the file", "baseline", U32(header + 4, 0x00ffffff));
        M("C02-animation-count-excessive", "An animation count larger than the index can hold", "baseline", U32(index, 0x00100000));
        M("C02-palette-count-257", "A palette of 257 entries", "baseline", U32(paletteCount, 257));
        M("C02-string-too-long", "A string of 65,537 code units", "baseline", U32(index + 4, 65537));
        M("C02-string-truncated", "A string longer than its block", "baseline", U32(index + 4, 4000));
        M("C02-string-terminator", "A string without its NUL terminator", "baseline", Set(index + 4 + 4 + 12, "4100"));
        M("C02-string-unpaired-surrogate", "A string with an unpaired UTF-16 surrogate", "baseline", Set(index + 4 + 4, "00d8"));
        M("C02-layer-image-out-of-range", "A frame layer that names image 999", "baseline", U32(body + 18 + 1 + 4 + 2 + 2, 999));
        M("C02-sound-out-of-range", "A frame that names sound 99", "baseline", U16(body + 18 + 1 + 4 + 2 + 2 + 3 * 8, 99));
        M("C02-truncated-file", "A file cut in the middle of its data", "baseline", Truncate(characters["baseline"].Length / 2));
        M("C02-state-count-truncated", "A state count larger than the header block", "baseline", U16(states, 60000));
        M("C02-duplicate-state", "Two states with the same name", "duplicate-state");
        M("C02-acs15-truncated", "An ACS 1.5 compound file cut to 700 bytes", "acs15-plain131", Truncate(700));
        M("C02-acs15-not-a-character", "A compound-file signature followed by zeros", "acs15-plain131", Truncate(8), O(("op", "append"), ("hex", new string('0', 2 * 1016))));
    }

    // ---------------------------------------------------------------- C3
    static void Lz()
    {
        string[] rules = ["ACS §8"];
        // Pseudo-random literals from the specified generator (values 1–249), then a match, then literals: a wrong distance or length changes bytes.
        static List<LzToken> Literals(AgentRandom random, int count) { var t = new List<LzToken>(count); for (int i = 0; i < count; i++) t.Add(LzToken.Lit(1 + random.NextInt(249))); return t; }
        void Vector(string id, string title, List<LzToken> tokens, int size, string label = Native, LzTail tail = LzTail.Marker, int guard = 5, byte header = 0, bool complete = false, byte[]? stream = null)
        {
            stream ??= LzKit.Build(tokens, tail, guard, header);
            var (output, written, error) = LzKit.Model(tokens, size);
            // Self-check of the definition: a vector meant to decode must be described completely by its tokens.
            if (id.Contains("-ok-") && (error != null || written != size)) throw new InvalidOperationException($"{id}: token model wrote {written} of {size} ({error}).");
            Add(id, "lz", title, label, rules, O(("stream", B64(stream)), ("size", size), ("complete", complete ? true : null),
                // The output an independent token model gives for the token list (no decoder involved); the decoder must agree.
                ("modelSha256", id.Contains("-ok-") ? Sha256(output) : null)));
        }
        List<LzToken> Around(int seed, int at, LzToken match, int after = 40)
        { var r = new AgentRandom(seed); var t = Literals(r, at); t.Add(match); t.AddRange(Literals(r, after)); return t; }
        // Grows the output to <paramref name="target"/> bytes with long class-3 matches over a literal seed, so that far distances need only a small stream.
        static List<LzToken> Grow(int seed, int target)
        {
            var r = new AgentRandom(seed); var t = Literals(r, 700); int position = 700;
            while (position < target) { int n = Math.Min(4096, target - position); if (n < 2) { t.Add(LzToken.Lit(7)); position++; continue; } int d = 577 + r.NextInt(100); n = Math.Min(n, 4096); t.Add(LzToken.Match(d, n)); position += n; }
            return t;
        }
        int[] distances = [1, 2, 63, 64, 65, 66, 575, 576, 577, 578, 4671, 4672, 4673, 4674, 8000, 18000];
        foreach (int d in distances)
        {
            var t = d <= 600 ? Around(d, Math.Max(d, 8) + 5, LzToken.Match(d, 17)) : Grow(d, d + 300);
            if (d > 600) { t.Add(LzToken.Match(d, 17)); t.AddRange(Literals(new AgentRandom(d + 1), 30)); }
            Vector($"C03-ok-distance-{d:D5}", $"Match at distance {d} (class {LzKit.ClassOf(d)})", t, LzKit.Model(t, 1 << 21).Written);
        }
        {
            var t = Grow(99, 1_053_247 + 50); t.Add(LzToken.Match(1_053_247, 2000)); t.Add(LzToken.Match(1_053_246, 31));
            Vector("C03-ok-distance-max", "The largest distance 1,053,247 (far value 0xFFFFE) and 1,053,246", t, LzKit.Model(t, 1 << 22).Written);
        }
        foreach (var (name, d, len) in new[] { ("class1", 3, 2), ("class2", 100, 2), ("class3", 700, 2), ("far", 5000, 3) })
        {
            var t = Grow(len + d, d + 200); t.Add(LzToken.Match(d, len)); t.AddRange(Literals(new AgentRandom(d), 20));
            Vector($"C03-ok-min-length-{name}", $"The shortest match of the {name} distance class (length {len})", t, LzKit.Model(t, 1 << 21).Written);
        }
        {
            var t = Grow(5, 9000);
            foreach (int len in new[] { 2, 3, 4, 5, 8, 9, 16, 17, 32, 33, 64, 65, 128, 129, 256, 257, 512, 513, 1024, 1025, 2048, 2049, 4095, 4096 }) { t.Add(LzToken.Match(1000, len)); t.Add(LzToken.Lit(len & 0xff | 1)); }
            Vector("C03-ok-length-boundaries", "Every run-prefix boundary k = 0…11 with length bias 1 (lengths 2 … 4,096)", t, LzKit.Model(t, 1 << 21).Written);
            t = Grow(6, 9000);
            foreach (int len in new[] { 3, 4, 5, 6, 9, 10, 4096, 4097 }) { t.Add(LzToken.Match(6000, len)); t.Add(LzToken.Lit(len & 0xff | 1)); }
            Vector("C03-ok-far-lengths", "Far-class lengths with bias 2 (3 … 4,097, k = 11)", t, LzKit.Model(t, 1 << 21).Written);
        }
        foreach (var (d, len) in new[] { (1, 4096), (2, 1001), (3, 17), (64, 4096), (577, 4096) })
        {
            var t = Around(d * 7 + len, Math.Max(d, 6) + 3, LzToken.Match(d, len), 10);
            Vector($"C03-ok-overlap-d{d}-len{len}", $"An overlapping copy: distance {d}, length {len} (copied byte by byte)", t, LzKit.Model(t, 1 << 21).Written);
        }
        for (int shift = 0; shift < 8; shift++)
        {
            // Literals are 9 bits: `shift` of them move the longest token (far match, k = 11, 47 bits) to every bit alignment.
            var t = Grow(40 + shift, 5200); for (int i = 0; i < shift; i++) t.Add(LzToken.Lit(11 + i)); t.Add(LzToken.Match(4900, 4097)); t.Add(LzToken.Lit(3));
            Vector($"C03-ok-alignment-{shift}", $"The longest token (47 bits) starting {shift} literals later (bit alignment)", t, LzKit.Model(t, 1 << 21).Written);
        }
        {
            var r = new AgentRandom(77); var t = Grow(77, 6000);
            LzToken Make(int cls) => cls switch { 0 => LzToken.Lit(1 + r.NextInt(249)), 1 => LzToken.Match(1 + r.NextInt(64), 2 + r.NextInt(30)), 2 => LzToken.Match(65 + r.NextInt(512), 2 + r.NextInt(200)),
                3 => LzToken.Match(577 + r.NextInt(4096), 2 + r.NextInt(600)), _ => LzToken.Match(4673 + r.NextInt(1000), 3 + r.NextInt(900)) };
            for (int a = 0; a < 5; a++) for (int b = 0; b < 5; b++) { t.Add(Make(a)); t.Add(Make(b)); }
            Vector("C03-ok-mixed-transitions", "Every transition between literals and the four match classes", t, LzKit.Model(t, 1 << 21).Written);
        }
        var small = Around(3, 60, LzToken.Match(20, 40), 28);
        int size = LzKit.Model(small, 1 << 20).Written;
        Vector("C03-ok-literals-only", "Literals only", Literals(new AgentRandom(1), 64), 64);
        Vector("C03-ok-no-end-marker-6ff", "No end marker, zero padding and six 0xFF bytes: decodes (image mode)", small, size, tail: LzTail.None, guard: 6);
        Vector("C03-no-end-marker-complete", "No end marker when a complete stream is required (region suffixes): refused", small, size, Cr, tail: LzTail.None, guard: 6, complete: true);
        Vector("C03-ok-guard-5ff", "No end marker and only five 0xFF bytes: CharacterRuntime decodes (Microsoft Agent 6.1 draws nothing)", small, size, Cr, tail: LzTail.None, guard: 5);
        Vector("C03-guard-4ff", "Four trailing 0xFF bytes: refused", small, size, Mixed, tail: LzTail.None, guard: 4);
        Vector("C03-header-byte-1", "First byte 1: refused", small, size, Native, header: 1);
        Vector("C03-garbage-after-end-marker", "Bits other than 1 after the end marker when a complete stream is required: refused", small, size, Cr, tail: LzTail.MarkerGarbage, complete: true);
        Vector("C03-ok-garbage-after-end-marker-image", "The same stream in image mode: decodes (bits after the output are not read)", small, size, Cr, tail: LzTail.MarkerGarbage);
        foreach (int k in new[] { 12, 13, 14 })
        {
            var t = Around(k, 30, LzToken.MatchK(1, (1 << k) + 1, k), 0);
            Vector($"C03-run-prefix-{k}", $"Run prefix k = {k}: refused (Microsoft Agent 6.1 stops decoding at the token)", t, 30 + (1 << k) + 1, Mixed);
        }
        Vector("C03-distance-before-start", "A back-reference before the start of the output: refused", Around(8, 50, LzToken.Match(60, 9), 5), 64, Mixed);
        Vector("C03-distance-before-start-far", "A far back-reference before the start of the output: refused", Around(9, 3000, LzToken.Match(5000, 9), 5), 3014, Mixed);
        Vector("C03-length-past-end", "A match longer than the room left: refused (no partial copy)", Around(10, 50, LzToken.Match(10, 51), 0), 100, Mixed);
        Vector("C03-early-end-marker", "The end marker before the output is complete: refused", small, size + 100, Mixed);
        {
            byte[] stream = LzKit.Build(small); Array.Resize(ref stream, stream.Length - 20);
            Vector("C03-truncated", "A stream cut 20 bytes short (no guard): refused", small, size, Mixed, stream: stream);
            Vector("C03-too-short", "A stream of seven bytes: refused", small, 1, Native, stream: [0, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF]);
        }
        Vector("C03-size-zero", "An output size of zero: nothing is read", small, 0, Cr);
        Vector("C03-size-zero-header-byte-1", "An output size of zero still checks the stream: first byte 1 is refused", small, 0, Cr, header: 1);
        Vector("C03-size-over-policy", "An output size above 16 MiB: refused by the decode policy", small, 16 * 1024 * 1024 + 1, Cr);
        Vector("C03-ok-complete-stream", "A complete stream (end marker, 1-padding, guard) when completeness is required", small, size, complete: true);
        // Natively verified vectors: streams as decoded by Microsoft Agent 6.1 x86 and x64.
        foreach (var v in LzGoldenVectors.All)
            Add("C03-golden-" + v.Name, "lz", GoldenTitles[v.Name], Native, rules,
                O(("stream", v.StreamBase64), ("size", v.Size), ("modelSha256", v.ModelWritten == v.Size && v.ModelError == null && !v.Name.StartsWith("bad") ? v.ExpectedSha256 : null)));
    }

    static readonly Dictionary<string, string> GoldenTitles = new()
    {
        ["bad-truncated"] = "Reject truncated compressed stream",
        ["k14-16385"] = "Reject a match with run prefix k = 14 (length 16,385)",
        ["mixed-transitions"] = "Decode literals and matches of every distance class in mixed order (output verified natively)",
    };

    // ---------------------------------------------------------------- C4, C5
    static void Images()
    {
        for (int i = 0; i < 7; i++)
            Add($"C04-baseline-image-{i}", "image", i switch { 0 => "Uncompressed 8 × 6", 1 => "LZ 6 × 5 with a region suffix (rows padded to 8 bytes)", 2 => "Image flag 0: undecodable",
                3 => "Uncompressed 5 × 3 (odd width, three padding bytes per row)", 4 => "LZ 4 × 2", 5 => "Uncompressed 4 × 3", _ => "LZ 24 × 20 full canvas" }, i == 2 ? Native : Fact, ["ACS §7"],
                O(("character", "baseline"), ("image", i)));
        var c = Parsed("baseline");
        long image0 = c.Images[0].Block.Offset, image4 = c.Images[4].Block.Offset;
        void Mutated(string id, string title, int image, string label, params Map[] mutations)
            => Add(id, "image", title, label, ["ACS §7", "ACS §10"], O(("character", "baseline"), ("image", image), ("mutations", mutations.Cast<object?>().ToList())));
        Mutated("C04-image-flag-2", "Image flag 2: undecodable (Microsoft Agent 6.1 draws nothing)", 0, Native, Set(image0, "02"));
        Mutated("C04-compression-flag-2", "Compression byte 2: undecodable", 0, Native, Set(image0 + 5, "02"));
        Mutated("C04-payload-exceeds-block", "A payload length beyond the image block", 0, Cr, U32(image0 + 6, 5000));
        Mutated("C04-uncompressed-length-mismatch", "Uncompressed scanlines shorter than the padded size", 0, Cr, U16(image0 + 3, 7));
        Mutated("C04-width-zero", "Width 0", 0, Cr, U16(image0 + 1, 0));
        Mutated("C04-dimension-over-policy", "Width 2,049 (decode policy: 2,048)", 4, Cr, U16(image4 + 1, 2049));
        Mutated("C04-lz-corrupt", "A corrupt LZ payload (header byte 1)", 4, Mixed, Set(image4 + 10, "01"));
        // The image's index entry is shortened by three bytes: the region suffix no longer holds what its envelope declares.
        Mutated("C04-region-envelope-truncated", "A region suffix shorter than its envelope declares", 1, Cr, U32(c.Sections[2].Offset + 4 + 12 + 4, c.Images[1].Block.Size - 3));
        // The region stream itself is never expanded: only its envelope is checked.
        Mutated("C04-region-stream-corrupt-ignored", "A corrupt region stream (first byte 1) is not an error: regions are not used", 1, Cr,
            Set(c.Images[1].Block.Offset + 10 + System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(characters["baseline"].AsSpan((int)c.Images[1].Block.Offset + 6)) + 8, "01"));
        Add("C04-image-index-out-of-range", "image", "An image index beyond the image count", Cr, ["ACS §10"], O(("character", "baseline"), ("image", 7)));
        Add("C04-acs15-image", "image", "ACS 1.5: a full-frame image (uncompressed inside its LZ stream)", Cr, ["ACS15 §6"], O(("character", "acs15-fixture131"), ("image", 0)));
        Add("C04-acs15-mouth-image", "image", "ACS 1.5: an inline mouth bitmap", Cr, ["ACS15 §6"], O(("character", "acs15-fixture131"), ("image", 3)));

        Add("C05-key-color-duplicate-is-opaque", "image", "A palette entry with the key color's RGB is opaque (only the key index is transparent)", Native, ["ACS §6", "RT §8"],
            O(("character", "baseline"), ("image", 3)));
        Add("C05-reserved-palette-byte", "image", "The reserved high byte of a palette word is not alpha", Fact, ["ACS §6"], O(("character", "behavior"), ("image", FixtureCharacters.ReservedImage)));
        Add("C05-index-outside-palette", "image", "A pixel index outside the palette: the image is undecodable", Cr, ["ACS §6", "ACS §10"], O(("character", "behavior"), ("image", FixtureCharacters.BadImage)));
        Add("C05-nonzero-key-index", "image", "Key index 3: index 0 is an ordinary color", Fact, ["ACS §6"], O(("character", "meta"), ("image", 0)));
        Add("C05-acs15-key-index-7", "image", "ACS 1.5 with key index 7 and a 256-entry palette", Cr, ["ACS15 §6"], O(("character", "acs15-fixture131"), ("image", 1)));
        Add("C05-solid-opaque", "image", "A solid image: every pixel opaque", Fact, ["ACS §6"], O(("character", "behavior"), ("image", FixtureCharacters.R)));
    }

    // ---------------------------------------------------------------- C6
    static void Composition()
    {
        void F(string id, string title, string name, string animation, int frame, string label = Native)
            => Add(id, "frame", title, label, ["RT §8"], O(("character", name), ("animation", animation), ("frame", frame)));
        F("C06-layers-three", "Three overlapping layers: layer 0 is in front", "baseline", "Layers", 0);
        F("C06-layers-none", "A frame without layers composes to a transparent canvas", "baseline", "Layers", 1, Cr);
        F("C06-layers-clipped", "Layers partly outside the canvas are clipped (negative and overflowing offsets)", "baseline", "Layers", 2, Fact);
        F("C06-undecodable-middle", "An undecodable image between two layers: it and the layers in front of it are not drawn", "baseline", "Layers", 3, Cr);
        F("C06-zero-duration-frame", "A zero-duration frame composes like any frame", "baseline", "Layers", 4, Fact);
        F("C06-behavior-undecodable-palette", "A layer whose pixels are outside the palette stops the drawing of the layers in front", "behavior", "Compose", 0, Cr);
        F("C06-behavior-reserved-palette", "A color with a reserved palette byte is opaque", "behavior", "Compose", 1, Fact);
        F("C06-behavior-clipped", "Negative offsets and offsets past the canvas edge", "behavior", "Compose", 2, Fact);
        F("C06-meta-key-3", "Key index 3 with a compressed image and a region suffix (regions are not used for drawing)", "meta", "RestPose", 0);
        F("C06-acs15-frame", "ACS 1.5: one image per frame", "acs15-fixture131", "Show", 1, Cr);
        F("C06-acs15-blank-frame", "ACS 1.5: a frame without an image", "acs15-fixture131", "Wave", 1, Cr);
        // image-limit and unsupported-region are not "undecodable image" codes: the frame cannot be composed at all.
        long entry1 = Parsed("baseline").Sections[2].Offset + 4 + 12 + 4;
        Add("C06-layer-region-envelope-error", "frame", "A layer whose image has a bad region envelope: the frame is not composed (unsupported-region is not an undecodable-image code)", Cr, ["RT §8", "ACS §7"],
            O(("character", "baseline"), ("animation", "Layers"), ("frame", 0), ("mutations", L(U32(entry1, Parsed("baseline").Images[1].Block.Size - 3)))));
        Add("C06-layer-dimension-over-policy", "frame", "A layer whose image is wider than 2,048 pixels: the frame is not composed (image-limit)", Cr, ["RT §8", "ACS §7"],
            O(("character", "baseline"), ("animation", "Layers"), ("frame", 0), ("mutations", L(U16(Parsed("baseline").Images[1].Block.Offset + 1, 2049)))));
        F("C06-frame-index-out-of-range", "A frame index beyond the animation", "baseline", "Layers", 6, Cr);
        F("C06-animation-missing", "An animation the character does not have", "baseline", "Nothing", 0, Cr);
        F("C06-animation-name-case", "Animation names match without regard to case", "baseline", "LAYERS", 0, Fact);
    }

    // ---------------------------------------------------------------- C7
    static void Mouths()
    {
        void M(string id, string title, string name, string animation, int frame, int shape, string label = Native)
            => Add(id, "mouth", title, label, ["ACS §5", "RT §8"], O(("character", name), ("animation", animation), ("frame", frame), ("shape", shape)));
        for (int s = 0; s < 7; s++) M($"C07-overlay-shape-{s}", $"Mouth shape {s} drawn last, in front of every layer", "baseline", "Rest", 0, s);
        M("C07-replace-body", "Replace Body: layer 0 is omitted, the overlay is drawn last", "baseline", "Rest", 1, 0);
        M("C07-overlay-undecodable-image", "An overlay whose image is undecodable: the frame is drawn without it", "baseline", "Rest", 1, 2, Cr);
        M("C07-shape-duplicate", "Two records of one shape: not drawn", "baseline", "Rest", 2, 0, Cr);
        M("C07-image-index-high-word", "Bytes +4/+5 belong to the 32-bit image index: an index beyond the image count is not drawn", "baseline", "Rest", 2, 1);
        M("C07-image-index-high-byte", "Byte +5 set: the image index is out of range", "baseline", "Rest", 2, 3);
        M("C07-replace-flag-2", "Replace byte 2: not drawn", "baseline", "Rest", 2, 4, Cr);
        M("C07-shape-missing", "No record of the shape", "baseline", "Rest", 2, 6, Cr);
        M("C07-no-layers", "A frame without image layers has no mouth", "baseline", "Rest", 3, 0, Cr);
        M("C07-shape-undefined", "Shape 7 does not exist", "baseline", "Rest", 0, 7, Cr);
        M("C07-image-out-of-range", "A record whose image index is not below the image count is not drawn", "behavior", "Mouthy", 1, 0);
        M("C07-replace-in-range", "Replace Body on a single-layer frame leaves only the overlay", "behavior", "Mouthy", 1, 2);
        M("C07-too-many-records", "Eight records on one frame: no mouth is drawn", "behavior", "Mouthy", 2, 0, Cr);
        M("C07-acs15-inline-mouth", "ACS 1.5: an inline mouth bitmap as overlay", "acs15-fixture131", "Speak", 0, 3, Cr);
        M("C07-acs15-empty-mouth", "ACS 1.5: an empty mouth record", "acs15-fixture131", "Speak", 1, 6, Cr);
    }

    // ---------------------------------------------------------------- C8
    static void Audio()
    {
        string[] rules = ["ACS §9"];
        Add("C08-pcm8-mono", "audio", "8-bit PCM is widened to 16 bits as (sample - 128) × 256", Fact, rules, O(("character", "baseline"), ("sound", 0)));
        Add("C08-ms-adpcm", "audio", "Microsoft ADPCM (format tag 2), mono", Native, rules, O(("character", "baseline"), ("sound", 1)));
        Add("C08-ima-adpcm", "audio", "IMA ADPCM (format tag 0x11), mono", Native, rules, O(("character", "baseline"), ("sound", 2)));
        Add("C08-runtime-pcm8", "audio", "8-bit PCM silence of 250 ms (value 0x80)", Fact, rules, O(("character", "runtime"), ("sound", 0)));
        Add("C08-sound-index-out-of-range", "audio", "A sound index beyond the sound count", Cr, ["ACS §10"], O(("character", "baseline"), ("sound", 3)));
        Add("C08-acs15-sound", "audio", "ACS 1.5: a sound stored inside an animation stream", Cr, ["ACS15 §6"], O(("character", "acs15-fixture131"), ("sound", 0)));
        var r = new AgentRandom(8);
        short[] stereo = Enumerable.Range(0, 400).Select(i => (short)(r.NextInt(60001) - 30000)).ToArray();
        void W(string id, string title, byte[] wave, string label = Fact) => Add(id, "audio", title, label, rules, O(("wave", B64(wave))));
        W("C08-pcm16-stereo", "16-bit stereo PCM is used as stored", Wave(1, 2, 22050, 16, stereo.SelectMany(BitConverter.GetBytes).ToArray()));
        W("C08-mu-law", "G.711 µ-law (format tag 7): every code 0–255", Wave(7, 1, 8000, 8, Enumerable.Range(0, 256).Select(i => (byte)i).ToArray()), Cr);
        W("C08-a-law", "G.711 A-law (format tag 6): every code 0–255", Wave(6, 1, 8000, 8, Enumerable.Range(0, 256).Select(i => (byte)i).ToArray()), Cr);
        float[] floats = [0f, 0.5f, -0.5f, 1f, -1f, 1.5f, -1.5f, 0.25f, 1e-5f, -3.0518e-5f, 0.999985f, 0.99999f];
        W("C08-float32", "IEEE float 32-bit (format tag 3): scaling, rounding and clipping to 16 bits", Wave(3, 1, 11025, 32, floats.SelectMany(BitConverter.GetBytes).ToArray()), Cr);
        W("C08-pcm-odd-chunk", "A data chunk of odd length is followed by a padding byte", Wave(1, 1, 8000, 8, Enumerable.Range(0, 33).Select(i => (byte)(i * 7)).ToArray()));
        W("C08-fact-chunk-and-unknown-chunk", "Unknown chunks are skipped", Wave(1, 1, 8000, 8, [1, 2, 3, 4, 250, 251], extra: true));
        W("C08-not-riff", "Bytes that are not a RIFF/WAVE file", Encoding.ASCII.GetBytes("RIFX....WAVEfmt "), Cr);
        W("C08-truncated-riff", "A RIFF size larger than the data", Wave(1, 1, 8000, 8, new byte[64])[..60], Cr);
        W("C08-codec-unsupported", "An unsupported codec (format tag 0x22)", Wave(0x22, 1, 8000, 8, new byte[64]), Cr);
        W("C08-pcm-24-bit", "24-bit PCM is not supported", Wave(1, 1, 8000, 24, new byte[60]), Cr);
        W("C08-pcm16-partial-last-frame", "16-bit PCM whose data length is not a multiple of the frame size", Wave(1, 1, 8000, 16, new byte[7]), Cr);
        W("C08-float32-partial-last-frame", "IEEE float with a partial last frame: the partial frame is dropped", Wave(3, 1, 11025, 32, BitConverter.GetBytes(0.5f).Concat(new byte[] { 1, 2 }).ToArray()), Cr);
        W("C08-pcm-block-align-wrong", "PCM whose block align is not channels × bytes per sample", Wave(1, 2, 8000, 16, new byte[8]).With(32, 2), Cr);
        W("C08-no-format-chunk", "A WAVE file without a format chunk", "RIFF"u8.ToArray().Concat(new byte[4]).Concat("WAVEdata"u8.ToArray()).Concat(new byte[] { 4, 0, 0, 0, 1, 2, 3, 4 }).ToArray().Fix(), Cr);
        W("C08-codec-extensible", "WAVE_FORMAT_EXTENSIBLE (0xFFFE) is not decoded", Wave(0xFFFE, 1, 8000, 16, new byte[8]), Cr);
        short[] standard = [256, 0, 512, -256, 0, 0, 192, 64, 240, 0, 460, -208, 392, -232];
        byte[] msBlock = [1, 16, 0, 100, 0, 50, 0, 0x1F];
        W("C08-ms-adpcm-partial-block", "Microsoft ADPCM: a trailing partial block decodes the samples its bytes contain (here its two header samples)", Adpcm(2, 8, 4, standard, [.. msBlock, 0, 16, 0, 7, 0, 9, 0]), Native);
        W("C08-ms-adpcm-nonstandard-coefficients", "Microsoft ADPCM with other predictor coefficients is not decoded", Adpcm(2, 8, 4, [.. standard[..12], 300, -200], msBlock), Cr);
        W("C08-ima-adpcm-partial-block", "IMA ADPCM: a trailing partial block is ignored", Adpcm(0x11, 8, 9, null, [0, 0, 0, 0, 0x07, 0x10, 0x32, 0x54, 5, 0, 3, 0, 1]), Native);
        W("C08-pcm-no-data", "A WAVE file without a data chunk", Wave(1, 1, 8000, 8, [])[..36].Concat(new byte[0]).ToArray().Fix(), Cr);
    }
    static byte[] With(this byte[] bytes, int offset, byte value) { bytes[offset] = value; return bytes; }
    /// <summary>A mono 8 kHz ADPCM file: Microsoft (tag 2, with a coefficient table) or IMA (tag 0x11).</summary>
    static byte[] Adpcm(int tag, int align, int samplesPerBlock, short[]? coefficients, byte[] data)
    {
        using var s = new MemoryStream(); using var w = new BinaryWriter(s);
        int extra = coefficients == null ? 2 : 4 + coefficients.Length * 2;
        w.Write("RIFF"u8); w.Write(0); w.Write("WAVEfmt "u8); w.Write(18 + extra);
        w.Write((ushort)tag); w.Write((ushort)1); w.Write(8000); w.Write(4000); w.Write((ushort)align); w.Write((ushort)4); w.Write((ushort)extra); w.Write((ushort)samplesPerBlock);
        if (coefficients != null) { w.Write((ushort)(coefficients.Length / 2)); foreach (short c in coefficients) w.Write(c); }
        w.Write("data"u8); w.Write(data.Length); w.Write(data); if ((data.Length & 1) != 0) w.Write((byte)0);
        return s.ToArray().Fix();
    }
    static byte[] Fix(this byte[] riff) { BitConverter.TryWriteBytes(riff.AsSpan(4), (uint)(riff.Length - 8)); return riff; }
    /// <summary>A RIFF/WAVE file with a 16-byte format chunk (18 with a zero extension size for non-PCM tags) and a data chunk.</summary>
    static byte[] Wave(int tag, int channels, int rate, int bits, byte[] data, bool extra = false)
    {
        using var s = new MemoryStream(); using var w = new BinaryWriter(s);
        int align = channels * (bits / 8);
        w.Write("RIFF"u8); w.Write(0); w.Write("WAVEfmt "u8); w.Write(tag == 1 ? 16 : 18);
        w.Write((ushort)tag); w.Write((ushort)channels); w.Write(rate); w.Write(rate * align); w.Write((ushort)align); w.Write((ushort)bits);
        if (tag != 1) w.Write((ushort)0);
        if (extra) { w.Write("LIST"u8); w.Write(5); w.Write(new byte[] { 1, 2, 3, 4, 5, 0 }); }
        w.Write("data"u8); w.Write(data.Length); w.Write(data); if ((data.Length & 1) != 0) w.Write((byte)0);
        return s.ToArray().Fix();
    }
}
