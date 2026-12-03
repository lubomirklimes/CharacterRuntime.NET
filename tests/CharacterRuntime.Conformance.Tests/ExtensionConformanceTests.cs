using System.Security.Cryptography;
using System.Text;
using CharacterRuntime.Conformance.Fixtures;
using Xunit;
using static CharacterRuntime.Conformance.Tests.ConformanceSuiteTests;
using Map = System.Collections.Generic.IReadOnlyDictionary<string, object?>;

namespace CharacterRuntime.Conformance.Tests;

/// <summary>The suite's growth after runtime-1.0 (Conformance.md §4.1, §10): the baseline C1–C14 is unchanged except for the 14F.1 mouth-cue
/// correction of C10-balloon-wrap-and-scroll (Runtime.md §15.3; digest a4a3d5af393b5b75080afd2358dee28be5d812adb16122c7ada3376acd0e7510 before
/// it) and the exit-cycle time correction of C14-exit-path-limit (Runtime.md §6; digest
/// 05487d93fbadd80dbce423ee9569382a6daead572cd44b1813e1acf072231ccf before it), and the extension groups
/// C15–C17 (R1 timed wait, R2 scheduling query, R3 encoded recorded speech) carry expectations derived by hand from Runtime.md.</summary>
public sealed class ExtensionConformanceTests
{
    const string Runtime10Digest = "9c0f5d4dda9b8fb821fe5c079517816471fc1d15201810abf4230e733b6cb320";
    /// <summary>SHA-256 over "&lt;id&gt; &lt;SHA-256 of the fixture file&gt;\n" (ordinal id order, LF line ends) of the 371 C1–C14 fixture
    /// files: as first published (e47ee9a61cc898535e86f3f498c9057dd93bb5871b4d9483bab02cddb066a172) except for the corrected mouth events of
    /// C10-balloon-wrap-and-scroll (Runtime.md §15.3) and the corrected exit-cycle time of C14-exit-path-limit (Runtime.md §6).</summary>
    const string Runtime10Files = "2525588338d149248dc7ad0623b3fe3dfeea37c938fdff889949245d22083e74";

    static ConformanceManifest Manifest() => ConformanceManifest.Parse(Read(ConformanceManifest.FileName));
    static IEnumerable<Map> Requests(string id) => ((IEnumerable<object?>)Expected(id)["requests"]!).Cast<Map>();
    static Map Request(string id, long request, string agent = "a") => Requests(id).Single(r => (long)r["id"]! == request && (string)r["agent"]! == agent);
    static (long? Started, long? Ended) Span(string id, long request, string agent = "a")
    { var r = Request(id, request, agent); return ((r["started"] as long?) / 1000, (r["ended"] as long?) / 1000); }
    static IEnumerable<Map> Calls(string id, string op) => ((IEnumerable<object?>)Expected(id)["calls"]!).Cast<Map>().Where(c => (string)c["op"]! == op);
    static long?[] Due(string id) => Calls(id, "nextDue").Select(c => c["result"] is long v ? v / 1000 : (long?)null).ToArray();
    static IEnumerable<Map> Audio(string id) => ((IEnumerable<object?>)Expected(id)["audio"]!).Cast<Map>();

    [Fact]
    public void TheBaselineRuntime10IsUnchanged()
    {
        var manifest = Manifest();
        var baseline = Assert.Single(manifest.Baselines);
        Assert.Equal(("runtime-1.0", 371, Runtime10Digest), (baseline.Name, baseline.Fixtures, baseline.SuiteSha256));
        Assert.Equal(Enumerable.Range(1, 14).Select(g => "C" + g), baseline.Groups);
        Assert.Equal((Runtime10Digest, 371), manifest.DigestOf(baseline.Groups));
        Assert.Equal(FixtureSuite.Runtime10, baseline with { Groups = FixtureSuite.Runtime10.Groups });
        // The files themselves, byte for byte.
        var files = manifest.Fixtures.Where(f => baseline.Groups.Contains(SuiteBaseline.GroupOf(f.Id)))
            .Select(f => (f.Id, Sha: Canonical.Sha256(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Read(f.File)).Replace("\r\n", "\n")))))
            .OrderBy(f => f.Id, StringComparer.Ordinal);
        Assert.Equal(Runtime10Files, Canonical.Sha256(Encoding.UTF8.GetBytes(string.Concat(files.Select(f => f.Id + " " + f.Sha + "\n")))));
        // The result file reports the baseline with its own digests.
        var result = (Map)Canonical.Parse(Suite.Value.ToJson())!;
        var reported = (Map)((Map)result["baselines"]!)["runtime-1.0"]!;
        Assert.Equal((Runtime10Digest, Runtime10Digest, 371L, 371L),
            ((string)reported["suiteSha256"]!, (string)reported["expectedSuiteSha256"]!, (long)reported["passed"]!, (long)reported["total"]!));
    }

    [Fact]
    public void TheSuiteGrewByTheExtensionGroupsOnly()
    {
        var manifest = Manifest();
        var byGroup = manifest.Fixtures.GroupBy(f => SuiteBaseline.GroupOf(f.Id)).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(17, byGroup.Count);
        Assert.Equal(371, Enumerable.Range(1, 14).Sum(g => byGroup["C" + g]));
        Assert.All(new[] { "C15", "C16", "C17" }, g => Assert.True(byGroup[g] >= 10, g));
        Assert.Equal(manifest.SuiteSha256, Manifest().DigestOf(byGroup.Keys.ToArray()).Sha256);
    }

    [Fact]
    public void AManifestWhoseBaselineNoLongerMatchesIsInvalid()
    {
        string text = Encoding.UTF8.GetString(Read(ConformanceManifest.FileName));
        Assert.Contains(Runtime10Digest, text);
        string changed = text.Replace("\"fixtures\": 371", "\"fixtures\": 372");
        Assert.NotEqual(text, changed);
        Assert.Equal("manifest", Assert.Throws<ConformanceException>(() => ConformanceManifest.Parse(Encoding.UTF8.GetBytes(changed))).Code);
        string digest = text.Replace("\"suiteSha256\": \"" + Runtime10Digest, "\"suiteSha256\": \"" + new string('0', 64));
        Assert.Equal("manifest", Assert.Throws<ConformanceException>(() => ConformanceManifest.Parse(Encoding.UTF8.GetBytes(digest))).Code);
    }

    // ---------------------------------------------------------------- C15 (R1, Runtime.md §4.6), values derived by hand
    [Fact]
    public void TimedWaitExpectations()
    {
        // Wait(500) on an empty queue: 0–500; Wave (2 × 100 ms) follows: 500–700.
        Assert.Equal((0L, 500L), Span("C15-timed-wait-alone", 1)); Assert.Equal((500L, 700L), Span("C15-timed-wait-alone", 2));
        Assert.Equal(-1L, Events("C15-timed-wait-alone", "request-started").First()["animation"]);
        // Greet (3 × 100 ms) 0–300, Wait(250) 300–550.
        Assert.Equal((300L, 550L), Span("C15-timed-wait-after-request", 2));
        // Advance(40), Wait(0): started and ended at 40 inside the call; behind Wave (40–240) the two Wait(0) end at 240.
        Assert.Equal((40L, 40L), Span("C15-timed-wait-zero-inside-call", 1));
        Assert.Equal((240L, 240L), Span("C15-timed-wait-zero-inside-call", 3)); Assert.Equal((240L, 240L), Span("C15-timed-wait-zero-inside-call", 4));
        // −1 and 600,001 are misuse (RT §19): two calls throw, the third is request 1.
        Assert.Equal(["invalid-argument", "invalid-argument"], Calls("C15-timed-wait-range", "timedWait").Select(c => (string)c["throws"]!));
        Assert.Equal("stopped", Request("C15-timed-wait-range", 1)["reason"]);
        // Cancel at 200: cancelled-by-caller at 200; the second cancel returns false; Wave 200–400.
        Assert.Equal(("cancelled-by-caller", 200L), ((string)Request("C15-timed-wait-cancel", 1)["reason"]!, Span("C15-timed-wait-cancel", 1).Ended!.Value));
        Assert.Equal([true, false], Calls("C15-timed-wait-cancel", "cancel").Select(c => (bool)c["result"]!));
        // Interrupt at 150: Wait 150–350; Greet then starts with Forever's exit path (cause interrupt-exit) at 350.
        Assert.Equal((150L, 350L), Span("C15-timed-wait-interrupt", 3));
        Assert.Contains(Events("C15-timed-wait-interrupt", "animation-started"), e => (string)e["cause"]! == "interrupt-exit" && (long)e["t"]! == 350_000);
        // StopAll (default mask) stops both waits (2), Hide runs 100–300.
        Assert.Equal(2L, Calls("C15-timed-wait-stop-all-default", "stopAll").Single()["result"]);
        Assert.Equal((100L, 300L), Span("C15-timed-wait-stop-all-default", 3));
        // StopAll([play]) leaves the wait running to 300.
        Assert.Equal((0L, 300L), Span("C15-timed-wait-stop-all-mask", 1));
        // Paused 200–1200: the end moves from 500 to 1500. Submitted while paused (resume at 300): 300–400.
        Assert.Equal((0L, 1500L), Span("C15-timed-wait-pause", 1));
        Assert.Equal((300L, 400L), Span("C15-timed-wait-submitted-while-paused", 1));
        // Idle (first delay 1,000 ms) only after the wait ends at 3,000.
        Assert.Equal(4_000_000L, Events("C15-timed-wait-suppresses-idle", "request-started").First(e => (string)e["kind"]! == "idle")["t"]);
        // One running + 32 queued: the 33rd wait (request 34) fails with queue-limit.
        Assert.Equal("queue-limit", Request("C15-timed-wait-queue-limit", 34)["code"]);
        // The tick does not matter: equal events at 10 and 333 ms ticks.
        Assert.Equal(Events("C15-timed-wait-tick-0010").Select(Canonical.Serialize), Events("C15-timed-wait-tick-0333").Select(Canonical.Serialize));
    }

    // ---------------------------------------------------------------- C16 (R2, Runtime.md §4.7)
    [Fact]
    public void NextDueTimeExpectations()
    {
        // A call's events and sound cues are due at once (30); after an advance the frame end 130; Pause records an event (due at once),
        // then nothing; Resume records one again. The clip starts at 30 with offset 0.
        Assert.Equal([30, 130, 30, null, 30], Due("C16-next-due-undelivered-events"));
        Assert.Equal(0L, Audio("C16-next-due-undelivered-events").First()["offset"]);
        // Chime: frames end at 100 and 200; the 250 ms clip keeps the request until 250; then nothing.
        Assert.Equal([null, 100, 200, 250, null], Due("C16-next-due-frames-and-clip"));
        Assert.Equal([400, 400, null], Due("C16-next-due-timed-wait"));
        // Think "One two": word 2 at 120 + 3 × 45 = 255, the 1,200 ms minimum, the hide timer 1,200 + 1,500.
        Assert.Equal([255, null], Due("C16-next-due-think-and-hide-timer"));
        Assert.Equal([255_000L, 1_200_000L, 2_700_000L, 4_000_000L], (IEnumerable<long>)((IEnumerable<object?>)Calls("C16-next-due-think-and-hide-timer", "runDue").Single()["result"]!).Cast<long>());
        // Idle due 1,000 ms after creation; Wave submitted at 400 is due at its first frame end 500; afterwards idle at 3,400 (then its frame).
        Assert.Equal([1000, 500, 3500], Due("C16-next-due-idle"));
        Assert.Equal([null, null], Due("C16-next-due-hidden-no-idle"));
        // Paused at 50: nothing due; resumed at 550: the frame end 100 shifted to 600; after StopAll nothing.
        Assert.Equal([null, null, 600, null], Due("C16-next-due-paused"));
        // a: Greet's frame end 100; b: the wait's end 50; the host: 50; b paused → null, host 100.
        Assert.Equal([100, 50, 50, null, 100], Due("C16-next-due-per-agent"));
        // Synthesis finished after the speech's turn: due at the processed time 300.
        Assert.Equal([null, 300], Due("C16-next-due-asynchronous-synthesis"));
        Assert.Equal((300L, 700L), Span("C16-next-due-asynchronous-synthesis", 2) with { Started = (long?)Events("C16-next-due-asynchronous-synthesis", "speech-started").Single()["t"]! / 1000 });
        // A cancellation at 250 starts Wave inside the call: due at once.
        Assert.Equal([250], Due("C16-next-due-cancel-starts-next"));
        // Agent a waits for b's Greet (b is advanced after a): 300 is advanced twice.
        Assert.Equal(2, ((IEnumerable<object?>)Calls("C16-next-due-cross-agent-wait", "runDue").Single()["result"]!).Count(t => (long)t! == 300_000));
        Assert.Equal((300L, 500L), Span("C16-next-due-cross-agent-wait", 2));
    }

    /// <summary>The same script advanced at every 10 ms (C13) and only at due times (C16) has the same typed events.</summary>
    [Theory]
    [InlineData("C13-tick-0010", "C16-run-due-mixed")]
    [InlineData("C13-large-gap-idle", "C16-run-due-idle")]
    public void DueTimeSteppingMatchesFixedTicks(string ticked, string due)
        => Assert.Equal(Events(ticked).Select(Canonical.Serialize), Events(due).Select(Canonical.Serialize));

    // ---------------------------------------------------------------- C17 (R3, Runtime.md §16.5)
    [Fact]
    public void EncodedSpeechExpectations()
    {
        string mp3 = Convert.ToHexStringLower(SHA256.HashData([.. Frame(), .. Frame()]));
        static byte[] Frame() { var f = new byte[36]; f[0] = 0xFF; f[1] = 0xF3; f[2] = 0x18; f[3] = 0xC4; return f; }
        // RestPose 0–100; the speech 100–1,400 by its declared duration; the wait 1,400–1,600; approximate lip-sync; no words.
        Assert.Equal((100L, 1400L), Span("C17-encoded-speech", 2)); Assert.Equal((1400L, 1600L), Span("C17-encoded-speech", 3));
        var started = Events("C17-encoded-speech", "speech-started").Single();
        Assert.Equal(("approximate", 1_300_000L), ((string)started["lipSync"]!, (long)started["duration"]!));
        Assert.Empty(Events("C17-encoded-speech", "speech-word"));
        Assert.Contains(Events("C17-encoded-speech", "balloon"), b => (bool)b["visible"]! && b.TryGetValue("complete", out var c) && (bool)c! && (long)b["revealed"]! == 15 && (long)b["t"]! == 1_400_000);
        var play = Audio("C17-encoded-speech").Single();
        Assert.Equal((100_000L, "audio/mpeg", mp3, 1_300_000L, 0L), ((long)play["t"]!, (string)play["type"]!, (string)play["encoded"]!, (long)play["duration"]!, (long)play["offset"]!));
        // Longer decoded audio is cut at the end (1,100); shorter ends by itself (no stop).
        Assert.Equal(["play", "stop"], Audio("C17-encoded-decoded-longer").Select(a => (string)a["op"]!));
        Assert.Equal(1_100_000L, Audio("C17-encoded-decoded-longer").Last()["t"]);
        Assert.Equal(["play"], Audio("C17-encoded-decoded-shorter").Select(a => (string)a["op"]!));
        // Pause 500–900: stop at 500, restart at offset 400, end 1,800.
        Assert.Equal([(100_000L, "play", 0L), (500_000L, "stop", -1L), (900_000L, "play", 400_000L)],
            Audio("C17-encoded-pause-resume").Select(a => ((long)a["t"]!, (string)a["op"]!, a.TryGetValue("offset", out var o) ? (long)o! : -1L)));
        Assert.Equal((100L, 1800L), Span("C17-encoded-pause-resume", 2));
        // Problems: one speech-audio error per speech (also across pause and resume), at the speech start; logical events unchanged.
        Assert.Single(Events("C17-encoded-decoder-error-once", "runtime-error"));
        Assert.Equal(2, Audio("C17-encoded-decoder-error-once").Count());
        Assert.Equal([100_000L, 600_000L], Events("C17-encoded-playback-error", "runtime-error").Select(e => (long)e["t"]!));
        static IEnumerable<string> Logical(string id) => Events(id).Where(e => (string)e["type"]! != "runtime-error").Select(Canonical.Serialize);
        Assert.Equal(Logical("C17-encoded-decoded-shorter"), Logical("C17-encoded-unsupported"));
        Assert.Equal(Logical("C17-encoded-decoded-shorter"), Logical("C17-encoded-decoded-longer"));
        // A start seen 400 ms late plays from 400; one seen after the end is skipped with one error at the speech start.
        Assert.Equal(400_000L, Audio("C17-encoded-late-start").Single()["offset"]);
        Assert.Empty(Audio("C17-encoded-late-start-skipped"));
        Assert.Equal(100_000L, Events("C17-encoded-late-start-skipped", "runtime-error").Single()["t"]);
        Assert.Equal(Logical("C17-encoded-late-start").Where(e => !e.Contains("\"balloon\"")), Logical("C17-encoded-late-start-skipped").Where(e => !e.Contains("\"balloon\"")));
        // Declared 0: starts and ends at 100, nothing sent, nothing reported.
        Assert.Equal((100L, 100L), Span("C17-encoded-zero-duration", 2));
        Assert.Empty(Audio("C17-encoded-zero-duration")); Assert.Empty(Events("C17-encoded-zero-duration", "runtime-error"));
        // Misuse: audio/wav, −1, 600,001 and 4,097 units throw; "AUDIO/MPEG" with 600,000 is accepted.
        Assert.Equal(4, Calls("C17-encoded-misuse", "speak").Count(c => (string)c["throws"]! == "invalid-argument"));
        Assert.Equal("audio/mpeg", Audio("C17-encoded-misuse").First()["type"]);
    }

    /// <summary>R2 over the whole suite: every script fixture is run twice with its clock steps replaced — once by 1 ms steps (the oracle)
    /// and once by <c>runDue</c> — to the same step end times. Both must give the same typed events (in time order), requests, calls,
    /// audio and final state; only frame samples differ.</summary>
    [Fact]
    public void EveryScriptFixtureGivesTheSameResultsWhenSteppedOnlyAtDueTimes()
    {
        var problems = new List<string>(); int compared = 0;
        foreach (var fixture in ConformanceSuiteTests.Fixtures.Value.Values.Where(f => f.Kind == "script").OrderBy(f => f.Id, StringComparer.Ordinal))
        {
            var steps = ((IEnumerable<object?>)fixture.Input["steps"]!).Cast<Map>().ToList();
            if (fixture.Expected is not Map expected || !expected.ContainsKey("end")) continue;   // a load error
            var durations = new Dictionary<int, long>();
            long previous = 0;
            for (int i = 0; i < steps.Count; i++)
            {
                if ((string)steps[i]["op"]! is not ("advance" or "run" or "runUntilIdle" or "runDue")) continue;
                long end = (long)Execute(fixture, steps.Take(i + 1))["end"]!;
                durations[i] = (end - previous) / 1000; previous = end;
            }
            if (durations.Count == 0) continue;
            // The oracle advances at once (as a host polling every millisecond would within one) and then every millisecond.
            IEnumerable<Map> Replace(int i, bool due) => !durations.TryGetValue(i, out long ms) ? [steps[i]]
                : due ? [Obj([("op", "runDue"), ("ms", ms)])] : [Obj([("op", "advance"), ("ms", 0L)]), Obj([("op", "run"), ("ms", ms), ("step", 1L)])];
            var oracle = Execute(fixture, steps.SelectMany((_, i) => Replace(i, false)));
            var dueRun = Execute(fixture, steps.SelectMany((_, i) => Replace(i, true)));
            compared++;
            foreach (string member in new[] { "requests", "audio", "final", "end" })
                if (Canonical.Serialize(oracle[member]) != Canonical.Serialize(dueRun[member])) problems.Add($"{fixture.Id}: {member}: {Canonical.Serialize(oracle[member])} ≠ {Canonical.Serialize(dueRun[member])}");
            static IEnumerable<string> Sorted(Map result) => ((IEnumerable<object?>)result["events"]!).Cast<Map>().Select((e, i) => (e, i))
                .OrderBy(p => (long)p.e["t"]!).ThenBy(p => p.i).Select(p => Canonical.Serialize(p.e));
            if (!Sorted(oracle).SequenceEqual(Sorted(dueRun))) problems.Add($"{fixture.Id}: events");
            // Step indices differ (the oracle has more steps): calls are compared without them.
            static IEnumerable<string> Calls(Map result) => ((IEnumerable<object?>)result["calls"]!).Cast<Map>().Where(c => (string)c["op"]! != "runDue")
                .Select(c => Canonical.Serialize(c.Where(m => m.Key != "step").ToDictionary()));
            if (!Calls(oracle).SequenceEqual(Calls(dueRun))) problems.Add($"{fixture.Id}: calls");
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        Assert.True(compared > 200, "compared " + compared);
    }

    /// <summary>The agent member <c>at</c> (Conformance.md §6.1): creation times start at 0 and do not decrease along the list, and every
    /// one must be reached by the script.</summary>
    [Fact]
    public void AgentCreationTimesAreCheckedFixtureInput()
    {
        var fixture = ConformanceSuiteTests.Fixtures.Value["C16-idle-from-creation"];
        var agents = ((IEnumerable<object?>)fixture.Input["agents"]!).Cast<Map>().ToList();
        Map With(Map agent, long at) => new SortedDictionary<string, object?>(agent.ToDictionary(), StringComparer.Ordinal) { ["at"] = at };
        string Code(IEnumerable<Map> list, IEnumerable<Map> steps)
        {
            var input = new SortedDictionary<string, object?>(fixture.Input, StringComparer.Ordinal) { ["agents"] = list.Cast<object?>().ToList(), ["steps"] = steps.Cast<object?>().ToList() };
            return Assert.Throws<ConformanceException>(() => ConformanceRunner.Execute("script", input, name => FixtureInputs.Read(Read, name))).Code;
        }
        var run = Obj([("op", "run"), ("ms", 3000L), ("step", 100L)]);
        Assert.Equal("fixture", Code([agents[0], agents[2], agents[1]], [run]));          // decreasing
        Assert.Equal("fixture", Code([With(agents[0], 10), agents[1]], [run]));           // the first agent is created later
        Assert.Equal("fixture", Code(agents, [Obj([("op", "run"), ("ms", 2999L), ("step", 100L)])]));   // c is never created
        Assert.Equal("fixture", Code(agents, [Obj([("op", "nextDue"), ("agent", "b")]), run]));        // b does not exist yet
    }

    static SortedDictionary<string, object?> Obj((string Key, object? Value)[] members) => Canonical.Obj(members);
    static Map Execute(ConformanceFixture fixture, IEnumerable<Map> steps)
    {
        var input = new SortedDictionary<string, object?>(fixture.Input, StringComparer.Ordinal) { ["steps"] = steps.Cast<object?>().ToList() };
        return (Map)ConformanceRunner.Execute("script", input, name => FixtureInputs.Read(Read, name))!;
    }
}
