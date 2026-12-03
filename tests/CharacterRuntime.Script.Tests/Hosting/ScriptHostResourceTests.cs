using System.Text;
using CharacterRuntime.Core;
using Xunit;

namespace CharacterRuntime.Script.Tests.Hosting;

/// <summary>Resources (CharacterScript.md §10.3): <c>LoadResource</c> and <c>LoadResString</c> through the resolver, read once at first use,
/// errors 1040, 1041 and 1042; recorded speech from WAV (RT §16.1) and MP3 with its declared duration (R3, RT §16.5).</summary>
public sealed class ScriptHostResourceTests
{
    const string Text = """
        Event Out(ByVal S As String)
        Public Sub Main()
            On Error Resume Next
            Dim S As String
            S = LoadResString("hello")
            RaiseEvent Out(S & "|" & CStr(Err.Number))
        End Sub
        """;

    static string RunText(ScriptResource? resource)
    {
        using var rig = new Rig();
        var bindings = new ScriptBindings { Resolver = new ScriptResolver { Resources = id => id == "hello" ? resource : null } };
        var instance = rig.Create(Text, bindings);
        rig.Run(instance);
        rig.Advance(0);
        rig.Run(instance);
        rig.Advance(1);
        return string.Join(" ", rig.Raised.Select(r => r[..r.IndexOf(" @", StringComparison.Ordinal)]));
    }

    [Fact]
    public void TextIsDecodedWithoutItsByteOrderMarkAndReadOnce()
    {
        int reads = 0;
        var resource = new ScriptResource("hello", "text/plain", () => { reads++; return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("Ahoj 😀")).ToArray(); });
        Assert.Equal("Out Ahoj 😀|0 Out Ahoj 😀|0", RunText(resource));
        Assert.Equal(1, reads);
    }

    [Fact]
    public void ResourceErrors()
    {
        Assert.Equal("Out |1040 Out |1040", RunText(null));
        Assert.Equal("Out |1041 Out |1041", RunText(new ScriptResource("hello", "audio/wav", () => CharacterRuntime.Tests.RuntimeCharacter.Pcm(10))));
        Assert.Equal("Out |1042 Out |1042", RunText(new ScriptResource("hello", "text/plain", () => new byte[] { 0x48, 0xC3, 0x28 })));
        int reads = 0;
        var failing = new ScriptResource("hello", "text/markdown", () => { reads++; throw new ScriptResourceException("integrity"); });
        Assert.Equal("Out |1042 Out |1042", RunText(failing));
        Assert.Equal(1, reads);     // a failed read is kept too
    }

    [Fact]
    public void MpegResourcesDeclareTheirDuration()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ScriptResource("x", "audio/mpeg", () => default));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ScriptResource("x", "audio/mpeg", () => default, durationMs: 600_001));
        Assert.Throws<ArgumentException>(() => new ScriptResource("x", "audio/wav", () => default, durationMs: 10));
    }

    static List<string> Speak(ScriptResource resource, out List<ScriptEvent> events)
    {
        using var rig = new Rig();
        var agent = rig.Agent();
        var bindings = new ScriptBindings { Resolver = new ScriptResolver { Resources = id => id == "hi" ? resource : null } };
        bindings.Characters["a"] = agent;
        var instance = rig.Create("""
            Event Out(ByVal S As String)
            Dim A As Character
            Public Sub Main()
                Set A = HostCharacter("a")
                A.Speak "Hi", Audio:=LoadResource("hi")
                RaiseEvent Out("spoken")
            End Sub
            """, bindings);
        rig.Run(instance);
        var runtime = rig.Advance(5000).RuntimeEvents;
        events = rig.Events;
        return [.. rig.Raised, .. runtime.OfType<SpeechEndedEvent>().Select(e => "Ended @" + e.TimeMs.ToString(System.Globalization.CultureInfo.InvariantCulture))];
    }

    [Fact]
    public void RecordedSpeechLastsItsAudioOrItsDeclaredDuration()
    {
        // 8 kHz 8-bit: 400 ms of audio. The request ends one 100 ms frame after the speech, when the held Speaking animation has left
        // through its release exit (RT §4.1).
        var wav = Speak(new ScriptResource("hi", "audio/wav", () => CharacterRuntime.Tests.RuntimeCharacter.Pcm(400)), out _);
        Assert.Contains("Ended @400", wav);
        Assert.Contains("Out spoken @500", wav);
        // MPEG-1 Layer III, 32 kHz, 32 kbit/s: 144-byte frames of 36 ms; 10 frames, declared 360 ms.
        byte[] mp3 = [.. Enumerable.Range(0, 10).SelectMany(_ => new byte[] { 0xFF, 0xFB, 0x18, 0xC0 }.Concat(new byte[140]))];
        var mpeg = Speak(new ScriptResource("hi", "audio/mpeg", () => mp3, durationMs: 360), out var events);
        Assert.Contains("Ended @360", mpeg);
        Assert.Contains("Out spoken @460", mpeg);
        Assert.Equal("completed", Assert.Single(events, e => e.Type == "script-request-ended").Status);
    }

    [Fact]
    public void SpeechFromAResourceOfAnotherTypeIs1041()
    {
        using var rig = new Rig();
        var agent = rig.Agent();
        var bindings = new ScriptBindings { Resolver = new ScriptResolver { Resources = _ => new ScriptResource("hi", "text/plain", () => "x"u8.ToArray()) } };
        bindings.Characters["a"] = agent;
        var instance = rig.Create("""
            Dim A As Character
            Public Sub Main()
                Set A = HostCharacter("a")
                A.Speak "Hi", Audio:=LoadResource("hi")
            End Sub
            """, bindings);
        var execution = rig.Run(instance);
        rig.Advance(100);
        Assert.Equal(1041, execution.Error!.Number);
        Assert.Empty(rig.Of("script-submitted"));
    }
}
