using Xunit;
using static CharacterRuntime.Conformance.Tests.ConformanceSuiteTests;
using Map = System.Collections.Generic.IReadOnlyDictionary<string, object?>;

namespace CharacterRuntime.Conformance.Tests;

/// <summary>
/// Expectations written from the specification documents, not from the runtime: each value below was derived by hand from a rule
/// (rule reference in the comment) and is compared with the EXPECTED part of a committed fixture. They guard the fixtures themselves:
/// regenerating fixtures from a changed runtime cannot silently change a specified rule.
/// </summary>
public sealed class SpecificationExpectationTests
{
    static long[] Longs(object? list) => ((IEnumerable<object?>)list!).Select(v => (long)v!).ToArray();
    static (long T, long Animation, long Frame)[] Frames(string id, bool timedOnly = false)
        => Events(id, "frame").Where(e => !timedOnly || !(bool)e["resting"]!).Select(e => ((long)e["t"]! / 1000, (long)e["animation"]!, (long)e["frame"]!)).ToArray();
    static long[] FrameIndexes(string id) => Frames(id).Select(f => f.Frame).ToArray();
    static Map Final(string id) => (Map)((Map)Expected(id)["final"]!)["a"]!;

    // Runtime.md §3, table "Test vectors" (produced by the independent Python implementation conformance/tools/random-vectors).
    [Theory]
    [InlineData("0", new long[] { 2065550767, 3793791033, 2713282036, 1853398634 }, new long[] { 3737715805, 2584255861, 2876756834, 3286328325 },
        new long[] { 5, 61, 34, 25, 62, 74, 44, 56 }, new long[] { 0, 1, 2, 0, 2, 74, 944, 606668309 })]
    [InlineData("42", new long[] { 803958421, 3184996902, 2993090819, 686809907 }, new long[] { 1776835114, 4165204688, 17111135, 2317295270 },
        new long[] { 14, 88, 35, 70, 33, 22, 71, 31 }, new long[] { 0, 0, 2, 3, 3, 22, 271, 97082584 })]
    [InlineData("minus-1", new long[] { 459615264, 3839455607, 3690365641, 3919575143 }, new long[] { 477689756, 2493998634, 555695776, 607808419 },
        new long[] { 56, 34, 76, 19, 79, 76, 84, 30 }, new long[] { 0, 0, 1, 1, 9, 76, 284, 418392683 })]
    public void RandomGeneratorVectors(string seed, long[] state, long[] words, long[] percents, long[] bounded)
    {
        Assert.Equal(state, Longs(Expected($"C09-random-words-seed-{seed}")["state"]));
        Assert.Equal(words, Longs(Expected($"C09-random-words-seed-{seed}")["values"]));
        Assert.Equal(percents, Longs(Expected($"C09-random-percent-seed-{seed}")["values"]));
        Assert.Equal(bounded, Longs(Expected($"C09-random-bounds-seed-{seed}")["values"]));
    }

    // Runtime.md §5: one draw s per frame with records; walk the records in order, the first with s < percent wins,
    // otherwise s -= percent; no winner or a target outside the animation → the next frame.
    [Theory]
    [InlineData("C09-first-weight-zero-sample-00", new long[] { 0, 2, 3 })]          // 3:0, 2:60 with s = 0 → 2
    [InlineData("C09-first-weight-zero-sample-59", new long[] { 0, 2, 3 })]
    [InlineData("C09-first-weight-zero-sample-60", new long[] { 0, 1, 2, 3 })]       // s = 60 → no winner
    [InlineData("C09-zero-only-consumes-a-draw", new long[] { 0, 1, 2, 3 })]         // s = 10 consumed by 2:0; s = 80 on 3:50 → next
    [InlineData("C09-zero-only-then-branch", new long[] { 0, 1, 3 })]                // s = 80 consumed; s = 10 on 3:50 → 3
    [InlineData("C09-sum-over-100-sample-69", new long[] { 0, 2, 3 })]               // 2:70, 3:70
    [InlineData("C09-sum-over-100-sample-70", new long[] { 0, 3 })]
    [InlineData("C09-sum-over-100-sample-99", new long[] { 0, 3 })]
    [InlineData("C09-invalid-target-sample-39", new long[] { 0, 2, 3 })]             // 2:40, 9:40, 3:40
    [InlineData("C09-invalid-target-sample-40", new long[] { 0, 1, 2, 3 })]          // the invalid record keeps its interval
    [InlineData("C09-invalid-target-sample-79", new long[] { 0, 1, 2, 3 })]
    [InlineData("C09-invalid-target-sample-80", new long[] { 0, 3 })]
    [InlineData("C09-duplicate-target-sample-59", new long[] { 0, 2, 3 })]           // 2:30, 2:30, 3:20
    [InlineData("C09-duplicate-target-sample-60", new long[] { 0, 3 })]
    [InlineData("C09-duplicate-target-sample-80", new long[] { 0, 1, 2, 3 })]
    [InlineData("C09-backward-branch", new long[] { 0, 1, 0, 1, 2 })]                // frame 1: 0:50 with s = 10, then s = 90
    [InlineData("C09-branch-from-last-frame", new long[] { 0, 1, 0, 1 })]            // s = 49 → back, s = 50 → end
    [InlineData("C09-zero-duration-frame-branches", new long[] { 0, 3 })]            // control frame 1 (3:50, s = 10) is not a frame event
    [InlineData("C09-zero-duration-frame-sequential", new long[] { 0, 2, 3 })]
    [InlineData("C09-seeded-backward-seed-0", new long[] { 0, 1, 0, 1, 2 })]         // seed 0 draws 5, 61
    [InlineData("C09-seeded-backward-seed-42", new long[] { 0, 1, 0, 1, 2 })]        // seed 42 draws 14, 88
    public void BranchSelection(string fixture, long[] frames) => Assert.Equal(frames, FrameIndexes(fixture));

    // Runtime.md §7 with the nine natively verified cases and two more.
    // Animation indexes: the fixture character lists these animations first, in this order. Images: R = frame 0, …
    [Theory]
    [InlineData("rg", 1, false)]               // R, G → G
    [InlineData("rempty", 1, true)]            // R, empty → nothing
    [InlineData("rg0", 1, false)]              // R, G(0 ms) → G
    [InlineData("rempty0", 0, false)]          // R, empty(0 ms) → R
    [InlineData("remptyempty0", 1, true)]      // R, empty, empty(0 ms) → nothing (no backward search)
    [InlineData("remptyc0", 2, false)]         // R, empty, C(0 ms) → C
    [InlineData("rskipgbempty0", 0, false)]    // R → 3, G, B, empty(0 ms) → R
    [InlineData("rskipgbempty", 3, true)]      // R → 3, G, B, empty → nothing
    [InlineData("rskipgemptyy0", 3, false)]    // R → 3, G, empty, Y(0 ms) → Y
    [InlineData("allzero", 1, false)]          // G(0), B(0) → B
    [InlineData("firstempty", 1, false)]       // empty, R → R
    public void RestingPresentation(string name, long frame, bool blank)
    {
        var final = Final("C10-present-" + name);
        Assert.Equal(frame, final["frame"]);
        Assert.Equal(blank, final["blank"]);
        Assert.Equal("visible", final["visibility"]);
    }

    // Runtime.md §6 (exit paths). The stopped request shows frame 0; expected exit frames by hand.
    [Theory]
    [InlineData("C11-exit-jump", new long[] { 2, 3 })]                               // exit 2, then frame 2's exit 3, then -1
    [InlineData("C11-exit-minus2-sequential-then-branch", new long[] { 1, 3 })]      // -2 → next; -2 with 3:100 → 3
    [InlineData("C11-exit-minus2-branch-taken", new long[] { 2, 3 })]                // -2 with 2:50, s = 10 → 2; frame 2 is -2 → 3
    [InlineData("C11-exit-minus2-branch-not-taken", new long[] { 1 })]               // s = 90 → next frame 1 (exit -1)
    [InlineData("C11-exit-below-minus2", new long[0])]
    [InlineData("C11-exit-out-of-range", new long[0])]
    [InlineData("C11-exit-cycle-self", new long[] { 1 })]                            // 1 → 1 ends at the repeat
    [InlineData("C11-exit-cycle-two-frames", new long[] { 1, 2 })]
    public void ExitPaths(string fixture, long[] exitFrames)
    {
        Assert.Equal(exitFrames, Events(fixture, "frame").Where(e => (bool)e["return"]!).Select(e => (long)e["frame"]!).ToArray());
        Assert.Equal(fixture.Contains("cycle") ? 1 : 0, Events(fixture, "runtime-error").Count(e => (string)e["source"]! == "exit-cycle"));
        // The exit frames belong to the next request that plays an animation (request 2), after its start.
        Assert.All(Events(fixture, "frame").Where(e => (bool)e["return"]!), e => Assert.Equal(2L, e["request"]));
        Assert.Equal(new long[] { 0, 1 }, Events(fixture, "frame").Where(e => !(bool)e["return"]! && (long)e["request"]! == 2).Select(e => (long)e["frame"]!).ToArray());
    }

    [Fact]
    public void ReturnsFollowTheVerifiedRules()
    {
        string Causes(string id) => string.Join(",", Events(id, "animation-started").Select(e => (string)e["cause"]!));
        Assert.Equal("animation,named-return,animation,animation", Causes("C11-named-return"));          // no chaining
        Assert.Equal("animation,interrupt-exit,animation", Causes("C11-stop-drops-named-return"));       // the return is dropped
        Assert.Equal("animation,animation", Causes("C11-return-type-1-plays-nothing"));
        Assert.Equal("animation,animation", Causes("C11-named-return-missing"));
        Assert.Single(Events("C11-named-return-missing", "runtime-error"), e => (string)e["source"]! == "return-skipped");
        Assert.Empty(Events("C11-named-return-missing", "request-failed"));
        Assert.Equal("animation,named-return,animation,animation", Causes("C11-named-return-self"));     // plays once
        Assert.Equal("animation,named-return,animation", Causes("C11-return-kept-by-think"));
        // The path interrupted during its exit frames continues from the interrupted frame's own exit value (verified natively).
        Assert.Equal("animation,interrupt-exit,interrupt-exit,animation", Causes("C11-stop-during-exit-path"));
        Assert.Equal(new long[] { 1, 2 }, Events("C11-stop-during-exit-path", "animation-started").Where(e => (string)e["cause"]! == "interrupt-exit").Select(e => (long)e["frame"]!).ToArray());
    }

    // Runtime.md §12: 4,000 ms after the last request; 4,000 ms after the previous idle animation ends (frames of 100 ms).
    [Fact]
    public void IdleTiming()
    {
        var starts = Events("C12-idle-default-timing", "request-started").Where(e => (string)e["kind"]! == "idle").Select(e => (long)e["t"]! / 1000).ToArray();
        Assert.Equal(new long[] { 4300, 8400, 12500 }, starts);                                           // Greet ends at 300
        Assert.Equal(new long[] { 4000, 8100, 12200, 16300 }, Events("C13-large-gap-idle", "request-started").Select(e => (long)e["t"]! / 1000).ToArray());
        // Levels with two plays per level: the level changes when the second idle animation of a level completes.
        Assert.Equal(new[] { (1700L, 2L), (2900L, 3L) }, Events("C12-idle-levels", "idle-level").Select(e => ((long)e["t"]! / 1000, (long)e["level"]!)).ToArray());
    }

    // Runtime.md §2: host ticks only sample the logical timeline.
    [Fact]
    public void LogicalEventsDoNotDependOnTheHostTick()
    {
        string reference = Canonical.Serialize(Expected("C13-tick-0010")["events"]);
        foreach (string id in new[] { "C13-tick-0070", "C13-tick-0250", "C13-tick-1000" })
        {
            Assert.Equal(reference, Canonical.Serialize(Expected(id)["events"]));
            Assert.Equal(Canonical.Serialize(Expected("C13-tick-0010")["requests"]), Canonical.Serialize(Expected(id)["requests"]));
        }
        // Pause: 150 ms played, 1,000 ms paused: every later time is 1,000 ms later (Greet 300 ms, Wave 200 ms).
        Assert.Equal(new long[] { 0, 100, 1200, 1300, 1400 }, Frames("C13-pause-resume-animation").Select(f => f.T).ToArray());
    }

    // Runtime.md §4.1, §4.2 and §14.1: reading-time pacing 120 ms + 45 ms per text element, at least 1,200 ms;
    // the balloon hides 1,500 ms after completion.
    [Fact]
    public void ThinkPacing()
    {
        var words = Events("C10-think-pacing-autohide", "speech-word").Select(e => (long)e["t"]! / 1000).ToArray();
        // Greet ends at 300. "One two three four five": 255, 255, 345, 300 ms before the following words.
        Assert.Equal(new long[] { 300, 555, 810, 1155, 1455 }, words);
        long end = Events("C10-think-pacing-autohide", "speech-ended").Select(e => (long)e["t"]! / 1000).Single();
        Assert.Equal(300 + 255 + 255 + 345 + 300 + 300, end);                                            // 1,455 > the 1,200 ms minimum
        Assert.Equal(end + 1500, Events("C10-think-pacing-autohide", "balloon").Where(e => !(bool)e["visible"]!).Select(e => (long)e["t"]! / 1000).Single());
        Assert.Equal(1200L, Events("C10-think-short-minimum", "speech-ended").Select(e => (long)e["t"]! / 1000).Single());
    }

    // ACS §8: for every stream that must decode, the output equals the output of the independent token model (no decoder involved).
    [Fact]
    public void LzOutputsEqualTheIndependentTokenModel()
    {
        int checkedVectors = 0;
        foreach (var fixture in ConformanceSuiteTests.Fixtures.Value.Values.Where(f => f.Kind == "lz" && f.Input.GetValueOrDefault("modelSha256") is string))
        {
            Assert.Equal(fixture.Input["modelSha256"], ((Map)fixture.Expected!)["sha256"]);
            checkedVectors++;
        }
        Assert.True(checkedVectors >= 40, checkedVectors.ToString());
        // Every stream the specification refuses is refused with the one code.
        Assert.All(ConformanceSuiteTests.Fixtures.Value.Values.Where(f => f.Kind == "lz" && !f.Id.Contains("-ok-") && !f.Id.Contains("golden-mixed") && f.Id != "C03-size-zero"),
            f => Assert.Equal("compression", ((Map)f.Expected!)["error"]));
    }

    // ACS §6 and RT §8 by hand on a 3 × 3 image: C05-index-outside-palette is undecodable; the key index is transparent.
    [Fact]
    public void FailuresAreCodesNeverText()
    {
        foreach (var fixture in ConformanceSuiteTests.Fixtures.Value.Values)
        {
            string text = Canonical.Serialize(fixture.Expected);
            Assert.DoesNotContain("internal", text);
            Assert.DoesNotContain("runnerError", text);
            Assert.DoesNotContain("unknown:", text);
        }
        Assert.Equal("palette", Expected("C05-index-outside-palette")["error"]);
        Assert.Equal("queue-limit", Events("C14-queue-limit", "request-failed").Single()["code"]);
        Assert.Equal("update-limit", Events("C14-update-limit", "request-failed").Single()["code"]);
        Assert.Equal("unavailable-animation", Events("C10-acs15-unavailable-animation", "request-failed").First()["code"]);
    }

    // The request lifecycle invariant (Runtime.md §4.2): every request has at most one terminal event, and every request of a
    // finished script that is terminal has exactly one.
    [Fact]
    public void EveryRequestReachesAtMostOneTerminalState()
    {
        foreach (var fixture in ConformanceSuiteTests.Fixtures.Value.Values.Where(f => f.Kind == "script" && ((Map)f.Expected!).ContainsKey("events")))
        {
            var terminal = Events(fixture.Id).Where(e => (string)e["type"]! is "request-completed" or "request-cancelled" or "request-failed")
                .GroupBy(e => ((string)e["agent"]!, (long)e["request"]!)).ToDictionary(g => g.Key, g => g.Count());
            Assert.All(terminal, t => Assert.True(t.Value == 1, $"{fixture.Id}: request {t.Key} has {t.Value} terminal events"));
            foreach (var request in ((IEnumerable<object?>)((Map)fixture.Expected!)["requests"]!).Cast<Map>())
                if ((string)request["status"]! is "completed" or "cancelled" or "failed" && !((Map)((Map)fixture.Expected!)["final"]!).Values.Cast<Map>().Any(f => f.ContainsKey("unloaded")))
                    Assert.True(terminal.ContainsKey(((string)request["agent"]!, (long)request["id"]!)), $"{fixture.Id}: request {request["id"]} has no terminal event");
        }
    }
}
