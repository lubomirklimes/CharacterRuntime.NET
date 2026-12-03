using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Tests.Baseline;
using Xunit;

namespace CharacterRuntime.Tests;

/// <summary>
/// Calls that compiled against the runtime before the extensions R1–R3 still compile and bind to the same members: the encoded-audio
/// overloads of <c>Speak</c>/<c>SpeakAsync</c> and the timed <c>Wait</c>/<c>WaitAsync</c> must not make an existing call ambiguous.
/// </summary>
public sealed class SourceCompatibilityTests
{
    [Fact]
    public async Task ExistingSpeakAndWaitCallsStillBindToTheirOriginalOverloads()
    {
        var clock = new ManualClock();
        using var host = new AgentHost(clock);
        var agent = host.Create(new AcsCharacterSource(AcsDocument.Open(SyntheticAcs.Character(), "Baseline.acs")));
        var speak = agent.Speak("a", null);
        Assert.Equal(RequestKind.Speak, speak.Kind);
        Assert.False(speak.SpeechHasAudio);
        // An explicit null or default second argument kept compiling (SpeakOptions) after SpeakAsync(string, EncodedAudio, ...) was added.
        var pending = new[] { agent.SpeakAsync("b", null), agent.SpeakAsync("c", default), agent.WaitAsync(speak) };
        host.RunUntil(() => pending.All(t => t.IsCompleted), stepMs: 10, maxMs: 120_000);
        var results = await Task.WhenAll(pending);
        Assert.Equal([RequestKind.Speak, RequestKind.Speak, RequestKind.Wait], results.Select(r => r.Kind));
    }
}
