using System.Buffers.Binary;
using System.Runtime.InteropServices;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using static CharacterRuntime.Conformance.Canonical;

namespace CharacterRuntime.Conformance;

/// <summary>
/// The C# conformance runner: executes fixtures through the public CharacterRuntime API and produces canonical results
/// (conformance/specifications/Conformance.md). It contains no behavior of its own: parsing, decoding, composition, scheduling and
/// audio selection are the runtime's; the runner only drives them and writes down what it observes.
/// </summary>
public static class ConformanceRunner
{
    public const string ImplementationName = "CharacterRuntime.NET";
    public static string PlatformDescription => RuntimeInformation.FrameworkDescription + " " + RuntimeInformation.OSDescription + " " + RuntimeInformation.ProcessArchitecture;

    /// <summary>Runs one fixture and compares its canonical result with the expected one.</summary>
    /// <param name="readFile">Reads a file of the fixture set by its path relative to the set's root (for example <c>inputs/basic.b64</c>).</param>
    public static FixtureResult Run(ConformanceFixture fixture, Func<string, byte[]> readFile) => Run(fixture, readFile, null);

    /// <summary>Runs one fixture; named inputs are read from the files <paramref name="manifest"/> lists (Conformance.md §12.1), or from
    /// <c>inputs/&lt;name&gt;.b64</c> without a manifest.</summary>
    public static FixtureResult Run(ConformanceFixture fixture, Func<string, byte[]> readFile, ConformanceManifest? manifest)
    {
        ArgumentNullException.ThrowIfNull(fixture); ArgumentNullException.ThrowIfNull(readFile);
        object? actual;
        string? granularity = null;
        Func<string, byte[]> named = manifest == null ? name => FixtureInputs.Read(readFile, name)
            : name => FixtureInputs.Base64(System.Text.Encoding.ASCII.GetString(readFile(manifest.InputFile(name))));
        if (fixture.Suite == ConformanceSuite.Runtime)
        {
            try { actual = Execute(fixture.Kind, fixture.Input, named); }
            catch (ConformanceException ex) { actual = Obj(("runnerError", ex.Code)); }
        }
        else
        {
            // A script-run fixture that fails the four-granularity rule fails with "<variant>:<path>" (Conformance.md §12.4, §13.6).
            try { actual = ExecuteGuarded(fixture.Kind, fixture.Input, named); }
            catch (GranularityException ex) { actual = ex.Result; granularity = ex.Difference; }
        }
        string hash = Hash(actual);
        string? difference = granularity ?? FirstDifference(fixture.Expected, actual);
        // The stored hash must be the hash of the stored expected value: a fixture edited by hand without its hash is reported.
        if (difference == null && Hash(fixture.Expected) != fixture.ExpectedSha256) difference = "$: expectedSha256 does not match the expected value of the fixture file";
        return new(fixture.Id, fixture.Group, difference == null, fixture.ExpectedSha256, hash, actual, difference);
    }

    /// <summary>Runs every fixture of a suite (its manifest: <c>manifest.json</c>, <c>script/manifest.json</c> or
    /// <c>pack/manifest.json</c>; default the runtime suite), optionally only those whose id passes <paramref name="filter"/>.
    /// <paramref name="readFile"/> reads a file by its path relative to the repository root.</summary>
    public static SuiteResult RunSuite(Func<string, byte[]> readFile, Func<string, bool>? filter = null, ConformanceSuite? suite = null)
    {
        suite ??= ConformanceSuite.Runtime;
        var manifest = ConformanceManifest.Parse(readFile(suite.ManifestPath), suite);
        var results = new List<FixtureResult>();
        foreach (var (id, file, sha) in manifest.Fixtures)
        {
            if (filter != null && !filter(id)) continue;
            var fixture = ConformanceFixture.Parse(readFile(file));
            if (fixture.Suite != suite) throw new ConformanceException("fixture-format", $"{file} is not a fixture of the {suite.Name} suite.");
            var result = suite == ConformanceSuite.Runtime ? Run(fixture, readFile) : Run(fixture, readFile, manifest);
            if (result.Pass && fixture.ExpectedSha256 != sha)
                result = result with { Pass = false, Difference = "$: the manifest lists another expected hash for this fixture" };
            results.Add(result);
        }
        return new(results, ImplementationName, PlatformDescription) { Baselines = manifest.Baselines, Suite = suite };
    }

    /// <summary>Executes a fixture input of the script or pack suites and never throws: a runner error is <c>{"runnerError": code}</c>
    /// (Conformance.md §7) and an unexpected exception of the implementation is reported as
    /// <c>{"runnerError": "exception", "exception": "&lt;type&gt;: &lt;message&gt;"}</c> — a defect that never matches an expectation.
    /// This is the delegate the fixture generator uses to cross-check its independent expectations.</summary>
    public static object? ExecuteGuarded(string kind, IReadOnlyDictionary<string, object?> input, Func<string, byte[]> named)
    {
        try { return Execute(kind, input, named); }
        catch (ConformanceException ex) { return Obj(("runnerError", ex.Code)); }
        catch (Exception ex) when (ex is not (OutOfMemoryException or GranularityException)) { return Obj(("runnerError", "exception"), ("exception", ex.GetType().Name + ": " + ex.Message)); }
    }

    /// <summary>Executes one fixture input and returns its canonical result. Expected failures are results (<c>{"error": code}</c>),
    /// never exceptions; a <see cref="ConformanceException"/> means the fixture itself is unusable.</summary>
    /// <param name="input">The fixture's <c>input</c> object.</param>
    /// <param name="character">Returns the bytes of a named input (a character file).</param>
    public static object? Execute(string kind, IReadOnlyDictionary<string, object?> input, Func<string, byte[]> character)
    {
        // The script and pack kinds map their implementations' own outcomes (diagnostics, refusals, pack error codes) themselves; an
        // exception that escapes them is a defect and is never folded into an expected error code.
        if (ScriptKinds.Handles(kind)) return ScriptKinds.Execute(kind, input, character);
        if (PackKinds.Handles(kind)) return PackKinds.Execute(kind, input, character);
        try
        {
            return kind switch
            {
                "parse" => CharacterModel.Describe(Open(input, character)),
                "lz" => Lz(input),
                "image" => Image(input, character),
                "frame" => Frame(input, character),
                "mouth" => Mouth(input, character),
                "audio" => Audio(input, character),
                "random" => RandomDraws(input),
                "script" => new ScriptSession(input, character).Run(),
                _ => throw new ConformanceException("fixture-kind", "Unknown fixture kind: " + kind),
            };
        }
        catch (Exception ex) when (ErrorCode(ex) is { } code) { return Obj(("error", code)); }
    }

    /// <summary>The canonical error code of a runtime exception (Conformance.md §7): the format library's own code, or the
    /// class of a refusal that carries none. Null for anything else (a defect: it is not hidden as an expected error).</summary>
    public static string? ErrorCode(Exception ex) => ex switch
    {
        AcsFormatException f => f.Code,
        NotSupportedException => "not-supported",
        ArgumentException => "invalid-argument",
        _ => null,
    };

    // ---------------------------------------------------------------- inputs
    internal static byte[] Bytes(IReadOnlyDictionary<string, object?> input, Func<string, byte[]> character)
    {
        byte[] bytes;
        if (input.GetValueOrDefault("character") is string name)
        {
            bytes = character(name);
            if (input.GetValueOrDefault("characterSha256") is string sha && Sha256(bytes) != sha)
                throw new ConformanceException("input-hash", $"Input '{name}' does not have the SHA-256 the fixture names.");
        }
        else if (input.GetValueOrDefault("bytes") is string inline) bytes = FixtureInputs.Base64(inline);
        else throw new ConformanceException("fixture", "The fixture names no input ('character' or 'bytes').");
        return Mutate(bytes, input.GetValueOrDefault("mutations") as IEnumerable<object?>);
    }
    /// <summary>Applies the mutation list of a malformed-input fixture, in order (Conformance.md §4).</summary>
    public static byte[] Mutate(byte[] source, IEnumerable<object?>? mutations)
    {
        if (mutations == null) return source;
        var bytes = source.ToList();
        foreach (var m in mutations.Cast<IReadOnlyDictionary<string, object?>>())
        {
            string op = In.Text(m, "op"); int offset = (int)In.Int(m, "offset", 0);
            switch (op)
            {
                case "truncate": bytes.RemoveRange((int)In.Int(m, "length"), bytes.Count - (int)In.Int(m, "length")); break;
                case "set": { byte[] v = Convert.FromHexString(In.Text(m, "hex")); for (int i = 0; i < v.Length; i++) bytes[offset + i] = v[i]; break; }
                case "u16": { int v = (int)In.Int(m, "value"); bytes[offset] = (byte)v; bytes[offset + 1] = (byte)(v >> 8); break; }
                case "u32": { long v = In.Int(m, "value"); for (int i = 0; i < 4; i++) bytes[offset + i] = (byte)(v >> (8 * i)); break; }
                case "append": bytes.AddRange(Convert.FromHexString(In.Text(m, "hex"))); break;
                case "insert": bytes.InsertRange(offset, Convert.FromHexString(In.Text(m, "hex"))); break;
                default: throw new ConformanceException("fixture", "Unknown mutation: " + op);
            }
        }
        return bytes.ToArray();
    }
    static ICharacterSource Open(IReadOnlyDictionary<string, object?> input, Func<string, byte[]> character)
        => CharacterFile.Open(Bytes(input, character), "fixture");
    static IAcsDocument Document(ICharacterSource source) => source switch
    {
        AcsCharacterSource a => a.Document,
        Acs15CharacterSource l => l.Document,
        _ => throw new ConformanceException("fixture", "Unsupported character source."),
    };

    // ---------------------------------------------------------------- C3: LZ
    static object? Lz(IReadOnlyDictionary<string, object?> input)
    {
        byte[] stream = FixtureInputs.Base64(In.Text(input, "stream"));
        byte[] output = ImageCompression.Decode(stream, (int)In.Int(input, "size"), requireCompleteStream: In.Flag(input, "complete"));
        return Obj(("length", output.Length), ("sha256", Sha256(output)));
    }

    // ---------------------------------------------------------------- C4, C5: one image
    static object? Image(IReadOnlyDictionary<string, object?> input, Func<string, byte[]> character)
    {
        var document = Document(Open(input, character));
        uint index = (uint)In.Int(input, "image");
        var indexed = document.DecodeIndexedImage(index);
        var visible = new byte[indexed.Width * indexed.Height];
        for (int y = 0; y < indexed.Height; y++) for (int x = 0; x < indexed.Width; x++) visible[y * indexed.Width + x] = indexed.At(x, y);
        var rgba = document.DecodeImage(index);
        return Obj(("width", indexed.Width), ("height", indexed.Height), ("indices", Sha256(visible)), ("rgba", Sha256(rgba.Pixels)));
    }

    // ---------------------------------------------------------------- C6: one composed frame
    static object? Frame(IReadOnlyDictionary<string, object?> input, Func<string, byte[]> character)
    {
        var source = Open(input, character);
        var (a, f) = FrameOf(source.Character, input);
        using var resources = new CharacterResources(source);
        var bitmap = resources.ComposeFrame(a, f);
        return Obj(("width", bitmap.Width), ("height", bitmap.Height), ("rgba", Sha256(bitmap.Pixels)));
    }
    static (int Animation, int Frame) FrameOf(Character c, IReadOnlyDictionary<string, object?> input)
    {
        string name = In.Text(input, "animation");
        int a = Array.FindIndex(c.Animations, x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (a < 0) throw new AcsFormatException("animation-index", "Missing animation.");
        int f = (int)In.Int(input, "frame");
        if ((uint)f >= (uint)c.Animations[a].Frames.Length) throw new AcsFormatException("frame-index", "Missing frame.");
        return (a, f);
    }

    // ---------------------------------------------------------------- C7: one mouth frame
    static object? Mouth(IReadOnlyDictionary<string, object?> input, Func<string, byte[]> character)
    {
        var source = Open(input, character);
        var (a, f) = FrameOf(source.Character, input);
        int shape = (int)In.Int(input, "shape");
        var frame = source.Character.Animations[a].Frames[f];
        var check = MouthEligibility.Check(MouthOverlayRecords.Read(frame.MouthOverlayBytes), (MouthShape)shape, frame.Layers.Length, source.Character.Images.Length);
        if (MouthRefusal(check) is { } refusal) return Obj(("refusal", refusal));
        using var resources = new CharacterResources(source);
        var bitmap = resources.ComposeMouthFrame(a, f, (MouthShape)shape);
        return Obj(("width", bitmap.Width), ("height", bitmap.Height), ("rgba", Sha256(bitmap.Pixels)),
            ("replace", check.Record!.ReplaceFlag == 1), ("image", (long)check.Record.ImageIndex), ("x", check.Record.X), ("y", check.Record.Y));
    }
    /// <summary>The refusal code of the mouth rule, in its normative order (Conformance.md §7), or null when the shape is drawn.</summary>
    public static string? MouthRefusal(MouthShapeCheck check)
        => !check.ShapeDefined ? "mouth-shape" : !check.HasLayers ? "mouth-no-layers" : check.TooManyRecords ? "mouth-too-many-records"
         : check.Matches == 0 ? "mouth-shape-missing" : check.Matches > 1 ? "mouth-shape-duplicate"
         : check.ImageOutOfRange ? MouthEligibility.ImageOutOfRangeCode : check.ReservedFlags ? "mouth-replace-flag" : null;

    // ---------------------------------------------------------------- C8: one sound
    static object? Audio(IReadOnlyDictionary<string, object?> input, Func<string, byte[]> character)
    {
        WaveAudio wave;
        if (input.GetValueOrDefault("wave") is string inline) wave = WaveAudio.Read(FixtureInputs.Base64(inline));
        else
        {
            var source = Open(input, character); int index = (int)In.Int(input, "sound");
            if ((uint)index >= (uint)source.Character.Sounds.Length) throw new AcsFormatException("sound-index", "Missing sound.");
            wave = source.ReadSound(index);
        }
        return Pcm.Describe(wave);
    }

    // ---------------------------------------------------------------- C9: the random generator
    static object? RandomDraws(IReadOnlyDictionary<string, object?> input)
    {
        var random = new AgentRandom(In.Int(input, "seed"));
        var state = random.State;
        var values = new List<object?>();
        foreach (var draw in In.List(input, "draws"))
        {
            long bound = draw is long n ? n : throw new ConformanceException("fixture", "A draw is an integer bound (0 = one raw 32-bit word).");
            values.Add(bound == 0 ? random.NextUInt32() : (long)random.NextInt((int)bound));
        }
        return Obj(("state", List((long)state.S0, (long)state.S1, (long)state.S2, (long)state.S3)), ("values", values));
    }
}

/// <summary>Typed access to fixture input members.</summary>
static class In
{
    public static string Text(IReadOnlyDictionary<string, object?> o, string key)
        => o.GetValueOrDefault(key) as string ?? throw new ConformanceException("fixture", $"Input member '{key}' (text) is missing.");
    public static string? TextOrNull(IReadOnlyDictionary<string, object?> o, string key) => o.GetValueOrDefault(key) as string;
    public static long Int(IReadOnlyDictionary<string, object?> o, string key)
        => o.GetValueOrDefault(key) is long n ? n : throw new ConformanceException("fixture", $"Input member '{key}' (integer) is missing.");
    public static long Int(IReadOnlyDictionary<string, object?> o, string key, long fallback) => o.GetValueOrDefault(key) is long n ? n : fallback;
    public static bool Flag(IReadOnlyDictionary<string, object?> o, string key, bool fallback = false) => o.GetValueOrDefault(key) is bool b ? b : fallback;
    public static bool? FlagOrNull(IReadOnlyDictionary<string, object?> o, string key) => o.GetValueOrDefault(key) as bool?;
    public static IReadOnlyDictionary<string, object?>? Map(IReadOnlyDictionary<string, object?> o, string key) => o.GetValueOrDefault(key) as IReadOnlyDictionary<string, object?>;
    public static IReadOnlyList<object?> List(IReadOnlyDictionary<string, object?> o, string key)
        => (o.GetValueOrDefault(key) as IEnumerable<object?>)?.ToList() ?? throw new ConformanceException("fixture", $"Input member '{key}' (list) is missing.");
    public static IReadOnlyList<object?> ListOrEmpty(IReadOnlyDictionary<string, object?> o, string key)
        => (o.GetValueOrDefault(key) as IEnumerable<object?>)?.ToList() ?? [];
}

/// <summary>Input files of a fixture set: <c>inputs/&lt;name&gt;.b64</c>, standard base64 text of the binary input (line breaks ignored).</summary>
public static class FixtureInputs
{
    public static string PathOf(string name) => "inputs/" + name + ".b64";
    public static byte[] Read(Func<string, byte[]> readFile, string name) => Base64(System.Text.Encoding.ASCII.GetString(readFile(PathOf(name))));
    public static byte[] Base64(string text) => Convert.FromBase64String(string.Concat(text.Where(c => !char.IsWhiteSpace(c))));
    /// <summary>Base64 text in 100-character lines (LF).</summary>
    public static string ToBase64Text(ReadOnlySpan<byte> bytes)
    {
        string all = Convert.ToBase64String(bytes); var text = new System.Text.StringBuilder(all.Length + all.Length / 100 + 2);
        for (int i = 0; i < all.Length; i += 100) text.Append(all, i, Math.Min(100, all.Length - i)).Append('\n');
        return text.ToString();
    }
}

/// <summary>The portable description of decoded audio (Conformance.md §5.5): 16-bit little-endian interleaved PCM.</summary>
public static class Pcm
{
    /// <summary>Codec tag, sample rate, channels, sample frames and the SHA-256 of the PCM16 samples. 8-bit PCM is widened as
    /// (sample − 128) × 256; an MPEG stream (decoded by the platform) has no portable samples: <c>pcm16</c> is null.</summary>
    public static SortedDictionary<string, object?> Describe(WaveAudio wave)
    {
        ArgumentNullException.ThrowIfNull(wave);
        if (wave.PlayableFormat != WavePlayableFormat.PcmWave)
            return Obj(("codec", wave.SourceCodec), ("sampleRate", wave.SampleRate), ("channels", wave.Channels),
                ("frames", Round(wave.DurationMs * wave.SampleRate / 1000)), ("pcm16", null));
        byte[] samples = Samples16(wave);
        return Obj(("codec", wave.SourceCodec), ("sampleRate", wave.SampleRate), ("channels", wave.Channels),
            ("frames", samples.Length / 2 / wave.Channels), ("pcm16", Sha256(samples)));
    }
    /// <summary>SHA-256 of the PCM16 samples (null for an MPEG stream).</summary>
    public static string? Hash(WaveAudio wave) => wave.PlayableFormat == WavePlayableFormat.PcmWave ? Sha256(Samples16(wave)) : null;

    static byte[] Samples16(WaveAudio wave)
    {
        ReadOnlySpan<byte> riff = wave.ToArray();
        for (int p = 12; p + 8 <= riff.Length;)
        {
            int size = (int)BinaryPrimitives.ReadUInt32LittleEndian(riff[(p + 4)..]);
            if (riff.Slice(p, 4).SequenceEqual("data"u8))
            {
                var data = riff.Slice(p + 8, Math.Min(size, riff.Length - p - 8));
                if (wave.BitsPerSample == 16) return data[..(data.Length & ~1)].ToArray();
                var wide = new byte[data.Length * 2];
                for (int i = 0; i < data.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(wide.AsSpan(i * 2), (short)((data[i] - 128) * 256));
                return wide;
            }
            p += 8 + size + (size & 1);
        }
        throw new ConformanceException("audio", "The playable PCM has no data chunk.");
    }
}
