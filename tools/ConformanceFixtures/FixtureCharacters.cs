using System.Text;
using CharacterRuntime.Acs;
using CharacterRuntime.Tests;
using CharacterRuntime.Tests.Baseline;
using CharacterRuntime.Tests.Legacy;
using static CharacterRuntime.Tests.Baseline.SyntheticAcs;

namespace CharacterRuntime.Conformance.Fixtures;

/// <summary>
/// The input characters of the conformance fixtures. Every byte is produced by committed code: the baseline character
/// (<see cref="SyntheticAcs.Character"/>), the runtime-services character (<see cref="RuntimeCharacter"/>), the synthetic ACS 1.5 files
/// (<see cref="Acs15Fixtures"/>) and the characters defined here. No corpus character is used.
/// </summary>
static class FixtureCharacters
{
    public static IReadOnlyDictionary<string, byte[]> All()
    {
        var map = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["baseline"] = SyntheticAcs.Character(),
            ["runtime"] = RuntimeCharacter.Bytes(),
            ["runtime-gesture"] = RuntimeCharacter.Bytes(gestureSpelling: true),
            ["runtime-nostates"] = RuntimeCharacter.Bytes(withStates: false),
            ["behavior"] = Behavior(),
            ["meta"] = Meta(0x00000220 | CharacterStyle.SizeToText),
            ["meta-nopace"] = Meta(0x00000220 | CharacterStyle.NoAutoPace | CharacterStyle.NoAutoHide),
            ["show-missing"] = ShowVariant(["Missing"]),
            ["show-empty"] = ShowVariant(["Empty"]),
            ["duplicate-state"] = Build(8, 8, 0, [0x00ff00ff, 0x00102030], [("SHOWING", ["A"]), ("SHOWING", ["A"])],
                [new("A", 2, "", [new(10, [(0, 0, 0)])])], [Image(4, 4, new byte[16].Select(_ => (byte)1).ToArray(), 0, false, false)], [], new Guid("a5b2c3d4-0000-4000-8000-0000000011d5")),
        };
        map["state-case"] = Build(8, 8, 0, [0x00ff00ff, 0x00102030], [("Greeting", ["B"]), ("GREETING", ["A"])],
            [new("A", 2, "", [new(10, [(0, 0, 0)])]), new("B", 2, "", [new(10, [(0, 2, 2)])])], [Image(4, 4, Solid(4, 4, 1), 0, false, false)], [], new Guid("a5b2c3d4-0000-4000-8000-00000000ca5e"));
        map["duplicate-animation"] = Build(8, 8, 0, [0x00ff00ff, 0x00102030], [],
            [new("Wave", 2, "", [new(10, [(0, 0, 0)])]), new("WAVE", 2, "", [new(10, [(0, 2, 2)])])], [Image(4, 4, Solid(4, 4, 1), 0, false, false)], [], new Guid("a5b2c3d4-0000-4000-8000-0000000d0b1e"));
        foreach (var (name, bytes) in Acs15Fixtures.All())
            if (name is "fixture131.acs" or "fixture130.acs" or "plain131.acs" or "damaged131.acs") map["acs15-" + name[..^4]] = bytes;
        return map;
    }

    static byte[] Solid(int w, int h, byte value) => Enumerable.Repeat(value, w * h).ToArray();

    // ------------------------------------------------------------------------------------------------------------ behavior
    /// <summary>The behavior character: canvas 16 × 12, key index 0. Images: 0 R, 1 G, 2 B, 3 C, 4 Y (solid 8 × 6 blocks of
    /// palette indices 1–5), 5 a mouth image (4 × 2, index 6), 6 an image with a pixel index outside the palette (undecodable), 7 an image
    /// whose pixels use palette entry 7 (reserved high byte set). All frames last 100 ms unless stated.</summary>
    public const int R = 0, G = 1, B = 2, C = 3, Y = 4, MouthImage = 5, BadImage = 6, ReservedImage = 7;
    static byte[] Behavior()
    {
        uint[] palette = [0x00ff00ff, 0x00d02020, 0x0020b020, 0x002020d0, 0x0020c0c0, 0x00e0e020, 0x00101010, 0x7f804020];
        var images = new List<byte[]>
        {
            Image(8, 6, Solid(8, 6, 1), 0, compressed: false, region: false),
            Image(8, 6, Solid(8, 6, 2), 0, compressed: true, region: false),
            Image(8, 6, Solid(8, 6, 3), 0, compressed: true, region: true),
            Image(8, 6, Solid(8, 6, 4), 0, compressed: false, region: false),
            Image(8, 6, Solid(8, 6, 5), 0, compressed: true, region: false),
            Image(4, 2, Solid(4, 2, 6), 0, compressed: false, region: false),
            Image(3, 3, [1, 1, 1, 1, 200, 1, 1, 1, 1], 0, compressed: false, region: false),
            Image(5, 3, Enumerable.Range(0, 15).Select(i => (byte)(i % 4 == 0 ? 0 : 7)).ToArray(), 0, compressed: true, region: false),
        };
        // T = a frame showing one image at (4, 3); E = an image-less frame. ms in ticks of 10 ms.
        SFrame T(int image, ushort ticks = 10, short exit = -1, (int, int)[]? br = null, byte[]? mouth = null) => new(ticks, [(image, 4, 3)], -1, exit, br, mouth);
        SFrame E(ushort ticks = 10, short exit = -1, (int, int)[]? br = null) => new(ticks, [], -1, exit, br);
        byte[] allMouths = Enumerable.Range(0, 7).SelectMany(t => Mouth(t, MouthImage, (short)(5 + t), 5)).ToArray();
        byte[] rangeMouths = Mouth(0, 200, 5, 5).Concat(Mouth(1, MouthImage, 6, 6)).Concat(Mouth(2, MouthImage, 6, 6, replace: 1)).ToArray();
        byte[] eightMouths = Enumerable.Range(0, 8).SelectMany(t => Mouth(t % 7, MouthImage, 5, 5)).ToArray();
        var animations = new List<SAnimation>
        {
            // Presentation state machine (RT §7): what stays presented after natural completion.
            new("RG", 2, "", [T(R), T(G)]),
            new("REmpty", 2, "", [T(R), E()]),
            new("RG0", 2, "", [T(R), T(G, 0)]),
            new("REmpty0", 2, "", [T(R), E(0)]),
            new("REmptyEmpty0", 2, "", [T(R), E(), E(0)]),
            new("REmptyC0", 2, "", [T(R), E(), T(C, 0)]),
            new("RSkipGBEmpty0", 2, "", [T(R, br: [(3, 100)]), T(G), T(B), E(0)]),
            new("RSkipGBEmpty", 2, "", [T(R, br: [(3, 100)]), T(G), T(B), E()]),
            new("RSkipGEmptyY0", 2, "", [T(R, br: [(3, 100)]), T(G), E(), T(Y, 0)]),
            new("AllZero", 2, "", [T(G, 0), T(B, 0)]),
            new("FirstEmpty", 2, "", [E(), T(R)]),
            // Branch selection (RT §5).
            new("BranchFirstZero", 2, "", [T(R, br: [(3, 0), (2, 60)]), T(G), T(B), T(C)]),
            new("BranchZeroOnly", 2, "", [T(R, br: [(2, 0)]), T(G, br: [(3, 50)]), T(B), T(C)]),
            new("BranchSum", 2, "", [T(R, br: [(2, 70), (3, 70)]), T(G), T(B), T(C)]),
            new("BranchInvalid", 2, "", [T(R, br: [(2, 40), (9, 40), (3, 40)]), T(G), T(B), T(C)]),
            new("BranchDup", 2, "", [T(R, br: [(2, 30), (2, 30), (3, 20)]), T(G), T(B), T(C)]),
            new("BranchBack", 2, "", [T(R), T(G, br: [(0, 50)]), T(B)]),
            new("BranchLast", 2, "", [T(R), T(G, br: [(0, 50)])]),
            new("BranchZeroDur", 2, "", [T(R), E(0, br: [(3, 50)]), T(G), T(B)]),
            new("Branch4", 2, "", [T(R, br: [(1, 10), (1, 10), (1, 10), (1, 10)]), T(G)]),
            new("Return3", 3, "", [T(R)]),
            new("ZeroLoop", 2, "", [T(R, 0, br: [(0, 100)])]),
            // Exit paths (RT §6): the first frame lasts 500 ms so that a stop lands inside it.
            new("ExitJump", 2, "", [T(R, 50, exit: 2), T(G), T(B, exit: 3), T(C)]),
            new("ExitMinus2", 2, "", [T(R, 50, exit: -2), T(G, exit: -2, br: [(3, 100)]), T(B), T(C)]),
            new("ExitMinus2Branch", 2, "", [T(R, 50, exit: -2, br: [(2, 50)]), T(G), T(B, exit: -2), T(C)]),
            new("ExitBelow", 2, "", [T(R, 50, exit: -3), T(G)]),
            new("ExitOut", 2, "", [T(R, 50, exit: 9), T(G)]),
            new("ExitCycle1", 2, "", [T(R, 50, exit: 1), T(G, exit: 1)]),
            new("ExitCycle2", 2, "", [T(R, 50, exit: 1), T(G, exit: 2), T(B, exit: 1)]),
            new("ExitRandomLoop", 2, "", [T(R, 50, exit: 1), T(G, 1, exit: -2, br: [(1, 100)])]),
            new("ExitChain", 2, "", [T(R, 50, exit: 1), T(G, 30, exit: 2), T(B, 30, exit: -1), T(C)]),
            // Returns (RT §6).
            new("Ret0", 0, "RetTarget", [T(R, 30, exit: 1), T(G)]),
            new("RetTarget", 0, "RetChain", [T(B), T(C)]),
            new("RetChain", 2, "", [T(Y)]),
            new("RetMissing", 0, "Nowhere", [T(R)]),
            new("RetSelf", 0, "RetSelf", [T(R), T(G)]),
            new("Ret1", 1, "", [T(R, exit: 1), T(G)]),
            // Mouths: a speaking frame; a frame whose Closed record names an image that does not exist; a frame with eight records.
            new("Mouthy", 2, "", [T(R, mouth: allMouths), T(G, mouth: rangeMouths), T(B, mouth: eightMouths)]),
            new("MouthRest", 2, "", [T(G, mouth: rangeMouths)]),
            // Composition: an undecodable layer between two decodable ones; a reserved palette byte.
            new("Compose", 2, "", [new(10, [(R, 0, 0), (BadImage, 2, 2), (G, 6, 4)]), new(10, [(ReservedImage, 1, 1), (R, 9, 7)]), new(10, [(Y, -3, -2), (B, 12, 9)])]),
        };
        var states = new List<(string, string[])>
        {
            ("SHOWING", ["RG0"]), ("HIDING", ["RG"]), ("MULTI", ["RG", "REmpty", "RG0", "Nowhere"]), ("EMPTYSTATE", []), ("BADSTATE", ["Nowhere"]),
        };
        return Build(16, 12, 0, palette, states, animations, images, [], new Guid("a5b2c3d4-0000-4000-8000-0000000b0008"));
    }

    static byte[] ShowVariant(string[] showing)
    {
        var images = new List<byte[]> { Image(8, 6, Solid(8, 6, 1), 0, false, false) };
        var animations = new List<SAnimation> { new("Greet", 2, "", [new(10, [(0, 0, 0)]), new(10, [(0, 2, 2)])]), new("Empty", 2, "", []) };
        return Build(16, 12, 0, [0x00ff00ff, 0x00d02020], [("SHOWING", showing), ("HIDING", showing)], animations, images, [],
            new Guid(showing[0] == "Empty" ? "a5b2c3d4-0000-4000-8000-00000000e0e0" : "a5b2c3d4-0000-4000-8000-00000000d0d0"));
    }

    // ------------------------------------------------------------------------------------------------------------ meta
    /// <summary>A character with every header part: TTS block (Czech voice metadata), balloon block (2 lines of 12 characters), icon,
    /// two localized names, key index 3, and a file trailer. Animations: RestPose (mouth overlays), Talk (looping, the Speaking state).</summary>
    static byte[] Meta(uint style)
    {
        const byte key = 3;
        uint[] palette = [0x00102030, 0x00c04010, 0x0020a040, 0x00ff00ff, 0x00e0e0e0];
        var images = new List<byte[]>
        {
            Image(10, 8, Enumerable.Range(0, 80).Select(i => (byte)(i % 11 == 0 ? key : 1)).ToArray(), key, compressed: true, region: true),
            Image(4, 2, Solid(4, 2, 2), key, compressed: false, region: false),
            Image(4, 2, Solid(4, 2, 4), key, compressed: true, region: false),
        };
        byte[] mouths = Enumerable.Range(0, 7).SelectMany(t => Mouth(t, 1 + t % 2, 3, 4, ux: 2, uy: 1)).ToArray();
        SFrame F(short exit = -1, (int, int)[]? br = null, byte[]? mouth = null) => new(10, [(0, 1, 1)], -1, exit, br, mouth);
        var animations = new List<SAnimation>
        {
            new("RestPose", 2, "", [F(mouth: mouths)]),
            new("Talk", 2, "", [F(exit: 1, br: [(0, 100)], mouth: mouths), F()]),
            new("Greet", 2, "", [F(), F()]),
        };
        var tts = new TtsMetadata(new Guid("ca141fd0-ac7f-11d1-97a3-0060082730ff"), new Guid("11111111-2222-3333-4444-555555555555"), 150, -1,
            new TtsVoice(0x0405, "Czech", 2, 30, "Casual"));
        var balloon = new BalloonMetadata(2, 12, 0x00000000, 0x00e1ffff, 0x00800000, "Tahoma", -13, 700, 0, 1);
        return FixtureAcs.Build(12, 10, key, style, 2, palette, CharacterMetadataCodec.Write(tts), CharacterMetadataCodec.Write(balloon),
            icon: [1, .. U32(6), 0x49, 0x43, 0x4f, 0x4e, 0x31, 0x00, .. U32(4), 0x4d, 0x41, 0x53, 0x4b],
            names: [(0x0409, "Meta", "Conformance metadata character", "extra"), (0x0405, "Zkušební postava", "Příliš žluťoučký kůň", "")],
            states: [("SPEAKING", ["Talk"]), ("SHOWING", ["Greet"])], animations, images, [], new Guid("a5b2c3d4-0000-4000-8000-00000000e7a0"),
            trailer: Encoding.ASCII.GetBytes("TRAILER"));
    }
    static byte[] U32(uint v) => [(byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24)];
}

/// <summary>A general ACS 2.1 writer for fixture characters that need header parts the baseline writer does not produce (TTS and balloon
/// blocks, an icon, several names, a file trailer). Layout as in <see cref="SyntheticAcs.Build"/>: header first, then names, animation
/// bodies, images, sounds and the three indexes.</summary>
static class FixtureAcs
{
    static void Str(BinaryWriter w, string value) { w.Write((uint)value.Length); if (value.Length > 0) { w.Write(Encoding.Unicode.GetBytes(value)); w.Write((ushort)0); } }
    static byte[] Block(Action<BinaryWriter> write) { using var s = new MemoryStream(); using var w = new BinaryWriter(s); write(w); return s.ToArray(); }

    public static byte[] Build(ushort width, ushort height, byte key, uint style, uint headerWord, uint[] palette, byte[]? tts, byte[]? balloon, byte[] icon,
        IReadOnlyList<(ushort Language, string Name, string Description, string Extra)> names, IReadOnlyList<(string Name, string[] Animations)> states,
        IReadOnlyList<SAnimation> animations, IReadOnlyList<byte[]> images, IReadOnlyList<byte[]> sounds, Guid id, byte[]? trailer = null)
    {
        byte[] nameBlock = Block(w => { w.Write((ushort)names.Count); foreach (var n in names) { w.Write(n.Language); Str(w, n.Name); Str(w, n.Description); Str(w, n.Extra); } });
        byte[] header = Block(w =>
        {
            w.Write((ushort)1); w.Write((ushort)2); w.Write(0u); w.Write((uint)nameBlock.Length); w.Write(id.ToByteArray());
            w.Write(width); w.Write(height); w.Write(key); w.Write(style); w.Write(headerWord);
            if (tts != null) w.Write(tts);
            if (balloon != null) w.Write(balloon);
            w.Write((uint)palette.Length); foreach (uint c in palette) w.Write(c);
            w.Write(icon);
            w.Write((ushort)states.Count);
            foreach (var (name, list) in states) { Str(w, name); w.Write((ushort)list.Length); foreach (string a in list) Str(w, a); }
        });
        byte[] Animation(SAnimation a) => Block(w =>
        {
            Str(w, a.Name.ToUpperInvariant()); w.Write(a.ReturnType); Str(w, a.ReturnName); w.Write((ushort)a.Frames.Length);
            foreach (var f in a.Frames)
            {
                w.Write((ushort)f.Layers.Length);
                foreach (var (image, x, y) in f.Layers) { w.Write((uint)image); w.Write(x); w.Write(y); }
                w.Write(f.Sound); w.Write(f.Ticks); w.Write(f.Exit);
                var branches = f.Branches ?? []; w.Write((byte)branches.Length);
                foreach (var (target, percent) in branches) w.Write((uint)(target & 0xffff) | ((uint)percent << 16));
                var mouth = f.Mouth ?? []; w.Write((byte)(mouth.Length / 14)); w.Write(mouth);
            }
            w.Write(a.Tail ?? []);
        });
        using var file = new MemoryStream(); using var output = new BinaryWriter(file);
        output.Write(0xabcdabc3u); output.Write(new byte[32]);
        (uint Offset, uint Length) Put(byte[] data) { var p = ((uint)file.Position, (uint)data.Length); output.Write(data); return p; }
        var h = Put(header); var n = Put(nameBlock);
        var blocks = animations.Select(a => Put(Animation(a))).ToArray();
        var im = images.Select(Put).ToArray(); var so = sounds.Select(Put).ToArray();
        var ai = Put(Block(w => { w.Write((uint)animations.Count); for (int i = 0; i < animations.Count; i++) { Str(w, animations[i].Name); w.Write(blocks[i].Offset); w.Write(blocks[i].Length); } }));
        byte[] Index((uint Offset, uint Length)[] assets) => Block(w => { w.Write((uint)assets.Length); foreach (var item in assets) { w.Write(item.Offset); w.Write(item.Length); w.Write(0u); } });
        var ii = Put(Index(im)); var si = Put(Index(so));
        if (trailer != null) output.Write(trailer);
        file.Position = 4; foreach (var loc in new[] { h, ai, ii, si }) { output.Write(loc.Offset); output.Write(loc.Length); }
        file.Position = h.Offset + 4; output.Write(n.Offset);
        return file.ToArray();
    }
}
