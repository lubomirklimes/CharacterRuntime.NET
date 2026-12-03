using System.Text;
using System.Text.Json;
using CharacterRuntime.Pack.Tests.Kit;
using Xunit;

namespace CharacterRuntime.Pack.Tests;

/// <summary>Deterministic fuzzing: mutated packages, manifests and JSON never make the module throw (problems are diagnostics), and every
/// accepted package stays usable.</summary>
public sealed class FuzzTests
{
    static readonly byte[] Valid = TestPack.Valid().Build();

    /// <summary>Opens, reads everything and validates deeply; any exception other than none fails the test.</summary>
    static void Exercise(byte[] bytes)
    {
        var result = CharacterPack.Open(bytes);
        Assert.Equal(result.Succeeded, result.Error == null);
        Assert.All(result.Diagnostics, d => Assert.Contains(d.Code, PackCodes.All));
        if (result.Pack is not { } pack)
        {
            Assert.Equal(PackValidationResult.Invalid, result.Validate(PackValidationLevel.Deep).Result);
            return;
        }
        using (pack)
        {
            foreach (var c in pack.Characters) { var r = pack.OpenCharacter(c.Id); Assert.Equal(r.Succeeded, r.Error == null); }
            foreach (var s in pack.Scripts) pack.ReadScript(s.Id, s.Language == null ? [] : [s.Language]);
            foreach (var r in pack.Resources) pack.ReadResource(r.Id, r.Language == null ? [] : [r.Language]);
            var report = pack.Validate(PackValidationLevel.Deep, FakeChecker.V10);
            if (report.Diagnostics.Any(d => d.IsError)) Assert.Equal(PackValidationResult.Invalid, report.Result);
            Assert.All(report.Diagnostics, d => Assert.False(string.IsNullOrEmpty(d.Message)));
        }
    }

    [Fact]
    public void RandomByteMutationsOfAValidPackage()
    {
        var random = new Random(20261202);
        int opened = 0;
        for (int round = 0; round < 3000; round++)
        {
            byte[] bytes = (byte[])Valid.Clone();
            int mutations = random.Next(1, 4);
            for (int m = 0; m < mutations; m++)
            {
                int at = random.Next(bytes.Length);
                switch (random.Next(4))
                {
                    case 0: bytes[at] ^= (byte)(1 << random.Next(8)); break;
                    case 1: bytes[at] = (byte)random.Next(256); break;
                    case 2: bytes[at] = random.Next(2) == 0 ? (byte)0 : (byte)0xFF; break;
                    default: bytes[at] = (byte)(bytes[at] + random.Next(-2, 3)); break;
                }
            }
            Exercise(bytes);
            if (CharacterPack.Open(bytes).Succeeded) opened++;
        }
        // Mutations of entry data leave the archive readable: both paths were exercised.
        Assert.InRange(opened, 100, 2900);
    }

    [Fact]
    public void MutationsOfTheArchiveStructures()
    {
        // Every byte of the central directory and the end record, each changed in several ways.
        var layout = TestPack.Valid().ToZip().Build();
        for (int at = layout.CentralStart; at < layout.Bytes.Length; at++)
            foreach (byte value in new byte[] { 0x00, 0xFF, (byte)(layout.Bytes[at] + 1), (byte)(layout.Bytes[at] - 1), 0x80 })
            {
                byte[] bytes = (byte[])layout.Bytes.Clone();
                bytes[at] = value;
                Exercise(bytes);
            }
        // Every local header byte of the first two entries.
        foreach (int start in layout.Local.Take(2))
            for (int at = start; at < start + 30 + 20; at++)
            {
                byte[] bytes = (byte[])layout.Bytes.Clone();
                bytes[at] ^= 0x41;
                Exercise(bytes);
            }
    }

    [Fact]
    public void TruncationsAndExtensions()
    {
        for (int cut = 0; cut < Valid.Length; cut += Math.Max(1, cut / 20))
            Assert.False(CharacterPack.Open(Valid[..cut]).Succeeded);
        foreach (int extra in new[] { 1, 2, 21, 22, 23, 100, 65_557, 70_000 })
        {
            Exercise([.. Valid, .. new byte[extra]]);
            Exercise([.. new byte[extra], .. Valid]);
        }
    }

    [Fact]
    public void RandomInputs()
    {
        var random = new Random(7);
        for (int round = 0; round < 500; round++)
        {
            var bytes = new byte[random.Next(0, 300)];
            random.NextBytes(bytes);
            if (round % 3 == 0 && bytes.Length > 22) { "PK\x05\x06"u8.CopyTo(bytes.AsSpan(bytes.Length - 22)); bytes[^2] = 0; bytes[^1] = 0; }
            Exercise(bytes);
        }
    }

    [Fact]
    public void MutatedManifests()
    {
        byte[] manifest = TestPack.Valid().ManifestJson();
        var random = new Random(99);
        byte[] alphabet = "{}[]\",:0123456789-.eE \\u\"truefalsenull/abcz\u00e9"u8.ToArray();
        for (int round = 0; round < 1500; round++)
        {
            var text = new List<byte>(manifest);
            int edits = random.Next(1, 4);
            for (int e = 0; e < edits; e++)
            {
                int at = random.Next(text.Count);
                switch (random.Next(3))
                {
                    case 0: text.RemoveAt(at); break;
                    case 1: text.Insert(at, alphabet[random.Next(alphabet.Length)]); break;
                    default: text[at] = alphabet[random.Next(alphabet.Length)]; break;
                }
            }
            var p = TestPack.Valid();
            p.ManifestBytes = text.ToArray();
            Exercise(p.Build());
        }
    }

    [Fact]
    public void TheStrictReaderAndTheGrammarAgree()
    {
        // Documents made of the JSON grammar only (no \u escapes, depth below the limits): the strict reader accepts exactly what
        // System.Text.Json accepts, minus duplicate keys and non-integer numbers; Rfc8259 accepts exactly what System.Text.Json accepts.
        var random = new Random(3);
        int both = 0;
        for (int round = 0; round < 4000; round++)
        {
            string json = Generate(random, 0);
            if (random.Next(4) == 0)
            {
                var chars = json.ToCharArray();
                chars[random.Next(chars.Length)] = "{}[],:\"0-. x"[random.Next(12)];
                json = new string(chars);
            }
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            bool reference;
            try { using var _ = JsonDocument.Parse(bytes); reference = true; } catch (JsonException) { reference = false; }
            Assert.True(reference == Rfc8259.IsValid(bytes), json);
            bool strict;
            try { StrictJson.Parse(bytes, 16); strict = true; } catch (JsonSyntaxException) { strict = false; }
            if (strict) { Assert.True(reference, json); both++; }
            else if (reference) Assert.True(HasDuplicateKeysOrFractions(bytes), json);
        }
        Assert.True(both > 1000, $"{both}");
    }

    static string Generate(Random random, int depth)
    {
        int kind = depth >= 5 ? random.Next(5) : random.Next(7);
        return kind switch
        {
            0 => "null",
            1 => random.Next(2) == 0 ? "true" : "false",
            2 => random.Next(6) switch { 0 => "0", 1 => "-12", 2 => "1.5", 3 => "2e3", 4 => "-0", _ => random.NextInt64().ToString(System.Globalization.CultureInfo.InvariantCulture) },
            3 => "\"" + new string('a', random.Next(3)) + (random.Next(5) == 0 ? "\\n\\\"é" : "") + "\"",
            4 => " ",
            5 => "[" + string.Join(",", Enumerable.Range(0, random.Next(4)).Select(_ => Generate(random, depth + 1))) + "]",
            _ => "{" + string.Join(",", Enumerable.Range(0, random.Next(4)).Select(_ => $"\"{(char)('a' + random.Next(3))}\":{Generate(random, depth + 1)}")) + "}",
        };
    }

    static bool HasDuplicateKeysOrFractions(byte[] bytes)
    {
        using var document = JsonDocument.Parse(bytes);
        static bool Check(JsonElement e) => e.ValueKind switch
        {
            JsonValueKind.Object => e.EnumerateObject().GroupBy(p => p.Name).Any(g => g.Count() > 1) || e.EnumerateObject().Any(p => Check(p.Value)),
            JsonValueKind.Array => e.EnumerateArray().Any(Check),
            JsonValueKind.Number => !e.TryGetInt64(out _) || e.GetRawText().IndexOfAny(['.', 'e', 'E']) >= 0,
            _ => false,
        };
        return Check(document.RootElement);
    }

    [Fact]
    public void ContentChecksNeverThrow()
    {
        var random = new Random(17);
        string[] types = ["image/png", "image/jpeg", "audio/wav", "audio/mpeg", "text/plain", "text/markdown", "application/json"];
        byte[][] seeds = [TestPack.Wav, TestPack.Mp3(5, id3v2: true, id3v1: true), TestPack.Png, "{\"a\":[1]}"u8.ToArray()];
        for (int round = 0; round < 3000; round++)
        {
            byte[] bytes = (byte[])seeds[random.Next(seeds.Length)].Clone();
            for (int m = random.Next(1, 6); m > 0; m--) bytes[random.Next(bytes.Length)] = (byte)random.Next(256);
            if (random.Next(5) == 0) bytes = bytes[..random.Next(bytes.Length)];
            foreach (string type in types) ContentChecks.Check(type, bytes);
            ContentChecks.Mp3.WalkFrames(bytes, out _);
        }
    }
}
