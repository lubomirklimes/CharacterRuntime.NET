using static CharacterRuntime.Conformance.Canonical;
using Map = System.Collections.Generic.SortedDictionary<string, object?>;

namespace CharacterRuntime.Conformance.Fixtures.Pack;

public static partial class PackSuite
{
    // ================================================================== P04 integrity and invalid entries (§10.2, §11, C-9)
    static void Integrity()
    {
        Damaged();
        string[] rules = ["CP §10.2", "CP §11.1", "CP §17 C-9"];
        var fine = (R("resource", "fine"), (object?)Got("fine", null, "text/plain", DamagedFine));
        Read("P04-sha256-mismatch", "An entry whose SHA-256 differs from the manifest (integrity); the next entry still reads", rules, "pack-damaged",
            [(R("resource", "hash"), Error("integrity")), fine]);
        Read("P04-crc32-mismatch", "An entry whose CRC-32 (both records) differs from its data (decompression)", rules, "pack-damaged",
            [(R("resource", "crc"), Error("decompression")), fine]);
        Read("P04-content-check-on-read", "Every read runs the content check of the declared type: text declared as image/png", ["CP §8", "CP §10.2"], "pack-damaged",
            [(R("resource", "notpng"), Error("content-type-mismatch")), fine]);
        Read("P04-character-invalid", "A character the ACS reader rejects (duplicate states) is unavailable alone", ["CP §7", "CP §10.2", "CP §12"], "pack-damaged",
            [(R("character", "broken"), Error("character-invalid")), (R("character", "guide"), Got("guide", null, "acs2", Char("state-case"))), fine]);
        Read("P04-character-guid-mismatch", "A character whose ACS GUID differs from the manifest guid", ["CP §5.3", "CP §12"], "pack-damaged",
            [(R("character", "impostor"), Error("character-mismatch")), fine]);
        Read("P04-repeated-reads-verify-again", "Reading a damaged entry twice fails twice; good entries read before and after", rules, "pack-damaged",
            [fine, (R("resource", "hash"), Error("integrity")), (R("resource", "hash"), Error("integrity")), fine]);
        Open("P04-open-does-not-read-entries", "Opening a package with damaged entries succeeds: open reads only the manifest", ["CP §12", "CP §10.2"], "pack-damaged",
            Opened(damagedManifest));
        Validate("P04-validate-structure-damaged", "structure validation reads no entry: the damaged package is valid at that level", ["CP §12.1"],
            "pack-damaged", "structure", NoChecker, "valid", []);
        Map[] damaged =
        [
            E("decompression", "docs/truncated.txt"), E("decompression", "docs/trailing.txt"), E("decompression", "docs/bomb.txt"),
            E("decompression", "docs/malformed.txt"), E("decompression", "docs/badstored.txt"), E("decompression", "docs/short.txt"),
            E("decompression", "docs/crc.txt"), E("integrity", "docs/hash.txt"), E("content-type-mismatch", "images/notpng.png"),
            E("character-invalid", "characters/broken.acs"), E("character-mismatch", "characters/impostor.acs"),
        ];
        Validate("P04-validate-content-damaged", "content validation reports every invalid entry once, at its path", ["CP §10.2", "CP §12.1", "CP §15"],
            "pack-damaged", "content", Checker10, "invalid", damaged);
        Validate("P04-validate-deep-damaged", "deep validation reports the same entries (an entry that fails its read is not checked further)", ["CP §12.1"],
            "pack-damaged", "deep", Checker10, "invalid", damaged);
        Validate("P04-validate-open-failure", "Validation of an archive that cannot be opened reports the open failure", ["CP §12.1", "CP §15"],
            "pack-small", "structure", NoChecker, "invalid", [E("archive-structure", "")], mutations: [Append("00")]);
        Validate("P04-validate-manifest-failure", "A manifest error is reported with the JSON pointer of the member", ["CP §10.3", "CP §15"],
            "pack-character-id-pattern", "structure", NoChecker, "invalid", [E("manifest-invalid", "/characters/0/id")]);
    }

    // ================================================================== P05 validation levels and the script checker (§12)
    static JObj ChecksManifest()
    {
        var m = Manifest("org.example.checks", "Checks", Items(Character("guide", "characters/guide.acs", Char("state-case"), GuideGuid)),
            scripts: ChecksScripts.Select(s => (object?)s.Item).ToList(), languages: Items("en", "cs"));
        return m;
    }
    static readonly (JObj Item, byte[] Data)[] ChecksScripts = BuildChecks();
    static (JObj, byte[])[] BuildChecks()
    {
        (JObj, byte[]) S(string id, string? language, string path, string text, params string[] entries) { var d = Text(text); return (Script(id, language, path, d, entries), d); }
        return
        [
            S("entries", null, "scripts/entries.charscript", "Version 1.0\n\nPublic Sub Main()\nEnd Sub\n", "Main", "Lesson"),
            S("version", null, "scripts/version.charscript", "Version 0.9\n\nPublic Sub Main()\nEnd Sub\n", "Main"),
            S("reference", null, "scripts/reference.charscript",
                "Version 1.0\nDim Ghost As Character\n\nPublic Sub Main()\n    Set Ghost = LoadCharacter(\"ghost\")\n    Ghost.Show\nEnd Sub\n", "Main"),
            S("resource", null, "scripts/resource.charscript",
                "Version 1.0\n\nPublic Sub Main()\n    Dim Words As String\n    Words = LoadResString(\"nothing\")\n    If Len(Words) > 0 Then Exit Sub\nEnd Sub\n", "Main"),
            S("static", null, "scripts/static.charscript",
                "Version 1.0\n\nPublic Sub Main()\n    Dim Count As Long\n    Count = \"three\"\n    Count = Count + 1\nEnd Sub\n", "Main"),
            S("requirements", null, "scripts/requirements.charscript",
                "Version 1.0\nDim Helper As Character\n\nPublic Sub Main()\n    Set Helper = HostCharacter(\"helper\")\n    Helper.Show\nEnd Sub\n", "Main"),
            S("variant", "en", "scripts/en/variant.charscript", "Version 1.0\n\nPublic Sub Main(ByVal Topic As String)\n    If Len(Topic) > 3 Then Exit Sub\nEnd Sub\n", "Main"),
            S("variant", "cs", "scripts/cs/variant.charscript", "Version 1.0\n\nPublic Sub Main()\nEnd Sub\n", "Main"),
            S("lower", null, "scripts/lower.charscript", "Version 1.0\n\nPublic Sub Main()\nEnd Sub\n\nPublic Sub Lesson()\nEnd Sub\n", "main", "LESSON"),
            S("parse", null, "scripts/parse.charscript", "Version 1.0\n\nPublic Sub Main()\n    Dim X As Long\n    X = 1 +\n    X = X + 1\nEnd Sub\n", "Main"),
        ];
    }

    static readonly string CodeEditorInterface = "CodeEditor";
    static List<object?> Interfaces()
    {
        var highlight = Obj(("name", "HighlightLine"), ("kind", "sub"), ("parameters", Items(Obj(("name", "Line"), ("type", "Long")))));
        var count = Obj(("name", "LineCount"), ("kind", "function"), ("parameters", Items()), ("returns", "Long"));
        var finished = Obj(("name", "RunFinished"), ("parameters", Items(Obj(("name", "Success"), ("type", "Boolean")))));
        return Items(Obj(("interface", CodeEditorInterface), ("members", Items(highlight, count)), ("events", Items(finished))));
    }

    static void Levels()
    {
        string[] levels = ["CP §12.1"], bridge = ["CP §12.1", "CP §12.2"];
        string[] basicScripts = ["scripts/cs/intro.charscript", "scripts/en/intro.charscript"];
        Map[] unchecked2 = basicScripts.Select(p => W("script-unchecked", p)).ToArray();
        Validate("P05-basic-structure", "structure level: the basic package is valid without a script checker", levels, "pack-basic", "structure", NoChecker, "valid", []);
        Validate("P05-basic-structure-with-checker", "structure level with a checker: scripts are not part of the level", levels, "pack-basic", "structure", Checker10, "valid", []);
        Validate("P05-basic-content", "content level with a CharacterScript 1.0 checker", bridge, "pack-basic", "content", Checker10, "valid", []);
        Validate("P05-basic-content-no-checker", "content level without a checker: every script is unchecked, the result is at best valid-unchecked", bridge,
            "pack-basic", "content", NoChecker, "valid-unchecked", unchecked2);
        Validate("P05-basic-content-older-checker", "a checker whose supportedVersion (0.9) is lower than requires.characterScript (1.0)", bridge,
            "pack-basic", "content", Obj(("supportedVersion", "0.9")), "valid-unchecked", unchecked2);
        Validate("P05-basic-content-newer-checker", "a checker supporting 1.5 checks 1.0 scripts", bridge, "pack-basic", "content", Obj(("supportedVersion", "1.5")), "valid", []);
        Validate("P05-basic-deep", "deep level: characters decoded, scripts validated against the package (both language variants), MP3 estimate", bridge,
            "pack-basic", "deep", Checker10, "valid", []);
        Validate("P05-basic-deep-no-checker", "deep level without a checker", bridge, "pack-basic", "deep", NoChecker, "valid-unchecked", unchecked2);

        var checks = ChecksManifest();
        var entries = new List<ZipEntry> { ManifestEntry(checks), Z("characters/guide.acs", Char("state-case"), 8) };
        entries.AddRange(ChecksScripts.Select(s => Z((string)s.Item["path"]!, s.Data, 8)));
        Archive("pack-checks", ZipWriter.Write(entries).Bytes);
        Validate("P05-checks-structure", "structure level does not look into scripts", levels, "pack-checks", "structure", Checker10, "valid", []);
        Validate("P05-checks-content", "content level: script-entries (a declared entry missing, case-insensitive comparison), a script the parser refuses with unsupported-version (Version 0.9) is script-invalid (decision I.9), parse errors",
            ["CP §5.2", "CP §5.4", "CP §12.1", "CP §12.2", "decision I.9"], "pack-checks", "content", Checker10, "invalid",
            [E("script-entries", "scripts/entries.charscript"), Invalid("scripts/version.charscript", "unsupported-version"), Invalid("scripts/parse.charscript", "unexpected-token")]);
        Validate("P05-checks-content-no-checker", "content level without a checker: nothing about scripts can be decided", bridge, "pack-checks", "content", NoChecker,
            "valid-unchecked", ChecksScripts.Select(s => W("script-unchecked", (string)s.Item["path"]!)).ToArray());
        Validate("P05-checks-deep", "deep level adds script-reference (character, resource), script-invalid (static), script-requirements and script-variant-mismatch",
            ["CP §5.4", "CP §6.3", "CP §12.1", "CP §12.2"], "pack-checks", "deep", Checker10, "invalid",
            [E("script-entries", "scripts/entries.charscript"), Invalid("scripts/version.charscript", "unsupported-version"), Invalid("scripts/parse.charscript", "unexpected-token"),
             E("script-reference", "scripts/reference.charscript"), E("script-reference", "scripts/resource.charscript"), Invalid("scripts/static.charscript", "type-mismatch"),
             E("script-requirements", "scripts/requirements.charscript"), W("script-variant-mismatch", "scripts/cs/variant.charscript")]);

        // host requirements and interfaces
        string main = "Version 1.0\nDim Editor As CodeEditor\n\nPublic Sub Main()\n    Set Editor = HostObject(\"editor\")\n    Editor.HighlightLine 3\nEnd Sub\n";
        string wrong = "Version 1.0\nDim Editor As CodeEditor\n\nPublic Sub Main()\n    Set Editor = HostObject(\"editor\")\n    Editor.Underline 3\nEnd Sub\n";
        string both = "Version 1.0\nDim Helper As Character\nDim Editor As CodeEditor\n\nPublic Sub Main()\n    Set Helper = HostCharacter(\"helper\")\n" +
            "    Set Editor = HostObject(\"editor\")\n    If Editor.LineCount() > 3 Then Helper.Show\nEnd Sub\n";
        JObj Host(string id, string path, string text, bool characters) {
            var s = Script(id, null, path, Text(text), "Main");
            if (characters) s.Add("hostCharacters", Items("helper"));
            s.Add("hostObjects", Items(new JObj().Add("name", "editor").Add("interface", "codeeditor")));
            return s; }
        var host = Manifest("org.example.host", "Host", Items(Character("guide", "characters/guide.acs", Char("state-case"))),
            scripts: Items(Host("main", "scripts/main.charscript", main, false), Host("wrong", "scripts/wrong.charscript", wrong, false), Host("both", "scripts/both.charscript", both, true)));
        Variant("pack-host", host, new() { ["characters/guide.acs"] = Char("state-case"), ["scripts/main.charscript"] = Text(main),
            ["scripts/wrong.charscript"] = Text(wrong), ["scripts/both.charscript"] = Text(both) });
        Validate("P05-host-interfaces-not-supplied", "Without interface descriptions host members are unchecked (unchecked-member): valid-unchecked; interface names compare ignoring case",
            ["CP §5.4", "CP §12.1", "CS §10.2"], "pack-host", "deep", Checker10, "valid-unchecked",
            [W("unchecked-member", "scripts/both.charscript"), W("unchecked-member", "scripts/main.charscript"), W("unchecked-member", "scripts/wrong.charscript")]);
        Validate("P05-host-interfaces-supplied", "With the interface description the members are checked: an unknown member is script-invalid",
            ["CP §12.1", "CP §12.2", "CS §10.2"], "pack-host", "deep", Checker10, "invalid", [Invalid("scripts/wrong.charscript", "unknown-member")], Interfaces());
        var hostMissing = host.Clone(); hostMissing["scripts"] = Items(Script("both", null, "scripts/both.charscript", Text(both), "Main")
            .Add("hostObjects", Items(new JObj().Add("name", "editor").Add("interface", "CodeEditor"))));
        Variant("pack-host-undeclared-character", hostMissing, new() { ["characters/guide.acs"] = Char("state-case"), ["scripts/both.charscript"] = Text(both) });
        Validate("P05-host-requirements-incomplete", "A script that uses HostCharacter(\"helper\") without declaring it", ["CP §5.4", "CP §12.1"],
            "pack-host-undeclared-character", "deep", Checker10, "invalid", [E("script-requirements", "scripts/both.charscript")], Interfaces());
        var hostExtra = host.Clone(); hostExtra["scripts"] = Items(Script("main", null, "scripts/main.charscript", Text(main), "Main")
            .Add("hostCharacters", Items("helper")).Add("hostObjects", Items(new JObj().Add("name", "editor").Add("interface", "CodeEditor"))));
        Variant("pack-host-extra-character", hostExtra, new() { ["characters/guide.acs"] = Char("state-case"), ["scripts/main.charscript"] = Text(main) });
        Validate("P05-host-requirements-extra", "A declared HostCharacter the script does not use (the declaration must be complete and exact)", ["CP §5.4", "CP §12.1"],
            "pack-host-extra-character", "deep", Checker10, "invalid", [E("script-requirements", "scripts/main.charscript")], Interfaces());
        Validate("P05-host-requirements-content-level", "Host requirements are checked at the deep level only", ["CP §5.4", "CP §12.1"],
            "pack-host-extra-character", "content", Checker10, "valid", []);
    }

    // ================================================================== P06 content and MP3 (§8, §8.1)
    static void Content()
    {
        string[] content = ["CP §8", "CP §10.2"], mp3 = ["CP §8", "CP §8.1"];
        byte[] Mp3(int version, int bitrate, int rate, int frames, int layer = 1) { var o = new MemoryStream();
            for (int i = 0; i < frames; i++) { o.Write(PackMedia.Mp3Header(version, bitrate, rate, false, layer)); o.Write(new byte[32]); } return o.ToArray(); }
        byte[] wav = PackMedia.Wave(100), wavRifx = [.. "RIFX"u8, .. wav[4..]], wavAvi = [.. wav[..8], .. "AVI "u8, .. wav[12..]];
        byte[] padded = PackMedia.Mp3Frames(4, 1, 9, 0, i => i % 2 == 1);
        var media = new (string Id, string Type, byte[] Data, int? Duration, string? Content, string? Deep)[]
        {
            ("png-ok", "image/png", PackMedia.Png(), null, null, null),
            ("png-bad", "image/png", Text("GIF89a not a png"), null, "content-type-mismatch", null),
            ("png-short", "image/png", PackMedia.Png()[..7], null, "content-type-mismatch", null),
            ("jpeg-ok", "image/jpeg", PackMedia.Jpeg(), null, null, null),
            ("jpeg-bad", "image/jpeg", [0xFF, 0xD8, 0x00, 0xE0, 0x00, 0x10], null, "content-type-mismatch", null),
            ("wav-ok", "audio/wav", wav, null, null, null),
            ("wav-rifx", "audio/wav", wavRifx, null, "content-type-mismatch", null),
            ("wav-not-wave", "audio/wav", wavAvi, null, "content-type-mismatch", null),
            ("mp3-mpeg1", "audio/mpeg", Mp3Mpeg1(3), 108, null, null),
            ("mp3-mpeg2-id3v2", "audio/mpeg", [.. PackMedia.Id3v2("Title"), .. Mp3Mpeg2(5)], 180, null, null),
            ("mp3-id3v1", "audio/mpeg", [.. Mp3Mpeg2(5), .. PackMedia.Id3v1("Title")], 180, null, null),
            ("mp3-padding", "audio/mpeg", padded, 104, null, null),
            ("mp3-garbage-first", "audio/mpeg", [.. Text("XYZ"), .. Mp3Mpeg2(3)], 108, "content-type-mismatch", null),
            ("mp3-no-second-header", "audio/mpeg", [.. Mp3Mpeg2(1), .. new byte[36]], 72, "content-type-mismatch", null),
            ("mp3-mpeg25", "audio/mpeg", Mp3(25, 1, 2, 3), 216, "content-type-mismatch", null),
            ("mp3-layer2", "audio/mpeg", Mp3(2, 1, 2, 3, layer: 2), 108, "content-type-mismatch", null),
            ("mp3-free-format", "audio/mpeg", Mp3(2, 0, 2, 3), 108, "content-type-mismatch", null),
            ("mp3-bitrate-15", "audio/mpeg", Mp3(2, 15, 2, 3), 108, "content-type-mismatch", null),
            ("mp3-rate-reserved", "audio/mpeg", Mp3(2, 1, 3, 3), 108, "content-type-mismatch", null),
            ("mp3-two-id3v2", "audio/mpeg", [.. PackMedia.Id3v2("A"), .. PackMedia.Id3v2("B"), .. Mp3Mpeg2(3)], 108, "content-type-mismatch", null),
            ("mp3-trailing-garbage", "audio/mpeg", [.. Mp3Mpeg2(3), .. Enumerable.Repeat((byte)0x55, 10)], 108, null, "content-type-mismatch"),
            ("text-ok", "text/plain", Text("Příliš žluťoučký kůň úpěl ďábelské ódy. 😀\n"), null, null, null),
            ("text-invalid-sequence", "text/plain", [0x41, 0xC3, 0x28, 0x42], null, "content-type-mismatch", null),
            ("text-surrogate", "text/plain", [0x41, 0xED, 0xA0, 0x80], null, "content-type-mismatch", null),
            ("text-overlong", "text/plain", [0x41, 0xC0, 0xAF], null, "content-type-mismatch", null),
            ("markdown-ok", "text/markdown", Text("# Title\n\n*text*\n"), null, null, null),
            ("markdown-bad", "text/markdown", [0x23, 0x20, 0xFF], null, "content-type-mismatch", null),
            ("json-ok", "application/json", Text("{\"a\": [1, 2.5, \"x\", null, true]}"), null, null, null),
            ("json-scalar", "application/json", Text("42"), null, null, null),
            ("json-missing-value", "application/json", Text("{\"a\": }"), null, "content-type-mismatch", null),
            ("json-trailing-comma", "application/json", Text("[1,]"), null, "content-type-mismatch", null),
            ("json-bad-utf8", "application/json", [0x5B, 0x22, 0xC3, 0x28, 0x22, 0x5D], null, "content-type-mismatch", null),
        };
        var m = Manifest("org.example.media", "Media", Items(Character("guide", "characters/guide.acs", Char("state-case"))),
            resources: media.Select(x => (object?)Resource(x.Id, null, x.Type, MediaPath(x.Id, x.Type), x.Data, x.Duration)).ToList());
        var data = new Dictionary<string, byte[]> { ["characters/guide.acs"] = Char("state-case") };
        foreach (var x in media) data[MediaPath(x.Id, x.Type)] = x.Data;
        Variant("pack-media", m, data);
        Read("P06-read-content-checks", "The content check of every media type on read (§8)", content, "pack-media",
            media.Select(x => (R("resource", x.Id), x.Content == null ? (object?)Got(x.Id, null, x.Type, x.Data) : Error(x.Content))).ToArray());
        Validate("P06-validate-content", "content level: the content check of every entry", content, "pack-media", "content", Checker10, "invalid",
            media.Where(x => x.Content != null).Select(x => E(x.Content!, MediaPath(x.Id, x.Type))).ToArray());
        Validate("P06-validate-deep", "deep level: the MP3 frame walk must end exactly at the end of the entry (an ID3v1 tag skipped)", mp3, "pack-media", "deep", Checker10, "invalid",
            media.Where(x => (x.Content ?? x.Deep) != null).Select(x => E((x.Content ?? x.Deep)!, MediaPath(x.Id, x.Type))).ToArray());

        // duration estimate thresholds: |estimate − durationMs| > max(500, durationMs ÷ 20)
        byte[] f10 = Mp3Mpeg2(10), f20 = Mp3Mpeg2(20), f300 = Mp3Mpeg2(300), mp3at44 = PackMedia.Mp3Frames(3, 1, 9, 0);
        var durations = new (string Id, byte[] Data, int Duration, bool Warn)[]
        {
            ("d-floor-equal", f10, 860, false),            // estimate 360: |360 − 860| = 500, not above 500
            ("d-floor-over", f10, 861, true),              // 501 > 500
            ("d-floor-under-equal", f20, 220, false),      // estimate 720: 500
            ("d-floor-under-over", f20, 219, true),        // 501
            ("d-ratio-equal", f300, 11368, false),         // estimate 10800: 568 = 11368 ÷ 20
            ("d-ratio-over", f300, 11369, true),           // 569 > 568
            ("d-ratio-under-equal", f300, 10286, false),   // 514 = 10286 ÷ 20
            ("d-ratio-under-over", f300, 10285, true),     // 515 > 514
            ("d-44100-equal", mp3at44, 578, false),        // ⌊3 × 1152 × 1000 ÷ 44100⌋ = 78: 500
            ("d-44100-over", mp3at44, 579, true),          // 501
            ("d-id3v1-skipped", [.. f10, .. PackMedia.Id3v1("Tag")], 360, false),
            ("d-one-millisecond", f10, 1, false),          // 359
        };
        var dm = Manifest("org.example.durations", "Durations", Items(Character("guide", "characters/guide.acs", Char("state-case"))),
            resources: durations.Select(x => (object?)Resource(x.Id, null, "audio/mpeg", $"audio/{x.Id}.mp3", x.Data, x.Duration)).ToList());
        var ddata = new Dictionary<string, byte[]> { ["characters/guide.acs"] = Char("state-case") };
        foreach (var x in durations) ddata[$"audio/{x.Id}.mp3"] = x.Data;
        Variant("pack-durations", dm, ddata);
        Map[] warnings = durations.Where(x => x.Warn).Select(x => W("audio-duration-mismatch", $"audio/{x.Id}.mp3")).ToArray();
        Validate("P06-duration-estimate-deep", "audio-duration-mismatch exactly above max(500, durationMs ÷ 20); warnings leave the result valid", mp3,
            "pack-durations", "deep", Checker10, "valid", warnings);
        Validate("P06-duration-estimate-deep-no-checker", "The estimate needs no script checker (no scripts: nothing is unchecked)", mp3,
            "pack-durations", "deep", NoChecker, "valid", warnings);
        Validate("P06-duration-estimate-not-at-content", "The duration estimate is a deep check", mp3, "pack-durations", "content", Checker10, "valid", []);
        Read("P06-duration-never-changes-reads", "A resource with a duration warning reads normally (the declared duration stays the duration)", mp3, "pack-durations",
            [(R("resource", "d-ratio-over"), Got("d-ratio-over", null, "audio/mpeg", f300))]);

        // CharacterScript level above the checker (§14)
        byte[] s = Text("Version 1.0\n\nPublic Sub Main()\nEnd Sub\n");
        var newer = Manifest("org.example.newer-script", "Newer", Items(Character("guide", "characters/guide.acs", Char("state-case"))),
            scripts: Items(Script("main", null, "scripts/main.charscript", s, "Main")));
        newer["requires"] = new JObj().Add("characterScript", "1.1");
        Variant("pack-newer-script", newer, new() { ["characters/guide.acs"] = Char("state-case"), ["scripts/main.charscript"] = s });
        Open("P06-requires-newer-characterscript-opens", "requires.characterScript 1.1: the package opens", ["CP §14"], "pack-newer-script", Opened(newer));
        Read("P06-requires-newer-characterscript-reads", "The script text is still returned", ["CP §14"], "pack-newer-script",
            [(R("script", "main"), Got("main", null, ScriptType, s)), (R("character", "guide"), Got("guide", null, "acs2", Char("state-case")))]);
        Validate("P06-requires-newer-characterscript-unchecked", "A 1.0 checker cannot check a package requiring 1.1: script-unchecked", ["CP §12.1", "CP §14"],
            "pack-newer-script", "content", Checker10, "valid-unchecked", [W("script-unchecked", "scripts/main.charscript")]);

        // ACS 1.5 inside a package
        byte[] legacy = Char("acs15-plain131");
        var lm = Manifest("org.example.legacy", "Legacy", Items(Character("plain", "characters/plain.acs", legacy, "99999999-8888-7777-6666-555555555555")));
        Variant("pack-acs15", lm, new() { ["characters/plain.acs"] = legacy });
        Read("P06-acs15-character", "An ACS 1.5 character is detected by its signature", ["CP §7"], "pack-acs15", [(R("character", "plain"), Got("plain", null, "acs15", legacy))]);
        Validate("P06-acs15-deep", "deep validation decodes an ACS 1.5 character completely", ["CP §7", "CP §12.1"], "pack-acs15", "deep", NoChecker, "valid", []);
    }

    static string MediaPath(string id, string type) => type switch
    {
        "image/png" => $"images/{id}.png", "image/jpeg" => $"images/{id}.jpg", "audio/wav" => $"audio/{id}.wav", "audio/mpeg" => $"audio/{id}.mp3",
        "text/plain" => $"docs/{id}.txt", "text/markdown" => $"docs/{id}.md", _ => $"data/{id}.json",
    };
}
