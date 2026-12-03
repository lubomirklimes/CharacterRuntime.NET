using static CharacterRuntime.Conformance.Canonical;
using Map = System.Collections.Generic.SortedDictionary<string, object?>;

namespace CharacterRuntime.Conformance.Fixtures.Pack;

public static partial class PackSuite
{
    // ================================================================== shared content
    const string IntroEn = "Version 1.0\nDim Guide As Character\n\nPublic Sub Main()\n    Set Guide = LoadCharacter(\"guide\")\n    Guide.Show\n" +
        "    Guide.Play \"A\"\n    Guide.Speak LoadResString(\"notes\"), LoadResource(\"hello\")\nEnd Sub\n";
    const string IntroCs = "Version 1.0\r\nDim Guide As Character\r\n\r\nPublic Sub Main()\r\n    Set Guide = LoadCharacter(\"guide\")\r\n    Guide.Show\r\n" +
        "    Guide.Play \"B\"\r\n    Guide.Speak \"Dobrý den!\", LoadResource(\"hello\")\r\nEnd Sub\r\n";
    static byte[] Text(string s) => PackMedia.Utf8(s);

    /// <summary>MPEG-1 Layer III, 32 kbit/s, 32 kHz: 144-byte frames of 1,152 samples = exactly 36 ms.</summary>
    static byte[] Mp3Mpeg1(int frames) => PackMedia.Mp3Frames(frames, 1, 1, 2);
    /// <summary>MPEG-2 Layer III, 8 kbit/s, 16 kHz: 36-byte frames of 576 samples = exactly 36 ms.</summary>
    static byte[] Mp3Mpeg2(int frames) => PackMedia.Mp3Frames(frames, 2, 1, 2);

    static readonly byte[] BasicPng = PackMedia.Png(), BasicJpeg = PackMedia.Jpeg(), HelloEn = PackMedia.Wave(400, 1), HelloCs = PackMedia.Wave(320, 3),
        Welcome = [.. PackMedia.Id3v2("Welcome"), .. Mp3Mpeg1(25)],
        License = Text("# License\n\nThese synthetic test files are dedicated to the public domain.\n"),
        Notes = Text("Hello! Welcome to the conformance pack. Příliš žluťoučký kůň.\n"),
        Quiz = Text("{\"questions\": [{\"text\": \"2 + 2\", \"answer\": 4}], \"version\": 1}\n");

    /// <summary>The basic pack (P01–P05): one character, a script in two languages, every media type; stored and deflated entries
    /// (fixed Huffman, two blocks, stored blocks), 12- and 16-byte data descriptors with zero and equal local fields, a directory
    /// entry, Unix and DOS attributes, an archive comment, a manifest with \u escapes and members in non-canonical order.</summary>
    static JObj BasicManifest()
    {
        byte[] guide = Char("state-case"), en = Text(IntroEn), cs = Text(IntroCs);
        var m = new JObj().Add("characterpack", "1.0").Add("id", "org.example.conformance-basic").Add("version", "1.2.0-beta.1+build.7")
            .Add("name", new JObj().Add("en", "Conformance Pack").Add("cs", "Balíček pro shodu"))
            .Add("description", new JObj().Add("en", "Synthetic package for the conformance suite."))
            .Add("authors", Items(new JObj().Add("name", "Conformance Suite").Add("url", "https://example.org/conformance")))
            .Add("copyright", "Public domain").Add("license", "CC0-1.0").Add("licenseText", "license")
            .Add("languages", Items("en", "cs")).Add("preview", "preview").Add("icon", "preview")
            .Add("defaultCharacter", "guide").Add("defaultScript", "intro")
            .Add("requires", new JObj().Add("characterScript", "1.0"));
        m.Add("characters", Items(Character("guide", "characters/guide.acs", guide, GuideGuid)
            .Add("name", new JObj().Add("en", "Guide")).Add("languages", Items("en", "cs")).Add("icon", "preview")));
        m.Add("scripts", Items(
            Script("intro", "en", "scripts/en/intro.charscript", en, "Main").Add("title", "Introduction"),
            Script("intro", "cs", "scripts/cs/intro.charscript", cs, "Main")));
        m.Add("resources", Items(
            Resource("preview", null, "image/png", "images/preview.png", BasicPng),
            Resource("photo", null, "image/jpeg", "images/photo.jpg", BasicJpeg),
            Resource("license", null, "text/markdown", "docs/license.md", License),
            Resource("hello", "en", "audio/wav", "audio/en/hello.wav", HelloEn),
            Resource("hello", "cs", "audio/wav", "audio/cs/hello.wav", HelloCs),
            Resource("welcome", null, "audio/mpeg", "audio/welcome.mp3", Welcome, durationMs: 900),
            Resource("notes", "en", "text/plain", "docs/en/notes.txt", Notes),
            Resource("quiz", null, "application/json", "data/quiz.json", Quiz)));
        return m;
    }
    const uint UnixFile = 0x81A40000, UnixDirectory = 0x41ED0000;   // st_mode 0100644 / 040755 in the high 16 bits
    const ushort UnixMadeBy = 0x0314;                                 // host 3 (Unix), version 2.0

    static (byte[] Bytes, ZipLayout Layout) BasicArchive(JObj manifest, Func<ZipEntry, ZipEntry>? adjust = null, string comment = "CharacterPack conformance")
    {
        var entries = new List<ZipEntry>
        {
            ManifestEntry(manifest, escape: true),
            Z("characters/guide.acs", Char("state-case"), 8, descriptor: 16, attributes: UnixFile, madeBy: UnixMadeBy),
            Z("scripts/en/intro.charscript", Text(IntroEn), 8, style: DeflateStyle.TwoBlocks),
            Z("scripts/cs/intro.charscript", Text(IntroCs)),
            Z("images/preview.png", BasicPng),
            Z("images/photo.jpg", BasicJpeg, descriptor: 16),
            Z("docs/", [], attributes: UnixDirectory, madeBy: UnixMadeBy),
            Z("docs/license.md", License, 8),
            new() { Name = "audio/en/hello.wav", Data = HelloEn, Method = 8, Style = DeflateStyle.TwoBlocks, Descriptor = 12, LocalZeroUnderDescriptor = false },
            Z("audio/cs/hello.wav", HelloCs),
            Z("audio/welcome.mp3", Welcome, 8, descriptor: 12),
            Z("docs/en/notes.txt", Notes, 8, style: DeflateStyle.StoredBlocks),
            Z("data/quiz.json", Quiz, 8),
        };
        if (adjust != null) entries = entries.Select(adjust).ToList();
        return ZipWriter.Write(entries, comment);
    }

    /// <summary>The small pack used with mutations (P02, P03): a manifest (deflate, no descriptor), a character (stored, 16-byte
    /// descriptor) and a text resource (deflate, 12-byte descriptor, local fields zero), comment "small".</summary>
    static JObj SmallManifest() => Manifest("org.example.small", "Small", Items(Character("guide", "characters/guide.acs", Char("state-case"), GuideGuid)),
        resources: Items(Resource("readme", null, "text/plain", "docs/readme.txt", SmallText)));
    static readonly byte[] SmallText = Text("A small text resource, deflated, with a 12-byte data descriptor.\n");
    static (byte[] Bytes, ZipLayout Layout) SmallArchive() => ZipWriter.Write([
        ManifestEntry(SmallManifest()),
        Z("characters/guide.acs", Char("state-case"), 0, descriptor: 16),
        Z("docs/readme.txt", SmallText, 8, descriptor: 12)], "small");

    // ================================================================== P01 manifest
    static readonly string[] Manifest5 = ["CP §5", "CP §10.3"];

    /// <summary>A minimal valid package around a manifest variant: the guide character plus the given resources (entries derived
    /// from the manifest's own resource list, so every declared path exists with its declared size).</summary>
    static string Variant(string name, JObj manifest, Dictionary<string, byte[]> data, bool escape = false)
    {
        var entries = new List<ZipEntry> { ManifestEntry(manifest, escape) };
        foreach (var (path, bytes) in data) entries.Add(Z(path, bytes, 8));
        return Archive(name, ZipWriter.Write(entries).Bytes);
    }
    static Dictionary<string, byte[]> GuideOnly() => new() { ["characters/guide.acs"] = Char("state-case") };
    static JObj GuideManifest(string id = "org.example.variant") => Manifest(id, "Variant", Items(Character("guide", "characters/guide.acs", Char("state-case"))));
    static string ManifestVariant(string name, Func<JObj, JObj> change, Dictionary<string, byte[]>? extra = null)
    {
        var data = GuideOnly(); foreach (var (k, v) in extra ?? []) data[k] = v;
        return Variant(name, change(GuideManifest()), data);
    }
    static string RawManifest(string name, string manifestText, ushort method = 8)
        => Archive(name, ZipWriter.Write([ManifestEntry(manifestText, method), Z("characters/guide.acs", Char("state-case"), 8)]).Bytes);
    static string GuideEntryJson() => $"{{\"id\": \"guide\", \"path\": \"characters/guide.acs\", \"size\": {Char("state-case").Length}, \"sha256\": \"{Sha256(Char("state-case"))}\"}}";

    static void Manifests()
    {
        var basic = BasicManifest();
        Archive("pack-basic", BasicArchive(basic).Bytes);
        var small = SmallArchive(); Archive("pack-small", small.Bytes);

        Open("P01-open-basic", "Opening a complete package: digest of the canonical manifest (written with \\u escapes and members out of order), entries in manifest order",
            ["CP §5", "CP §11.2", "CP §12"], "pack-basic", Opened(basic));
        Open("P01-open-small", "Opening the small package", ["CP §5", "CP §12"], "pack-small", Opened(SmallManifest()));

        // ---- manifest syntax (§5.1)
        Open("P01-missing-manifest", "An archive without characterpack.json", ["CP §10.3"],
            Archive("pack-no-manifest", ZipWriter.Write([Z("characters/guide.acs", Char("state-case"))]).Bytes), Error("missing-manifest"));
        Open("P01-manifest-not-at-root", "The manifest in a subdirectory is not the manifest (and is undeclared)", ["CP §2.2", "CP §10.3"],
            Archive("pack-manifest-in-folder", ZipWriter.Write([Z("docs/characterpack.json", Text("{}")), Z("characters/guide.acs", Char("state-case"))]).Bytes),
            Error("missing-manifest"));
        string guideJson = GuideEntryJson();
        Open("P01-manifest-duplicate-key", "A manifest with a duplicate object key", ["CP §5.1"],
            RawManifest("pack-manifest-duplicate-key", $"{{\"characterpack\": \"1.0\", \"id\": \"org.example.a\", \"id\": \"org.example.b\", \"version\": \"1.0.0\", \"name\": \"A\", \"characters\": [{guideJson}]}}"),
            Error("manifest-syntax"));
        Open("P01-manifest-fraction-number", "A number with a fraction (size 400.0)", ["CP §5.1"],
            RawManifest("pack-manifest-fraction", $"{{\"characterpack\": \"1.0\", \"id\": \"org.example.a\", \"version\": \"1.0.0\", \"name\": \"A\", \"characters\": [{guideJson.Replace($"\"size\": {Char("state-case").Length}", $"\"size\": {Char("state-case").Length}.0")}]}}"),
            Error("manifest-syntax"));
        Open("P01-manifest-exponent-number", "A number with an exponent (size 4E2)", ["CP §5.1"],
            RawManifest("pack-manifest-exponent", $"{{\"characterpack\": \"1.0\", \"id\": \"org.example.a\", \"version\": \"1.0.0\", \"name\": \"A\", \"characters\": [{guideJson.Replace($"\"size\": {Char("state-case").Length}", "\"size\": 4E2")}]}}"),
            Error("manifest-syntax"));
        string validText = GuideManifest("org.example.a").ToText();
        Open("P01-manifest-byte-order-mark", "A manifest that starts with a UTF-8 byte-order mark", ["CP §5.1"],
            Archive("pack-manifest-bom", ZipWriter.Write([new ZipEntry { Name = "characterpack.json", Data = [0xEF, 0xBB, 0xBF, .. Text(validText)], Method = 8 },
                Z("characters/guide.acs", Char("state-case"), 8)]).Bytes), Error("manifest-syntax"));
        Open("P01-manifest-invalid-utf8", "A manifest string with an invalid UTF-8 sequence (C3 28)", ["CP §5.1"],
            Archive("pack-manifest-bad-utf8", ZipWriter.Write([new ZipEntry { Name = "characterpack.json", Method = 8,
                Data = [.. Text(validText[..(validText.IndexOf("Variant", StringComparison.Ordinal) + 4)]), 0xC3, 0x28,
                    .. Text(validText[(validText.IndexOf("Variant", StringComparison.Ordinal) + 4)..])] }, Z("characters/guide.acs", Char("state-case"), 8)]).Bytes),
            Error("manifest-syntax"));
        Open("P01-manifest-trailing-comma", "A manifest with a trailing comma", ["CP §5.1"],
            RawManifest("pack-manifest-trailing-comma", $"{{\"characterpack\": \"1.0\", \"id\": \"org.example.a\", \"version\": \"1.0.0\", \"name\": \"A\", \"characters\": [{guideJson}],}}"),
            Error("manifest-syntax"));
        Open("P01-manifest-too-deep", "A manifest nested 40 levels deep (limit 16)", ["CP §5.1", "CP §13"],
            RawManifest("pack-manifest-deep", $"{{\"characterpack\": \"1.0\", \"id\": \"org.example.a\", \"version\": \"1.0.0\", \"name\": \"A\", \"characters\": [{guideJson}], \"x\": {new string('[', 40)}{new string(']', 40)}}}"),
            Error("manifest-syntax"));
        // A declared size above 1 MiB is refused before the manifest is read: the compressed stream is a short valid one.
        Open("P01-manifest-declared-too-large", "A manifest whose central record declares 1,048,577 bytes is refused before it is inflated", ["CP §10.3", "CP §13"],
            Archive("pack-manifest-large", ZipWriter.Write([new ZipEntry { Name = "characterpack.json", Data = Text(validText), Method = 8, UncompressedSizeOverride = 1_048_577 },
                Z("characters/guide.acs", Char("state-case"), 8)]).Bytes), Error("manifest-syntax"));
        Open("P01-manifest-not-an-object", "A manifest that is a JSON array", ["CP §5.1", "CP §5.2"], RawManifest("pack-manifest-array", "[]"), Error("manifest-invalid"));

        // ---- versions (§14)
        Open("P01-unsupported-major-version", "characterpack 2.0", ["CP §14"], ManifestVariant("pack-version-2", m => m.With("characterpack", "2.0")), Error("unsupported-version"));
        Open("P01-unknown-member-same-minor", "An unknown member in a 1.0 manifest is an error (a typo, not an extension)", ["CP §14"],
            ManifestVariant("pack-unknown-member-10", m => m.With("signing", new JObj().Add("algorithm", "none"))), Error("manifest-invalid"));
        var newer = GuideManifest().With("characterpack", "1.1").With("signing", new JObj().Add("algorithm", "none"));
        newer["characters"] = Items(Character("guide", "characters/guide.acs", Char("state-case")).Add("pose", "standing"));
        Open("P01-unknown-member-newer-minor", "Unknown members of a 1.1 manifest are warnings (at the root and in an entry)", ["CP §14"],
            Variant("pack-unknown-member-11", newer, GuideOnly()), Opened(newer, Warn("unknown-member", "/characters/0/pose"), Warn("unknown-member", "/signing")));
        Open("P01-version-not-a-string", "characterpack given as a number", ["CP §5.2"],
            RawManifest("pack-version-number", $"{{\"characterpack\": 1, \"id\": \"org.example.a\", \"version\": \"1.0.0\", \"name\": \"A\", \"characters\": [{guideJson}]}}"),
            Error("manifest-invalid"));

        // ---- required members, types and value rules (§5.2–§6, schema §16)
        void Invalid(string suffix, string title, Func<JObj, JObj> change, string code = "manifest-invalid", Dictionary<string, byte[]>? extra = null, string[]? rules = null)
            => Open("P01-" + suffix, title, rules ?? Manifest5, ManifestVariant("pack-" + suffix, change, extra), Error(code));
        Invalid("missing-id", "The package id is missing", m => m.Without("id"));
        Invalid("missing-name", "The name is missing", m => m.Without("name"));
        Invalid("missing-characters", "The characters list is missing", m => m.Without("characters"));
        Invalid("package-id-uppercase", "A package id with an uppercase letter", m => m.With("id", "org.Example.a"), rules: ["CP §6.2", "CP §16"]);
        Invalid("version-not-semver", "A content version that is not SemVer (\"1.0\")", m => m.With("version", "1.0"), rules: ["CP §4", "CP §16"]);
        Invalid("name-empty", "An empty display name", m => m.With("name", ""), rules: ["CP §5.2", "CP §16"]);
        Invalid("name-too-long", "A display name of 201 characters", m => m.With("name", new string('n', 201)), rules: ["CP §5.2", "CP §16"]);
        Invalid("author-url-not-https", "An author URL that is not https", m => m.With("authors", Items(new JObj().Add("name", "A").Add("url", "http://example.org"))),
            rules: ["CP §5.2", "CP §16"]);
        Invalid("character-id-pattern", "A character id with an uppercase letter", m => m.With("characters", Items(Character("Guide", "characters/guide.acs", Char("state-case")))),
            rules: ["CP §6.2"]);
        Invalid("character-size-string", "A size given as a string", m =>
        {
            var c = Character("guide", "characters/guide.acs", Char("state-case")); c["size"] = Char("state-case").Length.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return m.With("characters", Items(c));
        }, rules: ["CP §5.3", "CP §16"]);
        Invalid("sha256-uppercase", "A sha256 written with uppercase digits", m =>
        {
            var c = Character("guide", "characters/guide.acs", Char("state-case")); c["sha256"] = ((string)c["sha256"]!).ToUpperInvariant();
            return m.With("characters", Items(c));
        }, rules: ["CP §11.1"]);
        Invalid("character-guid-uppercase", "A character guid in uppercase text form", m =>
            m.With("characters", Items(Character("guide", "characters/guide.acs", Char("state-case"), GuideGuid.ToUpperInvariant()))), rules: ["CP §5.3"]);
        Invalid("empty-package", "A package with no character and no script", m => m.With("characters", Items()), code: "empty-package", rules: ["CP §5.2"]);
        var script = Text("Version 1.0\n\nPublic Sub Main()\nEnd Sub\n");
        var scriptData = new Dictionary<string, byte[]> { ["scripts/main.charscript"] = script };
        Invalid("requires-missing-with-scripts", "scripts without requires.characterScript", m => m.With("scripts", Items(Script("main", null, "scripts/main.charscript", script, "Main"))),
            extra: scriptData, rules: ["CP §5.2"]);
        Invalid("requires-malformed", "requires.characterScript written \"1\"", m => m.With("requires", new JObj().Add("characterScript", "1"))
            .With("scripts", Items(Script("main", null, "scripts/main.charscript", script, "Main"))), extra: scriptData, rules: ["CP §5.2", "CP §16"]);
        Invalid("script-entries-missing", "A script entry without entries", m => m.With("requires", new JObj().Add("characterScript", "1.0"))
            .With("scripts", Items(Script("main", null, "scripts/main.charscript", script).Without("entries"))), extra: scriptData, rules: ["CP §5.4"]);
        Invalid("language-und", "A variant tagged und", m => m.With("languages", Items("en")).With("resources",
            Items(Resource("note", "und", "text/plain", "docs/note.txt", Notes))), extra: new() { ["docs/note.txt"] = Notes }, rules: ["CP §6.2"]);
        Invalid("language-not-listed", "A variant language missing from languages", m => m.With("languages", Items("en")).With("resources",
            Items(Resource("note", "cs", "text/plain", "docs/note.txt", Notes))), extra: new() { ["docs/note.txt"] = Notes }, rules: ["CP §6.2"]);
        Invalid("language-without-languages-member", "A variant language when languages is absent (default [\"und\"])", m => m.With("resources",
            Items(Resource("note", "en", "text/plain", "docs/note.txt", Notes))), extra: new() { ["docs/note.txt"] = Notes }, rules: ["CP §5.2", "CP §6.2"]);
        Invalid("localized-text-without-first-language", "A localized name without the first language of languages", m => m.With("languages", Items("en", "cs"))
            .With("name", new JObj().Add("cs", "Balíček")), rules: ["CP §5.1"]);
        Invalid("duration-on-wav", "durationMs on an audio/wav resource", m => m.With("resources",
            Items(Resource("hello", null, "audio/wav", "audio/hello.wav", HelloEn, durationMs: 50))), extra: new() { ["audio/hello.wav"] = HelloEn }, rules: ["CP §5.5"]);
        Invalid("mpeg-without-duration", "An audio/mpeg resource without durationMs", m => m.With("resources",
            Items(Resource("welcome", null, "audio/mpeg", "audio/welcome.mp3", Welcome))), extra: new() { ["audio/welcome.mp3"] = Welcome }, rules: ["CP §5.5", "CP §8.1"]);
        Invalid("mpeg-duration-zero", "durationMs 0 (range 1–600,000)", m => m.With("resources",
            Items(Resource("welcome", null, "audio/mpeg", "audio/welcome.mp3", Welcome, durationMs: 0))), extra: new() { ["audio/welcome.mp3"] = Welcome }, rules: ["CP §5.5"]);
        Invalid("mpeg-duration-above-limit", "durationMs 600,001", m => m.With("resources",
            Items(Resource("welcome", null, "audio/mpeg", "audio/welcome.mp3", Welcome, durationMs: 600_001))), extra: new() { ["audio/welcome.mp3"] = Welcome }, rules: ["CP §5.5"]);
        Invalid("unsupported-media-type", "A resource of type audio/ogg in a 1.0 package", m => m.With("resources",
            Items(Resource("clip", null, "audio/ogg", "audio/clip.ogg", HelloEn))), code: "unsupported-media-type", extra: new() { ["audio/clip.ogg"] = HelloEn }, rules: ["CP §8"]);

        // ---- ids, paths and entries
        Invalid("duplicate-character-id", "Two characters with the same id", m => m.With("characters", Items(Character("guide", "characters/guide.acs", Char("state-case")),
            Character("guide", "characters/other.acs", Char("state-case")))), code: "duplicate-id", extra: new() { ["characters/other.acs"] = Char("state-case") }, rules: ["CP §5.3", "CP §10.3"]);
        Invalid("duplicate-neutral-variant", "Two language-neutral variants of one resource id", m => m.With("resources", Items(
            Resource("note", null, "text/plain", "docs/a.txt", Notes), Resource("note", null, "text/plain", "docs/b.txt", Notes))),
            code: "duplicate-id", extra: new() { ["docs/a.txt"] = Notes, ["docs/b.txt"] = Notes }, rules: ["CP §5.4", "CP §5.5"]);
        Invalid("duplicate-path", "Two resources declaring the same path", m => m.With("resources", Items(
            Resource("first", null, "text/plain", "docs/a.txt", Notes), Resource("second", null, "text/plain", "docs/a.txt", Notes))),
            code: "duplicate-path", extra: new() { ["docs/a.txt"] = Notes }, rules: ["CP §5.5", "CP §10.3"]);
        Invalid("missing-entry", "A declared path that is not in the archive", m => m.With("resources", Items(Resource("note", null, "text/plain", "docs/missing.txt", Notes))),
            code: "missing-entry", rules: ["CP §10.3", "CP §14"]);
        Invalid("size-mismatch", "A declared size that differs from the central record", m =>
        {
            var c = Character("guide", "characters/guide.acs", Char("state-case")); c["size"] = Char("state-case").Length + 1; return m.With("characters", Items(c));
        }, code: "size-mismatch", rules: ["CP §10.3"]);
        Invalid("undeclared-entry", "An archive entry that the 1.0 manifest does not declare", m => m, code: "undeclared-entry",
            extra: new() { ["docs/extra.txt"] = Notes }, rules: ["CP §3", "CP §10.3"]);
        Invalid("manifest-declared-as-entry", "characterpack.json declared as a resource", m => m.With("resources", Items(Resource("self", null, "application/json", "characterpack.json", Notes))),
            rules: ["CP §6.1"]);

        // ---- references (§6.3, §10.3)
        Invalid("default-character-unknown", "defaultCharacter names no character", m => m.With("defaultCharacter", "nobody"), code: "unknown-id", rules: ["CP §6.3", "CP §10.3"]);
        Invalid("default-script-unknown", "defaultScript names no script", m => m.With("defaultScript", "intro"), code: "unknown-id", rules: ["CP §6.3", "CP §10.3"]);
        Invalid("preview-not-an-image", "preview names a text resource", m => m.With("preview", "note").With("resources",
            Items(Resource("note", null, "text/plain", "docs/note.txt", Notes))), code: "invalid-reference", extra: new() { ["docs/note.txt"] = Notes }, rules: ["CP §5.2", "CP §10.3"]);
        Invalid("license-text-not-text", "licenseText names an image", m => m.With("licenseText", "picture").With("resources",
            Items(Resource("picture", null, "image/png", "images/p.png", BasicPng))), code: "invalid-reference", extra: new() { ["images/p.png"] = BasicPng }, rules: ["CP §5.2", "CP §10.3"]);
        Invalid("character-icon-unknown", "A character icon that names no resource", m => m.With("characters",
            Items(Character("guide", "characters/guide.acs", Char("state-case")).Add("icon", "nothing"))), code: "unknown-id", rules: ["CP §5.3", "CP §10.3"]);
        Invalid("default-character-names-script", "defaultCharacter names a script id (wrong kind)", m => m.With("defaultCharacter", "main").With("requires", new JObj().Add("characterScript", "1.0"))
            .With("scripts", Items(Script("main", null, "scripts/main.charscript", script, "Main"))), code: "unknown-id", extra: scriptData, rules: ["CP §6.3", "CP §10.3"]);

        // ---- variant consistency (§5.4, §5.5, C-4)
        var scriptB = Text("Version 1.0\n\nPublic Sub Main()\nEnd Sub\n\nPublic Sub Other()\nEnd Sub\n");
        var twoScripts = new Dictionary<string, byte[]> { ["scripts/en/main.charscript"] = script, ["scripts/cs/main.charscript"] = scriptB };
        Invalid("variant-entries-differ", "Two variants of a script declare different entries", m => m.With("languages", Items("en", "cs")).With("requires", new JObj().Add("characterScript", "1.0"))
            .With("scripts", Items(Script("main", "en", "scripts/en/main.charscript", script, "Main"), Script("main", "cs", "scripts/cs/main.charscript", scriptB, "Main", "Other"))),
            extra: twoScripts, rules: ["CP §5.4"]);
        var caseManifest = GuideManifest().With("languages", Items("en", "cs")).With("requires", new JObj().Add("characterScript", "1.0"))
            .With("scripts", Items(Script("main", "en", "scripts/en/main.charscript", script, "Main"), Script("main", "cs", "scripts/cs/main.charscript", script, "MAIN")));
        Open("P01-variant-entries-differ-in-case-only", "Variant entries are compared ignoring case (Main / MAIN): the package opens", ["CP §5.4"],
            Variant("pack-variant-entries-case", caseManifest,
                new() { ["characters/guide.acs"] = Char("state-case"), ["scripts/en/main.charscript"] = script, ["scripts/cs/main.charscript"] = script }),
            Opened(caseManifest));
        Invalid("variant-host-requirements-differ", "Two variants of a script declare different hostCharacters", m => m.With("languages", Items("en", "cs"))
            .With("requires", new JObj().Add("characterScript", "1.0")).With("scripts", Items(
                Script("main", "en", "scripts/en/main.charscript", script, "Main").Add("hostCharacters", Items("helper")),
                Script("main", "cs", "scripts/cs/main.charscript", scriptB, "Main"))), extra: twoScripts, rules: ["CP §5.4"]);
        Invalid("variant-resource-type-differs", "Two variants of a resource with different types", m => m.With("languages", Items("en", "cs")).With("resources", Items(
            Resource("note", "en", "text/plain", "docs/en/note.txt", Notes), Resource("note", "cs", "text/markdown", "docs/cs/note.md", License))),
            extra: new() { ["docs/en/note.txt"] = Notes, ["docs/cs/note.md"] = License }, rules: ["CP §5.5"]);
        Invalid("duplicate-variant-language-case", "Two variants whose languages differ only in case (en / EN)", m => m.With("languages", Items("en")).With("resources", Items(
            Resource("note", "en", "text/plain", "docs/a.txt", Notes), Resource("note", "EN", "text/plain", "docs/b.txt", Notes))),
            code: "duplicate-id", extra: new() { ["docs/a.txt"] = Notes, ["docs/b.txt"] = Notes }, rules: ["CP §5.5", "CP §6.2"]);

        // ---- the manifest limit of §13 on characters (256); open reads no character, so one-byte entries suffice
        var characters = new List<object?>();
        var zip = new List<ZipEntry>();
        for (int i = 0; i < 257; i++)
        {
            characters.Add(Character($"c{i}", $"c/{i}.acs", [(byte)'x']));
            zip.Add(Z($"c/{i}.acs", [(byte)'x'], 0));
        }
        zip.Insert(0, Z("characterpack.json", PackMedia.Utf8(Manifest("org.example.many", "Many", characters).ToText()), 8, style: DeflateStyle.Matches));
        Open("P01-limit-characters", "257 characters, one above the manifest limit of 256", ["CP §13"],
            Archive("pack-257-characters", ZipWriter.Write(zip).Bytes), Error("manifest-invalid"));
    }
}
