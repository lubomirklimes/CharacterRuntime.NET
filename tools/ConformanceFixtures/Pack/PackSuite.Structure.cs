using System.Buffers.Binary;
using static CharacterRuntime.Conformance.Canonical;
using Map = System.Collections.Generic.SortedDictionary<string, object?>;

namespace CharacterRuntime.Conformance.Fixtures.Pack;

public static partial class PackSuite
{
    // ================================================================== P01 language selection (§9)
    static void Languages()
    {
        byte[] en = Text("Hello"), de = Text("Hallo"), deAt = Text("Servus"), csBye = Text("Na shledanou"), bye = Text("Bye"), onlyCs = Text("Jen česky");
        byte[] lessonEn = Text("Version 1.0\n\nPublic Sub Main()\nEnd Sub\n"), lessonCs = Text("Version 1.0\n' česká varianta\n\nPublic Sub Main()\nEnd Sub\n");
        var m = Manifest("org.example.languages", new JObj().Add("en", "Languages").Add("de", "Sprachen"), Items(Character("guide", "characters/guide.acs", Char("state-case"))),
            scripts: Items(Script("lesson", "en", "scripts/en/lesson.charscript", lessonEn, "Main"), Script("lesson", "cs", "scripts/cs/lesson.charscript", lessonCs, "Main")),
            resources: Items(
                Resource("greeting", "en", "text/plain", "docs/en/greeting.txt", en),
                Resource("greeting", "de", "text/plain", "docs/de/greeting.txt", de),
                Resource("greeting", "de-AT", "text/plain", "docs/de-at/greeting.txt", deAt),
                Resource("farewell", "cs", "text/plain", "docs/cs/farewell.txt", csBye),
                Resource("farewell", null, "text/plain", "docs/farewell.txt", bye),
                Resource("only-cs", "cs", "text/plain", "docs/cs/only.txt", onlyCs)),
            languages: Items("en", "cs", "de", "de-AT"));
        Variant("pack-languages", m, new()
        {
            ["characters/guide.acs"] = Char("state-case"), ["scripts/en/lesson.charscript"] = lessonEn, ["scripts/cs/lesson.charscript"] = lessonCs,
            ["docs/en/greeting.txt"] = en, ["docs/de/greeting.txt"] = de, ["docs/de-at/greeting.txt"] = deAt, ["docs/cs/farewell.txt"] = csBye,
            ["docs/farewell.txt"] = bye, ["docs/cs/only.txt"] = onlyCs,
        });
        string[] rules = ["CP §9", "CP §12"];
        Read("P01-language-exact-and-lookup", "Exact tags, lookup by removing subtags, and case-insensitive comparison", rules, "pack-languages",
        [
            (R("resource", "greeting", "de-AT-x-vienna"), Got("greeting", "de-AT", "text/plain", deAt)),
            (R("resource", "greeting", "de-CH"), Got("greeting", "de", "text/plain", de)),
            (R("resource", "greeting", "DE-at"), Got("greeting", "de-AT", "text/plain", deAt)),
            (R("resource", "greeting", "fr", "de"), Got("greeting", "de", "text/plain", de)),
            (R("resource", "farewell", "cs-CZ"), Got("farewell", "cs", "text/plain", csBye)),
        ]);
        Read("P01-language-fallbacks", "Neutral variant, then the first variant in the package's languages", rules, "pack-languages",
        [
            (R("resource", "farewell", "en"), Got("farewell", null, "text/plain", bye)),
            (R("resource", "farewell", "de"), Got("farewell", null, "text/plain", bye)),
            (R("resource", "greeting", "fr"), Got("greeting", "en", "text/plain", en)),
            (R("resource", "greeting", "zh-Hant-TW"), Got("greeting", "en", "text/plain", en)),
            (R("resource", "only-cs", "en"), Got("only-cs", "cs", "text/plain", onlyCs)),
            (R("resource", "nothing", "en"), Error("unknown-id")),
        ]);
        // Preferred tags are host input and are not validated: a malformed tag is looked up as given. A range that shrinks to nothing
        // ("-", "-cs") matches nothing; the language-neutral variant has no language, so it is never a step-1 match (only step 2).
        Read("P01-language-malformed-preferences", "Malformed preferred tags are looked up as given; a range left empty never matches the neutral variant", rules,
            "pack-languages",
        [
            (R("resource", "farewell", "-cs", "cs"), Got("farewell", "cs", "text/plain", csBye)),
            (R("resource", "farewell", "-", "cs"), Got("farewell", "cs", "text/plain", csBye)),
            (R("resource", "farewell", "--", "-x-cs", "cs"), Got("farewell", "cs", "text/plain", csBye)),
            (R("resource", "farewell", "", "cs"), Got("farewell", "cs", "text/plain", csBye)),
            (R("resource", "farewell", "-cs"), Got("farewell", null, "text/plain", bye)),
            (R("resource", "farewell", "cs-"), Got("farewell", "cs", "text/plain", csBye)),
            (R("resource", "farewell", "cs-abcdefghijklmnopqrstuvwxyz"), Got("farewell", "cs", "text/plain", csBye)),
            (R("resource", "farewell", "cs_CZ", "c"), Got("farewell", null, "text/plain", bye)),
            (R("resource", "farewell", "čs", "CŠ"), Got("farewell", null, "text/plain", bye)),
            (R("resource", "greeting", "-de", "de-AT-"), Got("greeting", "de-AT", "text/plain", deAt)),
            (R("resource", "greeting", "-de"), Got("greeting", "en", "text/plain", en)),
        ]);
        Read("P01-language-default-preferences", "Without preferences the package's languages are the preference list", rules, "pack-languages",
        [
            (R("resource", "greeting"), Got("greeting", "en", "text/plain", en)),
            (R("resource", "farewell"), Got("farewell", "cs", "text/plain", csBye)),
            (R("script", "lesson"), Got("lesson", "en", ScriptType, lessonEn)),
        ]);
        Read("P01-language-scripts-and-characters", "Script variants follow the same selection; characters have no language", rules, "pack-languages",
        [
            (R("script", "lesson", "cs"), Got("lesson", "cs", ScriptType, lessonCs)),
            (R("script", "lesson", "de"), Got("lesson", "en", ScriptType, lessonEn)),
            (R("character", "guide"), Got("guide", null, "acs2", Char("state-case"))),
            (R("character", "nobody"), Error("unknown-id")),
            (R("script", "greeting", "en"), Error("unknown-id")),
        ]);
    }

    // ================================================================== P02 archive structure and inflation (§10.1, §10.2)
    static void Structure()
    {
        string[] zip = ["CP §10.1"];
        var (_, L) = SmallArchive(); var small = Opened(SmallManifest());
        long end = L.EndRecord, cd = L.CentralStart;
        uint readmeCrc = Crc32.Compute(SmallText); long readmeCompressed = Deflate.Encode(SmallText, DeflateStyle.Fixed).Length;
        long manifestUsize = PackMedia.Utf8(SmallManifest().ToText()).Length;
        uint manifestCrc = Crc32.Compute(PackMedia.Utf8(SmallManifest().ToText()));

        void Bad(string suffix, string title, string code, params Map[] mutations) => Open("P02-" + suffix, title, zip, "pack-small", Error(code), mutations);
        // end record and comment
        Bad("trailing-byte-after-end-record", "One byte after the archive comment", "archive-structure", Append("00"));
        Bad("comment-contains-end-signature", "The comment contains the bytes 50 4B 05 06", "archive-structure", Set(end + 22, "504b0506"));
        Bad("comment-length-too-short", "The comment length leaves one byte after the comment", "archive-structure", U16(end + 20, 4));
        Bad("comment-length-too-long", "The comment length runs past the end of the archive", "archive-structure", U16(end + 20, 6));
        Bad("end-record-missing", "The end record cut off", "archive-structure", Truncate(end));
        Bad("end-record-entry-counts-differ", "Entries on this disk (2) differ from the total (3)", "archive-structure", U16(end + 8, 2));
        Bad("end-record-entry-count-wrong", "Both entry counts say 2 for three central records", "archive-structure", U16(end + 8, 2), U16(end + 10, 2));
        Bad("end-record-disk-number", "Disk number 1 (multi-disk)", "unsupported-archive-feature", U16(end + 4, 1));
        Bad("end-record-central-disk-number", "Central directory on disk 1", "unsupported-archive-feature", U16(end + 6, 1));
        Bad("central-directory-offset-wrong", "Central directory offset one byte late", "archive-structure", U32(end + 16, cd + 1));
        Bad("central-directory-size-wrong", "Central directory size one byte short", "archive-structure", U32(end + 12, end - cd - 1));
        Bad("prepended-data", "Four bytes before the first local header (offsets unchanged)", "archive-structure", Insert(0, "00000000"));
        // central records (row 4)
        Bad("version-needed-45", "Version needed 4.5 (ZIP64) in a central record", "unsupported-archive-feature", U16(L.Central[2] + 6, 45));
        Bad("encrypted-entry", "General-purpose flag bit 0 (encryption)", "unsupported-archive-feature", U16(L.Central[2] + 8, 8 | 1));
        Bad("strong-encryption-flag", "General-purpose flag bit 6 (strong encryption)", "unsupported-archive-feature", U16(L.Central[2] + 8, 8 | 0x40));
        Bad("masked-header-flag", "General-purpose flag bit 13 (encrypted central directory)", "unsupported-archive-feature", U16(L.Central[2] + 8, 8 | 0x2000));
        Bad("method-bzip2", "Compression method 12", "unsupported-archive-feature", U16(L.Central[2] + 10, 12));
        Bad("stored-sizes-differ", "A stored entry whose sizes differ", "unsupported-archive-feature", U32(L.Central[1] + 24, Char("state-case").Length + 1));
        // local headers (row 10)
        Bad("local-signature-wrong", "A central record points at bytes without the local header signature", "archive-structure", Set(L.Local[2] + 3, "05"));
        Bad("local-offset-wrong", "A central record points one byte past its local header", "archive-structure", U32(L.Central[1] + 42, L.Local[1] + 1));
        // An offset that leaves no local header before the central directory is row 10 (no local header there), not row 12 (§10.1).
        Bad("local-offset-into-central-directory", "A local header offset 4 bytes into the central directory: no local header there", "archive-structure",
            U32(L.Central[2] + 42, cd + 4));
        Bad("local-offset-at-central-record", "A local header offset at the first central record (50 4B 01 02): no local header there", "archive-structure",
            U32(L.Central[2] + 42, cd));
        Bad("local-offset-at-end-record", "A local header offset at the end record (50 4B 05 06): no local header there", "archive-structure",
            U32(L.Central[2] + 42, end));
        Bad("local-offset-past-archive", "A local header offset 0xFFFFFF00, past the end of the archive: no local header there", "archive-structure",
            U32(L.Central[2] + 42, 0xFFFFFF00));
        Bad("local-header-reaches-central-directory", "A local header offset 10 bytes before the central directory: its 30 fixed bytes cannot lie before it",
            "archive-structure", U32(L.Central[2] + 42, cd - 10));
        Bad("descriptor-entry-reaches-central-directory", "Under flag bit 3 a compressed size 20 bytes too long: no descriptor ends at the central directory (row 11)",
            "archive-structure", U32(L.Central[2] + 20, readmeCompressed + 20));
        Bad("local-name-differs", "The local name differs from the central name", "archive-structure", Set(L.Local[0] + 30, "43"));
        Bad("local-method-differs", "The local method differs from the central method", "archive-structure", U16(L.Local[0] + 8, 0));
        Bad("local-flags-differ", "The local flags differ from the central flags", "archive-structure", U16(L.Local[0] + 6, 2));
        Bad("local-crc-differs", "Without a descriptor the local CRC-32 must equal the central one", "archive-structure", U32(L.Local[0] + 14, manifestCrc ^ 1));
        Bad("local-size-differs", "Without a descriptor the local uncompressed size must equal the central one", "archive-structure", U32(L.Local[0] + 22, manifestUsize + 1));
        Bad("descriptor-local-crc-different", "Under flag bit 3 a non-zero local CRC-32 that differs from the central one", "archive-structure", U32(L.Local[2] + 14, 0x12345678));
        Open("P02-descriptor-local-fields-equal", "Under flag bit 3 local CRC-32 and sizes equal to the central record are accepted (writers differ)", ["CP §10.1", "CP §17 C-7"],
            "pack-small", small, [U32(L.Local[2] + 14, readmeCrc), U32(L.Local[2] + 18, readmeCompressed), U32(L.Local[2] + 22, SmallText.Length)]);
        Bad("descriptor-crc-wrong", "A 12-byte descriptor whose CRC-32 differs from the central record", "archive-structure", U32(L.CentralStart - 12, readmeCrc ^ 1));
        Bad("descriptor-signature-damaged", "A 16-byte descriptor with a damaged signature matches neither form", "archive-structure", Set(L.Local[2] - 16, "504b0709"));
        Bad("descriptor-size-wrong", "A 16-byte descriptor whose uncompressed size differs from the central record", "archive-structure",
            U32(L.Local[2] - 4, Char("state-case").Length + 1));
        Bad("size-limit-one-entry", "A declared uncompressed size of 128 MiB + 1", "size-limit", U32(L.Central[2] + 24, 134_217_729));
        Open("P02-entry-limit", "Three entries with a lowered entry limit of 2", ["CP §10.1", "CP §13"], "pack-small", Error("entry-limit"), limits: Obj(("entries", 2L)));
        Open("P02-package-size-limit", "A package one byte larger than a lowered package size limit", ["CP §10.1", "CP §13"], "pack-small", Error("size-limit"),
            limits: Obj(("packageSize", L.Length - 1)));
        Open("P02-package-size-at-limit", "A package exactly at a lowered package size limit opens", ["CP §10.1", "CP §13"], "pack-small", small, limits: Obj(("packageSize", L.Length)));

        // separately written archives
        var guideZ = Z("characters/guide.acs", Char("state-case"), 8);
        string Separate(string name, params ZipEntry[] entries) => Archive(name, ZipWriter.Write([ManifestEntry(GuideManifest()), .. entries]).Bytes);
        Open("P02-descriptor-24-bytes", "A ZIP64 data descriptor (24 bytes) is not allowed", zip,
            Separate("pack-descriptor-24", new ZipEntry { Name = "characters/guide.acs", Data = Char("state-case"), Method = 8, Descriptor = 24 }), Error("archive-structure"));
        Open("P02-descriptor-without-flag", "Descriptor bytes after an entry without flag bit 3 are a gap", zip,
            Separate("pack-descriptor-without-flag", new ZipEntry { Name = "characters/guide.acs", Data = Char("state-case"), Method = 8,
                Gap = [.. Le32(0x08074b50), .. Le32(Crc32.Compute(Char("state-case"))), .. Le32((uint)Deflate.Encode(Char("state-case"), DeflateStyle.Fixed).Length), .. Le32((uint)Char("state-case").Length)] }),
            Error("archive-structure"));
        Open("P02-gap-between-entries", "Four unaccounted bytes between two entries", zip,
            Archive("pack-gap", ZipWriter.Write([new ZipEntry { Name = "characterpack.json", Data = Text(GuideManifest().ToText()), Method = 8, Gap = [0, 0, 0, 0] }, guideZ]).Bytes),
            Error("archive-structure"));
        Open("P02-zip64-extra-field", "A central record with a ZIP64 extra field", zip,
            Separate("pack-zip64-extra", new ZipEntry { Name = "characters/guide.acs", Data = Char("state-case"), Method = 8,
                CentralExtra = [0x01, 0x00, 0x08, 0x00, .. Le64((ulong)Char("state-case").Length)] }), Error("unsupported-archive-feature"));
        Open("P02-zip64-locator", "A ZIP64 end-of-central-directory locator before the end record", ["CP §10.1", "CP §2.3"],
            Archive("pack-zip64-locator", ZipWriter.Write([ManifestEntry(GuideManifest()), guideZ], beforeEnd: [.. Le32(0x07064b50), .. Le32(0), .. Le64(0), .. Le32(1)]).Bytes),
            Error("unsupported-archive-feature"));
        Open("P02-other-extra-fields-ignored", "Extra fields other than ZIP64 (local and central) are ignored", zip,
            Separate("pack-extra-fields", new ZipEntry { Name = "characters/guide.acs", Data = Char("state-case"), Method = 8,
                CentralExtra = [0x55, 0x54, 0x05, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00], LocalExtra = [0x75, 0x78, 0x0B, 0x00, 0x01, 0x04, 0xE8, 0x03, 0x00, 0x00, 0x04, 0xE8, 0x03, 0x00, 0x00] }),
            Opened(GuideManifest()));
        // An overlap: the outer stored entry contains a complete local header and data of the inner entry, whose central record points
        // inside the outer entry's data.
        byte[] innerData = Text("inner"), innerLocal = LocalHeader("docs/inner.txt", innerData);
        Open("P02-overlapping-entries", "An entry whose range lies inside another entry's data", ["CP §10.1"],
            Archive("pack-overlap", ZipWriter.Write([ManifestEntry(GuideManifest()), guideZ,
                Z("docs/outer.txt", [.. innerLocal, .. innerData]),
                new ZipEntry { Name = "docs/inner.txt", Data = innerData, CentralOnly = true, CentralOffsetOf = -3 }]).Bytes), Error("overlapping-entries"));
        var (basicBytes, B) = BasicArchive(BasicManifest());
        int quizCompressed = Deflate.Encode(Quiz, DeflateStyle.Fixed).Length;
        Open("P02-entry-overlaps-central-directory", "The last entry's compressed size reaches 10 bytes into the central directory", ["CP §10.1"], "pack-basic",
            Error("overlapping-entries"), [U32(B.Central[12] + 20, quizCompressed + 10), U32(B.Local[12] + 18, quizCompressed + 10)]);
        Open("P02-entry-runs-past-archive", "The last entry's compressed size 0x7FFFFF00 runs past the end of the archive: its range overlaps the central directory",
            ["CP §10.1"], "pack-basic", Error("overlapping-entries"), [U32(B.Central[12] + 20, 0x7FFFFF00), U32(B.Local[12] + 18, 0x7FFFFF00)]);
        // A complete local header that agrees with its central record, written inside that record's own extra field: bytes inside the
        // central directory are never a local header (row 10), whatever they contain.
        var (inCentralBytes, IC) = ZipWriter.Write([ManifestEntry(GuideManifest()), guideZ,
            new ZipEntry { Name = "docs/inner.txt", Data = innerData, CentralExtra = [.. innerLocal, .. innerData] }]);
        Open("P02-local-header-in-central-directory", "A central record pointing at a matching local header inside its own extra field (in the central directory)",
            ["CP §10.1"], Archive("pack-local-header-in-central-directory", inCentralBytes), Error("archive-structure"),
            [U32(IC.Central[2] + 42, IC.Central[2] + 46 + "docs/inner.txt".Length)]);
        Open("P02-total-size-limit", "Nine entries declaring 128 MiB each (1,152 MiB above the 1 GiB total)", ["CP §10.1", "CP §13"],
            Archive("pack-total-size", ZipWriter.Write([ManifestEntry(GuideManifest()), guideZ, .. Enumerable.Range(1, 9).Select(i =>
                new ZipEntry { Name = $"data/part{i}.bin", Data = Text("x"), Method = 8, UncompressedSizeOverride = 134_217_728 })]).Bytes), Error("size-limit"));
        Open("P02-manifest-inflation-fails", "A manifest whose DEFLATE stream is truncated cannot be read", ["CP §10.2", "CP §10.3"],
            Archive("pack-manifest-truncated", ZipWriter.Write([new ZipEntry { Name = "characterpack.json", Data = Text(GuideManifest().ToText()), Method = 8,
                Compressed = Deflate.Encode(Text(GuideManifest().ToText()), DeflateStyle.Fixed)[..40] }, guideZ]).Bytes), Error("decompression"));

        // a 12-byte descriptor whose CRC-32 equals the descriptor signature: only the 12-byte form matches and tiles
        byte[] png = PackMedia.Png(), odd = [.. png, .. Crc32.Forge(png, 0x08074b50)];
        var oddManifest = GuideManifest().With("resources", Items(Resource("odd", null, "image/png", "images/odd.png", odd)));
        string oddArchive = Archive("pack-descriptor-crc-signature", ZipWriter.Write([ManifestEntry(oddManifest), guideZ,
            new ZipEntry { Name = "images/odd.png", Data = odd, Method = 8, Descriptor = 12 }]).Bytes);
        Read("P02-descriptor-12-with-crc-equal-to-signature", "A 12-byte descriptor whose CRC-32 is 0x08074B50: the 12-byte form is the one that matches and tiles",
            ["CP §10.1", "CP §17 C-7"], oddArchive, [(R("resource", "odd"), Got("odd", null, "image/png", odd))]);

        // every way of storing an entry reads back
        var basic = BasicManifest();
        Read("P02-read-every-entry", "Stored, fixed-Huffman, two-block and stored-block DEFLATE entries, with and without descriptors, all read back", ["CP §10.2", "CP §12"], "pack-basic",
        [
            (R("character", "guide"), Got("guide", null, "acs2", Char("state-case"))),
            (R("script", "intro", "en"), Got("intro", "en", ScriptType, Text(IntroEn))),
            (R("script", "intro", "cs"), Got("intro", "cs", ScriptType, Text(IntroCs))),
            (R("resource", "preview"), Got("preview", null, "image/png", BasicPng)),
            (R("resource", "photo"), Got("photo", null, "image/jpeg", BasicJpeg)),
            (R("resource", "license"), Got("license", null, "text/markdown", License)),
            (R("resource", "hello", "en"), Got("hello", "en", "audio/wav", HelloEn)),
            (R("resource", "hello", "cs"), Got("hello", "cs", "audio/wav", HelloCs)),
            (R("resource", "welcome"), Got("welcome", null, "audio/mpeg", Welcome)),
            (R("resource", "notes", "cs"), Got("notes", "en", "text/plain", Notes)),
            (R("resource", "quiz"), Got("quiz", null, "application/json", Quiz)),
        ]);

        // V-5: bounded inflation (§10.2 step 1); each read is followed by a good entry of the same package (C-9)
        Damaged();
        foreach (var (suffix, id, title) in new[]
        {
            ("truncated-stream", "truncated", "The input ends before the final DEFLATE block has ended"),
            ("trailing-bytes-after-final-block", "trailing", "Three bytes follow the final DEFLATE block inside the entry"),
            ("bomb-stopped-at-declared-size", "bomb", "200,000 bytes of output for a declared size of 100: stopped at the declared size"),
            ("reserved-block-type", "malformed", "A block of the reserved type 3"),
            ("stored-block-length-check", "badstored", "A stored DEFLATE block whose NLEN is not the complement of LEN"),
            ("output-shorter-than-declared", "short", "The stream ends correctly after 100 bytes; 120 are declared"),
        })
            Read("P02-inflate-" + suffix, title + " (decompression); the next entry still reads", ["CP §10.2", "CS §20 V-5", "CP §17 C-9"], "pack-damaged",
                [(R("resource", id), Error("decompression")), (R("resource", "fine"), Got("fine", null, "text/plain", DamagedFine))]);

        // Incomplete Huffman codes (CP §10.2 exact terms, §2.3): each stream decodes "aba" if the incomplete code is not checked. A
        // dynamic final block: HLIT 0, HDIST 1 or 0, every code-length code length given; 'a' and 'b' and 256 get the lengths shown.
        byte[] aba = Text("aba"), codesFine = DamagedFine;
        byte[] incompleteLiterals = Convert.FromHexString("05E1810900300CC330DC6AFF7F842524");  // 'a' 2, 'b' 2, 256 2; distances 1, 1
        byte[] incompleteDistances = Convert.FromHexString("05E0810900300CC330DC2AFF7F842D03"); // 'a' 1, 'b' 2, 256 2; one distance code of length 2
        var codesManifest = Manifest("org.example.codes", "Codes", Items(Character("guide", "characters/guide.acs", Char("state-case"), GuideGuid)), resources: Items(
            Resource("literals", null, "text/plain", "docs/literals.txt", aba), Resource("distances", null, "text/plain", "docs/distances.txt", aba),
            Resource("fine", null, "text/plain", "docs/fine.txt", codesFine)));
        string codes = Archive("pack-incomplete-codes", ZipWriter.Write([ManifestEntry(codesManifest), Z("characters/guide.acs", Char("state-case"), 8),
            new ZipEntry { Name = "docs/literals.txt", Data = aba, Method = 8, Compressed = incompleteLiterals },
            new ZipEntry { Name = "docs/distances.txt", Data = aba, Method = 8, Compressed = incompleteDistances },
            Z("docs/fine.txt", codesFine, 8)]).Bytes);
        foreach (var (suffix, id, title) in new[]
        {
            ("incomplete-literal-length-code", "literals", "A dynamic block whose literal/length code is incomplete (three codes of length 2)"),
            ("incomplete-distance-code", "distances", "A dynamic block whose distance code is incomplete (one code of length 2)"),
        })
            Read("P02-inflate-" + suffix, title + " (decompression), although the data decodes without the missing codes; the next entry still reads",
                ["CP §10.2", "CP §2.3", "CS §20 V-5"], codes,
                [(R("resource", id), Error("decompression")), (R("resource", "fine"), Got("fine", null, "text/plain", codesFine))]);
    }

    static byte[] Le32(uint v) { var b = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(b, v); return b; }
    static byte[] Le64(ulong v) { var b = new byte[8]; BinaryPrimitives.WriteUInt64LittleEndian(b, v); return b; }
    static byte[] LocalHeader(string name, byte[] data)
    {
        byte[] n = System.Text.Encoding.ASCII.GetBytes(name);
        return [.. Le32(0x04034b50), 20, 0, 0, 0, 0, 0, 0, 0, 0x21, 0, .. Le32(Crc32.Compute(data)), .. Le32((uint)data.Length), .. Le32((uint)data.Length),
            (byte)n.Length, 0, 0, 0, .. n];
    }

    // ================================================================== the damaged package (P02 V-5, P04)
    static readonly byte[] DamagedFine = Text("This entry is intact.\n");
    static readonly byte[] DamagedText = Text(string.Concat(Enumerable.Range(0, 12).Select(i => $"Line {i}: the quick brown fox jumps over the lazy dog.\n")));
    static void Damaged()
    {
        if (archives.ContainsKey("pack-damaged")) return;
        byte[] full = Deflate.Encode(DamagedText, DeflateStyle.Fixed), shortData = DamagedText[..100], bomb = new byte[200_000];
        byte[] storedBlock = [0x01, 0x05, 0x00, 0xFF, 0xFF, .. Text("hello")];     // NLEN must be 0xFFFA
        var resources = new List<(JObj Item, ZipEntry Entry)>
        {
            (Resource("truncated", null, "text/plain", "docs/truncated.txt", DamagedText), new() { Name = "docs/truncated.txt", Data = DamagedText, Method = 8, Compressed = full[..(full.Length / 2)] }),
            (Resource("trailing", null, "text/plain", "docs/trailing.txt", DamagedText), new() { Name = "docs/trailing.txt", Data = DamagedText, Method = 8, Compressed = [.. full, 0, 0, 0] }),
            (Resource("bomb", null, "text/plain", "docs/bomb.txt", bomb[..100]), new() { Name = "docs/bomb.txt", Data = bomb, Method = 8, UncompressedSizeOverride = 100, CrcOverride = Crc32.Compute(bomb.AsSpan(0, 100)) }),
            (Resource("malformed", null, "text/plain", "docs/malformed.txt", DamagedText), new() { Name = "docs/malformed.txt", Data = DamagedText, Method = 8, Compressed = [0x07, 0x00, 0x00, 0x00] }),
            (Resource("badstored", null, "text/plain", "docs/badstored.txt", Text("hello")), new() { Name = "docs/badstored.txt", Data = Text("hello"), Method = 8, Compressed = storedBlock }),
            (Resource("short", null, "text/plain", "docs/short.txt", shortData).With("size", 120), new() { Name = "docs/short.txt", Data = shortData, Method = 8, UncompressedSizeOverride = 120 }),
            (Resource("crc", null, "text/plain", "docs/crc.txt", DamagedText), new() { Name = "docs/crc.txt", Data = DamagedText, Method = 8, CrcOverride = Crc32.Compute(DamagedText) ^ 0x00000100 }),
            (Resource("hash", null, "text/plain", "docs/hash.txt", DamagedText).With("sha256", Sha256(DamagedFine)), new() { Name = "docs/hash.txt", Data = DamagedText, Method = 8 }),
            (Resource("notpng", null, "image/png", "images/notpng.png", DamagedFine), new() { Name = "images/notpng.png", Data = DamagedFine }),
            (Resource("fine", null, "text/plain", "docs/fine.txt", DamagedFine), new() { Name = "docs/fine.txt", Data = DamagedFine, Method = 8 }),
        };
        var m = Manifest("org.example.damaged", "Damaged", Items(
            Character("guide", "characters/guide.acs", Char("state-case"), GuideGuid),
            Character("broken", "characters/broken.acs", Char("duplicate-state")),
            Character("impostor", "characters/impostor.acs", Char("state-case"), "a5b2c3d4-0000-4000-8000-000000000bad")),
            resources: resources.Select(r => (object?)r.Item).ToList());
        Archive("pack-damaged", ZipWriter.Write([ManifestEntry(m), Z("characters/guide.acs", Char("state-case"), 8), Z("characters/broken.acs", Char("duplicate-state"), 8),
            Z("characters/impostor.acs", Char("state-case")), .. resources.Select(r => r.Entry)]).Bytes);
        damagedManifest = m;
    }
    static JObj damagedManifest = null!;

    // ================================================================== P03 security (§6.1, §10.1, §10.3, §14)
    static void Security()
    {
        string[] paths = ["CP §6.1", "CP §10.1"];
        var (_, L) = SmallArchive(); var small = Opened(SmallManifest());
        // A package whose extra entry has the given name (declared as a text resource when the name is a valid path).
        string Named(string archive, string name, byte[]? data = null)
            => Archive(archive, ZipWriter.Write([ManifestEntry(GuideManifest()), Z("characters/guide.acs", Char("state-case"), 8), Z(name, data ?? Notes)]).Bytes);
        foreach (var (suffix, name, title) in new[]
        {
            ("parent-segment", "../notes.txt", "A parent reference at the start"),
            ("inner-parent-segment", "docs/../notes.txt", "A parent reference inside the path"),
            ("current-segment", "docs/./notes.txt", "A . segment"),
            ("absolute", "/docs/notes.txt", "An absolute path"),
            ("empty-segment", "docs//notes.txt", "An empty segment"),
            ("backslash", "docs\\notes.txt", "A backslash separator"),
            ("drive-letter", "c:/notes.txt", "A drive letter"),
            ("uppercase", "Docs/notes.txt", "An uppercase letter"),
            ("space", "docs/my notes.txt", "A space"),
            ("non-ascii", "docs/poznámky.txt", "A non-ASCII letter (UTF-8 name)"),
            ("hidden-file", ".hidden", "A segment starting with ."),
            ("ds-store", ".DS_Store", "Archive-tool debris .DS_Store"),
            ("macosx-folder", "__MACOSX/docs/._notes.txt", "Archive-tool debris __MACOSX/"),
            ("trailing-dot", "docs/notes.", "A segment ending with ."),
            ("device-con", "docs/con.txt", "The device name con before the first ."),
            ("device-aux-no-extension", "docs/aux", "The device name aux"),
            ("device-nul-double-extension", "docs/nul.tar.gz", "The device name nul with two extensions"),
            ("device-com1", "docs/com1.md", "The device name com1"),
            ("device-lpt9-folder", "lpt9/notes.txt", "The device name lpt9 as a folder"),
            ("segment-65-characters", "docs/" + new string('a', 61) + ".txt", "A segment of 65 characters"),
            ("nine-segments", "a/b/c/d/e/f/g/h/notes.txt", "Nine segments"),
            ("path-201-bytes", string.Join('/', Enumerable.Repeat(new string('p', 63), 3)) + "/ppppp.txt", "A path of 201 bytes"),
        })
            Open("P03-invalid-path-" + suffix, title + " (invalid-path)", paths, Named("pack-name-" + suffix, name), Error("invalid-path"));
        Open("P03-directory-entry-with-data", "A directory entry (name ending in /) with data", paths, Named("pack-name-directory-with-data", "docs/"), Error("invalid-path"));

        // valid names, declared: opens
        string seg64 = new string('b', 60) + ".txt", path200 = string.Join('/', Enumerable.Repeat(new string('q', 63), 3)) + "/qqqq.txt";
        string[] valid = ["docs/console.txt", "docs/com10.txt", "docs/a..b.txt", "docs/_x-.txt", "docs/" + seg64, "a/b/c/d/e/f/g/notes.txt", path200, "docs/con-tents.txt", "auxiliary/x.txt"];
        if (path200.Length != 200 || seg64.Length != 64) throw new InvalidOperationException("Path length construction");
        var vm = GuideManifest().With("resources", valid.Select((v, i) => (object?)Resource($"r{i}", null, "text/plain", v, Notes)).ToList());
        var ventries = new List<ZipEntry> { ManifestEntry(vm), Z("characters/guide.acs", Char("state-case"), 8), Z("docs/", []) };
        ventries.AddRange(valid.Select(v => Z(v, Notes, 8)));
        Open("P03-valid-paths", "Valid paths: device-like names that are not device names, .. inside a segment, 64-character segments, 8 segments, 200 bytes, a directory entry",
            paths, Archive("pack-names-valid", ZipWriter.Write(ventries).Bytes), Opened(vm));

        // Unix file types
        void Mode(string suffix, string title, uint attributes, ushort madeBy, object? expected)
            => Open("P03-" + suffix, title, ["CP §10.1"], "pack-small", expected, [U16(L.Central[2] + 4, madeBy), U32(L.Central[2] + 38, attributes)]);
        Mode("unix-symbolic-link", "A Unix symbolic link (mode 0120777)", 0xA1FF0000, UnixMadeBy, Error("symlink"));
        Mode("unix-character-device", "A Unix character device (mode 020644)", 0x21A40000, UnixMadeBy, Error("invalid-entry"));
        Mode("unix-block-device", "A Unix block device (mode 060644)", 0x61A40000, UnixMadeBy, Error("invalid-entry"));
        Mode("unix-fifo", "A Unix FIFO (mode 010644)", 0x11A40000, UnixMadeBy, Error("invalid-entry"));
        Mode("unix-socket", "A Unix socket (mode 0140755)", 0xC1ED0000, UnixMadeBy, Error("invalid-entry"));
        Mode("unix-regular-file", "A Unix regular file (mode 0100644) is accepted", UnixFile, UnixMadeBy, small);
        Mode("unix-type-unset", "Host 3 with no file type bits is accepted", 0x01A40000, UnixMadeBy, small);
        // The file type is read under every host (CP §10.1 row 6): ditto (macOS) makes a symbolic link from these bits under host 0.
        Mode("dos-host-attributes-not-interpreted", "Symbolic-link bits under host 0 (MS-DOS) are a symbolic link too (the file type is read under every host)", 0xA1FF0000, 20, Error("symlink"));

        // duplicates and collisions
        Open("P03-duplicate-entry", "Two central records with the same name", ["CP §10.1"],
            Archive("pack-duplicate-entry", ZipWriter.Write([ManifestEntry(GuideManifest()), Z("characters/guide.acs", Char("state-case"), 8), Z("characters/guide.acs", Char("state-case"))]).Bytes),
            Error("duplicate-entry"));
        Open("P03-path-collision-file-and-folder", "A file docs and a file docs/notes.txt", ["CP §10.1"],
            Archive("pack-collision-file", ZipWriter.Write([ManifestEntry(GuideManifest()), Z("characters/guide.acs", Char("state-case"), 8), Z("docs", Notes), Z("docs/notes.txt", Notes)]).Bytes),
            Error("path-collision"));
        Open("P03-path-collision-directory-entry", "A directory entry docs/ and a file docs", ["CP §10.1"],
            Archive("pack-collision-directory", ZipWriter.Write([ManifestEntry(GuideManifest()), Z("characters/guide.acs", Char("state-case"), 8), Z("docs/", []), Z("docs", Notes)]).Bytes),
            Error("path-collision"));
        Open("P03-path-collision-manifest-folder", "A file characterpack.json/x makes the manifest name a folder", ["CP §10.1"],
            Archive("pack-collision-manifest", ZipWriter.Write([ManifestEntry(GuideManifest()), Z("characters/guide.acs", Char("state-case"), 8), Z("characterpack.json/x.txt", Notes)]).Bytes),
            Error("path-collision"));

        // undeclared entries and signatures/
        Open("P03-undeclared-entry-in-subfolder", "An undeclared entry deep in a folder (1.0)", ["CP §10.3"], Named("pack-undeclared-deep", "extras/a/b/notes.txt"), Error("undeclared-entry"));
        Open("P03-signatures-entry-in-1-0", "An entry under signatures/ in a 1.0 package", ["CP §6.1", "CP §10.3", "CP §17 C-5"], Named("pack-signatures-10", "signatures/pack.sig"), Error("reserved-path"));
        Open("P03-signatures-declared-path", "A resource declared under signatures/", ["CP §6.1", "CP §10.3"],
            ManifestVariant("pack-signatures-declared", m => m.With("resources", Items(Resource("sig", null, "text/plain", "signatures/notes.txt", Notes))),
                new() { ["signatures/notes.txt"] = Notes }), Error("reserved-path"));
        Open("P03-manifest-path-traversal", "A manifest path with a parent reference", ["CP §6.1", "CP §10.3"],
            ManifestVariant("pack-manifest-path-traversal", m => m.With("resources", Items(Resource("n", null, "text/plain", "docs/../notes.txt", Notes)))), Error("manifest-invalid"));
        var newer = GuideManifest().With("characterpack", "1.1");
        byte[] sig = Text("signature placeholder"), thing = Text("data for a newer reader");
        string newerArchive = Archive("pack-newer-undeclared", ZipWriter.Write([ManifestEntry(newer), Z("characters/guide.acs", Char("state-case"), 8),
            Z("signatures/pack.sig", sig), Z("extras/thing.bin", thing, 8)]).Bytes);
        Open("P03-newer-minor-undeclared-entries", "Undeclared entries of a 1.1 package (also under signatures/) are warnings", ["CP §14", "CP §17 C-5"], newerArchive,
            Opened(newer, Warn("undeclared-entry", "extras/thing.bin"), Warn("undeclared-entry", "signatures/pack.sig")));
        Open("P03-newer-minor-undeclared-invalid-path", "An undeclared entry of a 1.1 package must still be a valid path", ["CP §14", "CP §10.1"],
            Archive("pack-newer-undeclared-bad-name", ZipWriter.Write([ManifestEntry(newer), Z("characters/guide.acs", Char("state-case"), 8), Z("Extras/Thing.bin", thing)]).Bytes),
            Error("invalid-path"));
        Open("P03-newer-minor-signatures-declared", "A declared path under signatures/ is an error in a 1.1 package too", ["CP §6.1", "CP §14"],
            Variant("pack-newer-signatures-declared", newer.With("resources", Items(Resource("sig", null, "text/plain", "signatures/notes.txt", Notes))),
                new() { ["characters/guide.acs"] = Char("state-case"), ["signatures/notes.txt"] = Notes }), Error("reserved-path"));
        Validate("P03-newer-minor-undeclared-content", "content validation inflates undeclared entries of a newer minor version and checks their CRC-32", ["CP §14", "CP §12.1"],
            newerArchive, "content", Checker10, "valid", [W("undeclared-entry", "extras/thing.bin"), W("undeclared-entry", "signatures/pack.sig")]);
        // the CRC-32 of the undeclared entry is wrong in both records: structure passes, content fails
        var newerBad = ZipWriter.Write([ManifestEntry(newer), Z("characters/guide.acs", Char("state-case"), 8), Z("signatures/pack.sig", sig),
            new ZipEntry { Name = "extras/thing.bin", Data = thing, Method = 8, CrcOverride = Crc32.Compute(thing) ^ 1 }]).Bytes;
        Validate("P03-newer-minor-undeclared-crc", "An undeclared entry of a newer minor version with a wrong CRC-32 fails content validation", ["CP §14", "CP §10.2"],
            Archive("pack-newer-undeclared-crc", newerBad), "content", Checker10, "invalid",
            [E("decompression", "extras/thing.bin"), W("undeclared-entry", "extras/thing.bin"), W("undeclared-entry", "signatures/pack.sig")]);
    }
}
