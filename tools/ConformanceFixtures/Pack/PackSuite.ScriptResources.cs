using static CharacterRuntime.Conformance.Canonical;
using Map = System.Collections.Generic.SortedDictionary<string, object?>;

namespace CharacterRuntime.Conformance.Fixtures.Pack;

public static partial class PackSuite
{
    // ================================================================== P07 script resources through the pack bridge (§9, §12.2)
    /// <summary>One resource variant of the P07 archives: the bytes and the declared <c>durationMs</c> (MP3 only).</summary>
    sealed record ResourceVariant(string Id, string? Language, string Type, string Path, byte[] Bytes, int? DurationMs = null);

    /// <summary>The script every P07 variant runs (CS §8.1, §10.3): it loads the package's character, raises the two texts it reads with
    /// <c>LoadResString</c>, shows the character at once (RT §10 <c>fast</c>) and speaks with the MP3 it gets from <c>LoadResource</c>.
    /// Statement ids (CS §16.1): 0 <c>Set</c>, 1 <c>RaiseEvent Said</c>, 2 <c>Show</c>, 3 <c>Speak</c>, 4 <c>RaiseEvent Done</c>.</summary>
    static byte[] StoryScript(string variant) => Text($"""
        Version 1.0
        ' {variant}
        Event Said(ByVal Greeting As String, ByVal Title As String)
        Event Done()
        Dim A As Character

        Public Sub Main()
            Set A = LoadCharacter("guide")
            RaiseEvent Said(LoadResString("greeting"), LoadResString("title"))
            A.Show True
            A.Speak "Ahoj", Audio:=LoadResource("voice")
            RaiseEvent Done()
        End Sub

        """.Replace("\r\n", "\n", StringComparison.Ordinal));

    static void ScriptResources()
    {
        string[] rules = ["CP §9", "CP §12.1", "CP §12.2", "CS §10.3"];
        // MPEG-1 Layer III frames of exactly 36 ms (Mp3Mpeg1): 25 = 900 ms, 50 = 1,800 ms, 75 = 2,700 ms, each a multiple of the runtime
        // character's 100 ms frames, so the speech ends on a frame boundary.
        var greeting = new ResourceVariant("greeting", null, "text/plain", "docs/greeting.txt", Text("Hi (neutral)"));
        var greetingEn = new ResourceVariant("greeting", "en", "text/plain", "docs/en/greeting.txt", Text("Hello"));
        var title = new ResourceVariant("title", null, "text/plain", "docs/title.txt", Text("Story (neutral)"));
        var titleEn = new ResourceVariant("title", "en", "text/plain", "docs/en/title.txt", Text("The story"));
        var titleCs = new ResourceVariant("title", "cs", "text/plain", "docs/cs/title.txt", Text("Příběh"));
        var voice = new ResourceVariant("voice", null, "audio/mpeg", "audio/voice.mp3", Mp3Mpeg1(50), 1800);
        var voiceEn = new ResourceVariant("voice", "en", "audio/mpeg", "audio/en/voice.mp3", Mp3Mpeg1(25), 900);
        byte[] story = StoryScript("cs"), regional = StoryScript("cs-CZ"), neutralStory = StoryScript("neutral");
        ResourceVariant[] all = [greeting, greetingEn, title, titleEn, titleCs, voice, voiceEn];
        ScriptArchive("pack-script-resources", "org.example.script-resources", ["en", "cs", "cs-CZ"],
            [("story", "cs", "scripts/cs/story.charscript", story), ("story-regional", "cs-CZ", "scripts/cs-cz/story-regional.charscript", regional),
             ("story-neutral", null, "scripts/story-neutral.charscript", neutralStory)], all);

        // Every resource has a language-neutral variant but none in cs: a cs variant gets the neutral greeting and voice and its own title,
        // whatever the host prefers (CP §9, Scripts from a package). Before the clarification the SDK bridges put the host's preferences
        // (or the package's languages) after L, so en won before the neutral variant.
        ResourceVariant[] localized = [greeting, titleCs, voice];
        Story("P07-localized-default-preferences", "A cs script without host preferences: cs, then the neutral variant; the package's languages do not apply",
            rules, "pack-script-resources", "story", null, "cs", localized, localized, [.. Resolve(localized), null], extra: "nothing");
        Story("P07-localized-host-cs", "A cs script with host preferences [cs]", rules, "pack-script-resources", "story", ["cs"], "cs", localized, localized,
            Resolve(localized));
        Story("P07-localized-host-cs-en", "A cs script with host preferences [cs, en]: the host's en never comes before the neutral variant", rules,
            "pack-script-resources", "story", ["cs", "en"], "cs", localized, localized, Resolve(localized));
        Story("P07-localized-host-en", "A cs script (the only variant) with host preferences [en]: the host's preferences select the script, not its resources",
            rules, "pack-script-resources", "story", ["en"], "cs", localized, localized, Resolve(localized));
        Story("P07-localized-host-de", "A cs script with host preferences [de]", rules, "pack-script-resources", "story", ["de"], "cs", localized, localized,
            Resolve(localized));
        // cs-CZ: an exact match is looked for first, then the tag shortened to cs (CP §9 step 1); greeting and voice fall back to neutral.
        Story("P07-localized-regional", "A cs-CZ script: title shortened to cs, greeting and voice neutral", rules, "pack-script-resources",
            "story-regional", null, "cs-CZ", localized, localized, Resolve(localized));
        // A language-neutral script uses the host's preferences, or the package's languages when there are none (CP §9); validation sees
        // every resource variant (CP §12.1).
        ResourceVariant[] english = [greetingEn, titleEn, voiceEn], czech = [greeting, titleCs, voice];
        Story("P07-neutral-default-preferences", "A language-neutral script without host preferences: the package's languages (en first)", rules,
            "pack-script-resources", "story-neutral", null, null, all, english, Resolve(english));
        Story("P07-neutral-host-cs", "A language-neutral script with host preferences [cs]: cs, then neutral", rules, "pack-script-resources",
            "story-neutral", ["cs"], null, all, czech, Resolve(czech));
        Story("P07-neutral-host-de-cs-cz", "A language-neutral script with host preferences [de, cs-CZ]: cs-CZ shortened to cs, then neutral", rules,
            "pack-script-resources", "story-neutral", ["de", "cs-CZ"], null, all, czech, Resolve(czech));
        Validate("P07-validate-deep", "deep validation of the script-resources package: every variant's references resolve", ["CP §12.1"],
            "pack-script-resources", "deep", Checker10, "valid", []);

        // Without a neutral variant step 3 decides: the first of the package's languages that has a variant (de), never the host's en.
        var greetingDe = new ResourceVariant("greeting", "de", "text/plain", "docs/de/greeting.txt", Text("Hallo"));
        var titleDe = new ResourceVariant("title", "de", "text/plain", "docs/de/title.txt", Text("Die Geschichte"));
        var voiceDe = new ResourceVariant("voice", "de", "audio/mpeg", "audio/de/voice.mp3", Mp3Mpeg1(75), 2700);
        ResourceVariant[] noNeutral = [greetingDe, greetingEn, titleDe, titleEn, titleCs, voiceDe, voiceEn];
        ScriptArchive("pack-script-resources-no-neutral", "org.example.script-resources-no-neutral", ["de", "en", "cs"],
            [("story", "cs", "scripts/cs/story.charscript", story)], noNeutral);
        ResourceVariant[] stepThree = [greetingDe, titleCs, voiceDe];
        Story("P07-no-neutral-host-en", "No neutral variant, package languages [de, en, cs], host preferences [en]: a cs script gets de (step 3), not en",
            rules, "pack-script-resources-no-neutral", "story", ["en"], "cs", stepThree, stepThree, Resolve(stepThree));
        Story("P07-no-neutral-default-preferences", "No neutral variant and no host preferences: de (step 3)", rules, "pack-script-resources-no-neutral",
            "story", null, "cs", stepThree, stepThree, Resolve(stepThree));
        Validate("P07-validate-deep-no-neutral", "deep validation of the package without neutral variants", ["CP §12.1"],
            "pack-script-resources-no-neutral", "deep", Checker10, "valid", []);
    }

    static void ScriptArchive(string name, string packageId, string[] languages, (string Id, string? Language, string Path, byte[] Bytes)[] scripts, ResourceVariant[] resources)
    {
        var data = new Dictionary<string, byte[]> { ["characters/guide.acs"] = Char("runtime") };
        foreach (var s in scripts) data[s.Path] = s.Bytes;
        foreach (var r in resources) data[r.Path] = r.Bytes;
        var manifest = Manifest(packageId, "Script resources", Items(Character("guide", "characters/guide.acs", Char("runtime"))),
            scripts: [.. scripts.Select(s => (object?)Script(s.Id, s.Language, s.Path, s.Bytes, "Main"))],
            resources: [.. resources.Select(r => (object?)Resource(r.Id, r.Language, r.Type, r.Path, r.Bytes, r.DurationMs))],
            languages: [.. languages.Cast<object?>()]);
        Variant(name, manifest, data);
    }

    /// <summary>A <c>pack-script-resources</c> fixture (CF §14.5). <paramref name="environment"/> is the set of variants deep validation
    /// describes for the script variant (CP §12.1); <paramref name="resolved"/> what the resolver returns for greeting, title and voice
    /// (and <paramref name="extra"/>, an id the package does not have); the run speaks the resolved voice for its declared duration.</summary>
    static void Story(string id, string title, string[] rules, string archive, string script, string[]? languages, string? language,
        ResourceVariant[] environment, ResourceVariant[] running, Map?[] resolved, string? extra = null)
    {
        // CF §14.5: a localized variant resolves exactly what validation describes for it (CP §9, §12.1).
        if (language != null && !environment.SequenceEqual(running)) throw new InvalidOperationException(id + ": a localized variant's environment and resolution differ.");
        var input = ArchiveInput(archive);
        input["script"] = script;
        if (languages != null) input["languages"] = ListOf(languages);
        input["resources"] = extra == null ? List("greeting", "title", "voice") : List("greeting", "title", "voice", extra);
        input["run"] = Obj(("advance", 3000L));
        var environmentRecords = environment.OrderBy(v => v.Id, StringComparer.Ordinal).ThenBy(v => v.Language != null).ThenBy(v => v.Language, StringComparer.Ordinal)
            .Select(v => (object?)Obj(("id", v.Id), ("language", v.Language), ("type", v.Type), ("durationMs", v.DurationMs is int ms ? (long)ms : null))).ToList();
        var voice = running.Single(v => v.Id == "voice");
        Add(id, "pack-script-resources", title, rules, input, Obj(("language", language), ("environment", environmentRecords),
            ("resources", resolved.Cast<object?>().ToList()),
            ("run", StoryRun(Utf8Text(running.Single(v => v.Id == "greeting")), Utf8Text(running.Single(v => v.Id == "title")), voice.DurationMs!.Value))));
    }

    static string Utf8Text(ResourceVariant v) => new System.Text.UTF8Encoding(false, true).GetString(v.Bytes);

    static Map?[] Resolve(ResourceVariant[] variants) => [.. variants.Select(v => (Map?)Obj(("id", v.Id), ("language", v.Language), ("type", v.Type),
        ("durationMs", v.DurationMs is int ms ? (long)ms : null), ("sha256", Sha256(v.Bytes))))];

    /// <summary>The script events of the run (CF §13.5), derived by hand. At 0: the start, <c>Said</c> with the two texts, the fast Show
    /// (request 1 of the loaded character, which is visible at once and completes at once, RT §10) and the submission of the speech
    /// (request 2). MP3 speech lasts exactly <c>durationMs</c> (CP §8.1, RT §16.5); the Speak request ends when the character has left its
    /// Speaking animation through the release exit, one 100 ms frame later (CS §8.3, RT §4.1; as in S16-mp3-speech); <c>Done</c> and the
    /// end of the execution follow at that time.</summary>
    static Map StoryRun(string greeting, string title, int durationMs)
    {
        long end = (durationMs + 100) * 1000L;
        static List<object?> S(string s) => List("String", s);
        var script = List(
            Obj(("t", 0L), ("type", "script-started"), ("execution", 1L), ("entry", "Main"), ("arguments", List())),
            Obj(("t", 0L), ("type", "script-raised"), ("execution", 1L), ("event", "Said"), ("arguments", List(S(greeting), S(title)))),
            Obj(("t", 0L), ("type", "script-submitted"), ("execution", 1L), ("statement", 2L), ("agent", "guide"), ("request", 1L)),
            Obj(("t", 0L), ("type", "script-request-ended"), ("execution", 1L), ("agent", "guide"), ("request", 1L), ("status", "completed"), ("code", null)),
            Obj(("t", 0L), ("type", "script-submitted"), ("execution", 1L), ("statement", 3L), ("agent", "guide"), ("request", 2L)),
            Obj(("t", end), ("type", "script-request-ended"), ("execution", 1L), ("agent", "guide"), ("request", 2L), ("status", "completed"), ("code", null)),
            Obj(("t", end), ("type", "script-raised"), ("execution", 1L), ("event", "Done"), ("arguments", List())),
            Obj(("t", end), ("type", "script-ended"), ("execution", 1L), ("status", "completed"), ("error", null)));
        return Obj(("script", script), ("executions", List(Obj(("execution", 1L), ("entry", "Main"), ("status", "completed"), ("error", null)))));
    }
}
