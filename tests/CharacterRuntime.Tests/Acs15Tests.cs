using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterRuntime.Tests.Baseline;
using CharacterRuntime.Tests.Legacy;
using Xunit;

namespace CharacterRuntime.Tests;

/// <summary>ACS 1.5 support on original synthetic fixtures (no corpus): compound-file container, raw ACS 1.5 reader, failure isolation and
/// direct playback through the existing runtime.</summary>
public sealed class Acs15Tests
{
    static AcsFormatException Refuse(byte[] bytes) => Assert.Throws<AcsFormatException>(() => CompoundFile.Open(bytes));
    static byte[] Sha(ReadOnlySpan<byte> b) => SHA256.HashData(b);

    // ------------------------------------------------------------------------------------------------ compound-file container
    [Theory]
    [InlineData(3, 0)]
    [InlineData(4, 0)]
    [InlineData(3, 120)]
    public void CompoundFileReturnsEveryRootStreamByteExact(int version, int extraFat)
    {
        var streams = Acs15Fixtures.Streams(Acs15Fixtures.Full131());
        streams.Add(("large.bin", Enumerable.Range(0, 70_000).Select(i => (byte)(i * 7)).ToArray())); // regular (non-mini) stream
        streams.Add(("empty", []));
        byte[] file = CfbWriter.Write(streams, version, Acs15Fixtures.RootClsid, extraFat);
        var cfb = CompoundFile.Open(file);
        Assert.Equal(version, cfb.MajorVersion); Assert.Equal(version == 4 ? 4096 : 512, cfb.SectorSize);
        Assert.Equal(extraFat > 0 ? 1 : 0, cfb.DifatSectors);
        Assert.Equal(Acs15Fixtures.RootClsid, cfb.RootClsid);
        Assert.Equal(streams.Count, cfb.Streams.Count);
        foreach (var (name, data) in streams)
        {
            var s = cfb.Find(name.ToUpperInvariant())!; // CFB lookup is case-insensitive
            Assert.Equal(data.Length, s.Length);
            Assert.Equal(data.Length is > 0 and < 4096, s.InMiniStream);
            Assert.Equal(Sha(data), Sha(cfb.Read(s)));
        }
        Assert.Null(cfb.Find("missing"));
    }

    [Fact]
    public void NestedStorageStreamsAreNeverRootStreams()
    {
        var nested = new CfbWriter.Nested("Inner", [("anim1.aaf", new byte[100]), ("secret", new byte[5000])]);
        var cfb = CompoundFile.Open(CfbWriter.Write([("char.acf", new byte[50])], nested: nested));
        Assert.Equal(["char.acf"], cfb.Streams.Select(s => s.Name));
        Assert.Equal(1, cfb.NestedStorages);
        Assert.Null(cfb.Find("anim1.aaf")); Assert.Null(cfb.Find("secret"));
    }

    static byte[] Small() => CfbWriter.Write([("char.acf", new byte[100]), ("anim1.aaf", Enumerable.Repeat((byte)3, 6000).ToArray())]);
    static int Sector(int n) => (n + 1) * 512;
    static uint FirstFatSector(byte[] f) => BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(76));
    static uint DirectoryStart(byte[] f) => BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(48));
    static void SetFat(byte[] f, int entry, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(f.AsSpan(Sector((int)FirstFatSector(f)) + entry * 4), value);
    static int Entry(byte[] f, int index) => Sector((int)DirectoryStart(f)) + index * 128;

    [Fact]
    public void MalformedContainersAreRefusedDeterministically()
    {
        var good = Small(); CompoundFile.Open(good);
        byte[] M(Action<byte[]> change) { var b = (byte[])good.Clone(); change(b); return b; }
        Assert.Contains("signature", Refuse(M(b => b[0] = 0)).Message);
        Assert.Contains("byte order", Refuse(M(b => b[28] = 0)).Message);
        Assert.Contains("sector shift", Refuse(M(b => b[30] = 10)).Message);
        Assert.Contains("version 5", Refuse(M(b => b[26] = 5)).Message);
        Assert.Contains("mini sector shift", Refuse(M(b => b[32] = 7)).Message);
        Assert.Contains("cutoff", Refuse(M(b => b[57] = 0x20)).Message);
        Assert.Contains("Truncated", Refuse(good[..300]).Message);
        // anim1.aaf starts at sector 0 (first chain written): a FAT cycle 0 -> 0
        Assert.Contains("cyclic", Refuse(M(b => SetFat(b, 1, 0))).Message);
        Assert.Contains("cyclic", Refuse(M(b => SetFat(b, 0, 0))).Message);
        Assert.Contains("invalid sector", Refuse(M(b => SetFat(b, 0, 9999))).Message);
        // Directory: stream size larger than its chain; root child out of range; a cycle in the sibling tree
        Assert.Contains("does not match", Refuse(M(b => BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(Entry(b, 2) + 120), 9000))).Message);
        Assert.Contains("outside the directory", Refuse(M(b => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(Entry(b, 0) + 76), 77))).Message);
        Assert.Contains("referenced twice", Refuse(M(b => { int root = (int)BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(Entry(b, 0) + 76)); BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(Entry(b, root) + 68), (uint)root); })).Message);
        Assert.Contains("name length", Refuse(M(b => b[Entry(b, 1) + 64] = 99)).Message);
        Assert.Contains("unsupported type", Refuse(M(b => b[Entry(b, 1) + 66] = 9)).Message);
        Assert.Contains("not the root", Refuse(M(b => b[Entry(b, 0) + 66] = 1)).Message);
        // Duplicate names (case-insensitive) are ambiguous
        Assert.Contains("Ambiguous", Refuse(CfbWriter.Write([("char.acf", new byte[10]), ("CHAR.ACF", new byte[10])])).Message);
        // Two streams sharing sectors (the second stream's start is set to the first stream's chain)
        var two = CfbWriter.Write([("a", new byte[5000]), ("b", new byte[5000])]);
        Assert.Contains("already used", Refuse(Mutate(two, b => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(Entry(b, 2) + 116), BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(Entry(b, 1) + 116))))).Message);
        // A directory chain that runs into the FAT
        Assert.Contains("already used", Refuse(M(b => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(48), FirstFatSector(b)))).Message);
        // Mini stream: a mini chain past the mini stream
        var withMini = CfbWriter.Write([("char.acf", new byte[100])]);
        Assert.Contains("mini", Refuse(Mutate(withMini, b => BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(Entry(b, 1) + 120), 200))).Message);
        // Policy limits
        var limited = Assert.Throws<AcsFormatException>(() => CompoundFile.Open(good, new CompoundFileLimits(MaxStreamBytes: 1000)));
        Assert.Equal("limit", limited.Code);
    }
    static byte[] Mutate(byte[] source, Action<byte[]> change) { var b = (byte[])source.Clone(); change(b); return b; }

    [Fact]
    public void FuzzedContainersAndCharactersNeverEscapeAsAnythingButFormatErrors()
    {
        var random = new Random(1515);
        var seeds = Acs15Fixtures.All().Where(f => f.Bytes.Length < 200_000).Select(f => f.Bytes).ToArray();
        var clock = Stopwatch.StartNew(); int refused = 0, opened = 0;
        for (int i = 0; i < 1500; i++)
        {
            var b = (byte[])seeds[i % seeds.Length].Clone();
            int edits = 1 + random.Next(8);
            for (int k = 0; k < edits; k++)
            {
                int at = random.Next(100) < 40 ? random.Next(Math.Min(b.Length, 1024)) : random.Next(b.Length);
                b[at] = random.Next(3) switch { 0 => (byte)random.Next(256), 1 => 0xFF, _ => 0 };
            }
            if (random.Next(10) == 0) b = b[..random.Next(b.Length)];
            var one = Stopwatch.StartNew();
            try { var doc = Acs15Document.Open(b, "fuzz"); opened++; foreach (var _ in doc.Character.Animations) { } }
            catch (AcsFormatException) { refused++; }
            Assert.True(one.ElapsedMilliseconds < 5000, $"iteration {i} took {one.ElapsedMilliseconds} ms");
        }
        Assert.True(clock.Elapsed < TimeSpan.FromMinutes(2));
        Assert.True(refused > 100 && opened > 10, $"refused {refused}, opened {opened}");
    }

    // ------------------------------------------------------------------------------------------------ raw reader
    [Fact]
    public void RawReaderReproducesEveryFixtureField()
    {
        var c = Acs15Fixtures.Full131();
        var file = Acs15Reader.Open(Acs15Fixtures.File(c));
        var h = file.Header;
        Assert.Equal(new Acs15Version(0x0001001F), h.Version); Assert.Equal("1.31", h.Version.ToString());
        Assert.Equal((c.Id, c.Name, c.Description, c.Extra, c.Width, c.Height, c.Transparent, c.Style), (h.Id, h.Name, h.Description, h.ExtraDescription, h.Width, h.Height, h.TransparentIndex, h.Style));
        Assert.Equal((c.Tts!.Engine, c.Tts.Mode, c.Tts.Speed, c.Tts.Pitch), (h.Tts!.Engine, h.Tts.Mode, h.Tts.Speed, h.Tts.Pitch));
        Assert.Equal((c.Balloon!.Lines, c.Balloon.PerLine, c.Balloon.Fore, c.Balloon.Back, c.Balloon.Border, c.Balloon.Font, c.Balloon.FontHeight, c.Balloon.Weight),
            (h.Balloon!.Lines, h.Balloon.CharactersPerLine, h.Balloon.Foreground, h.Balloon.Background, h.Balloon.Border, h.Balloon.FontName, h.Balloon.FontHeight, h.Balloon.FontWeight));
        Assert.Equal(c.Balloon.Tail, h.Balloon.Tail);
        Assert.Equal(c.Palette, h.Palette);
        Assert.Equal(c.States.Select(s => s.Name + "=" + string.Join(",", s.Members)), h.States.Select(s => s.Name + "=" + string.Join(",", s.Animations)));
        Assert.Equal(c.Animations.Select(a => (a.Name, a.ReturnName)), h.Animations.Select(a => (a.Name, a.ReturnName)));
        Assert.Equal(Enumerable.Range(1, c.Animations.Length).Select(i => $"anim{i}.aaf"), h.Animations.Select(a => a.StreamName));
        Assert.Empty(file.UnlistedStreams);
        for (int i = 0; i < c.Animations.Length; i++)
        {
            var expected = c.Animations[i]; var content = Acs15Reader.LoadAnimation(file, i); var l = content.Layout;
            Assert.False(l.ChecksumMismatch);
            Assert.Equal((expected.Sounds ?? []).Select(s => Convert.ToHexString(s)), l.Sounds.Select(s => Convert.ToHexString(content.Sound(s))));
            Assert.Equal(expected.Images.Length, l.Images.Length);
            for (int k = 0; k < l.Images.Length; k++)
            {
                Assert.Equal(Acs15Fixtures.Padded(c.Width, c.Height, expected.Images[k], c.Transparent), content.Pixels(l.Images[k]).ToArray());
                Assert.Equal(Acs15Fixtures.Region(Acs15Fixtures.Padded(c.Width, c.Height, expected.Images[k], c.Transparent), c.Width, c.Height, c.Transparent), content.Region(l.Images[k]).ToArray());
            }
            Assert.Equal(expected.Frames.Length, l.Frames.Length);
            for (int f = 0; f < l.Frames.Length; f++)
            {
                var ef = expected.Frames[f]; var af = l.Frames[f];
                Assert.Equal((ef.Image, ef.Duration, ef.Sound, ef.Word6, ef.Word8), (af.Image, af.Duration, af.Sound, af.Word6, af.Word8));
                Assert.Equal((ef.Branches ?? []).Select(b => (uint)b.Target | (uint)b.Percent << 16), af.Branches);
                var em = ef.Mouths ?? [];
                Assert.Equal(em.Length, af.Mouths.Length);
                for (int m = 0; m < em.Length; m++)
                {
                    Assert.Equal(em[m].Empty, af.Mouths[m].IsEmpty); Assert.Equal(em[m].Shape, af.Mouths[m].Shape);
                    if (em[m].Empty) continue;
                    Assert.Equal((em[m].X, em[m].Y, em[m].W, em[m].H, em[m].Flag), (af.Mouths[m].X, af.Mouths[m].Y, af.Mouths[m].Width, af.Mouths[m].Height, af.Mouths[m].Flag));
                    Assert.Equal(Acs15Fixtures.Padded(em[m].W, em[m].H, em[m].Visible, c.Transparent), content.Pixels(af.Mouths[m]).ToArray());
                }
            }
        }
    }

    [Fact]
    public void Version130KeepsItsThreeByteTailAndStyleBit()
    {
        var h = Acs15Reader.Open(Acs15Fixtures.File(Acs15Fixtures.Legacy130())).Header;
        Assert.Equal(30, h.Version.Minor); Assert.Equal(0x1220u, h.Style); Assert.Equal(new byte[3], h.Balloon!.Tail);
        Assert.Equal(16, h.Palette.Length);
        var plain = Acs15Reader.Open(Acs15Fixtures.File(Acs15Fixtures.Plain131())).Header;
        Assert.Null(plain.Tts); Assert.Null(plain.Balloon); Assert.Equal(0x110u, plain.Style);
    }

    [Fact]
    public void HeaderDamageRefusesTheFileWithClearCodes()
    {
        var c = Acs15Fixtures.Plain131();
        Assert.Equal("unsupported-format", Assert.Throws<AcsFormatException>(() => Acs15Reader.Open(CfbWriter.Write([("WordDocument", new byte[600])]))).Code);
        var streams = Acs15Fixtures.Streams(c);
        byte[] With(int index, byte[] data) { var s = streams.ToList(); s[index] = (s[index].Name, data); return CfbWriter.Write(s); }
        Assert.Equal("unsupported-format", Assert.Throws<AcsFormatException>(() => Acs15Reader.Open(With(0, Mutate(streams[0].Data, b => b[0] = 0)))).Code);
        Assert.Equal("legacy-envelope", Assert.Throws<AcsFormatException>(() => Acs15Reader.Open(With(0, Mutate(streams[0].Data, b => b[8]++)))).Code);
        // version 1.29: rewrite the decoded header
        var payload = Acs15Fixtures.HeaderPayload(c, [1, 2]); payload[0] = 29; var enc = AcsImageEncoder.Encode(payload);
        var header = new byte[12 + enc.Length]; BinaryPrimitives.WriteUInt32LittleEndian(header, 0xABCDABC1); BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), (uint)payload.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), (uint)enc.Length); enc.CopyTo(header, 12);
        var ex = Assert.Throws<AcsFormatException>(() => Acs15Reader.Open(With(0, header)));
        Assert.Equal("legacy-version", ex.Code); Assert.Contains("1.29", ex.Message);
        // trailing bytes after the states
        var longer = Acs15Fixtures.HeaderPayload(c, [1, 2]).Concat(new byte[] { 0 }).ToArray(); enc = AcsImageEncoder.Encode(longer);
        header = new byte[12 + enc.Length]; BinaryPrimitives.WriteUInt32LittleEndian(header, 0xABCDABC1); BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), (uint)longer.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), (uint)enc.Length); enc.CopyTo(header, 12);
        ex = Assert.Throws<AcsFormatException>(() => Acs15Reader.Open(With(0, header)));
        Assert.Equal("legacy-structure", ex.Code); Assert.Contains("trailing", ex.Message);
    }

    [Fact]
    public void DamagedStreamsAreIsolatedAndClassified()
    {
        var doc = Acs15Document.Open(Acs15Fixtures.File(Acs15Fixtures.Damaged131()), "damaged.acs");
        Assert.True(doc.IsPartial);
        Assert.Equal(["Show:compression/invalid-back-reference", "MoveReturn:compression/early-end-marker", "Broken:structure/malformed-content", "Flagged:envelope/unsupported-flag"],
            doc.Unavailable.Select(u => $"{u.Name}:{u.Category}/{u.Kind}"));
        Assert.Equal(["Move", "Checked", "Fine"], doc.Character.Animations.Select(a => a.Name));
        Assert.Contains(doc.Findings, f => f.Contains("'Checked'") && f.Contains("0xDEADBEEF"));
        Assert.Contains(doc.Findings, f => f.Contains("'Move' frame 0") && f.Contains("3, 1"));
        Assert.Contains(doc.Findings, f => f.Contains("overlay flag 1"));
        Assert.Contains(doc.Findings, f => f.Contains("State 'Showing'") && f.Contains("'Show'") && f.Contains("damaged"));
        Assert.Contains(doc.Findings, f => f.Contains("State 'Moving'") && f.Contains("'Broken'"));
        Assert.Contains(doc.Findings, f => f.Contains("'Move' returns to 'MoveReturn'"));
        // Damaged streams stay damaged when asked for directly; nothing is fabricated.
        Assert.False(Acs15Reader.TryLoadAnimation(doc.File, 0, out var content, out var error));
        Assert.Null(content); Assert.Equal("compression", error!.Category);
        Assert.Equal("legacy-compression", Assert.Throws<AcsFormatException>(() => Acs15Reader.LoadAnimation(doc.File, 0)).Code);
    }

    // ------------------------------------------------------------------------------------------------ conversion + playback
    [Fact]
    public void InspectionModelFollowsTheApprovedConventions()
    {
        var c = Acs15Fixtures.Full131();
        var doc = Acs15Document.Open(Acs15Fixtures.File(c), "fixture131.acs");
        var ch = doc.Character;
        Assert.Equal((1, 31), (ch.Major, ch.Minor)); Assert.Equal(c.Style, ch.Style); Assert.Equal(0u, ch.UnknownHeader);
        Assert.Equal(new LocalizedName(0x0409, c.Name, c.Description, ""), Assert.Single(ch.Names));
        Assert.Equal(c.Palette, ch.Palette);
        Assert.Equal(c.Animations.Select(a => a.Name), ch.Animations.Select(a => a.Name));
        var tts = CharacterMetadataCodec.Tts(ch, out _)!; Assert.Null(tts.Voice); Assert.Equal((c.Tts!.Engine, c.Tts.Mode, -1, (short)120), (tts.Engine, tts.Mode, tts.Speed, tts.Pitch));
        var balloon = CharacterMetadataCodec.Balloon(ch, out _)!; Assert.Equal(((ushort)0, (ushort)1), (balloon.UnknownWord1, balloon.UnknownWord2)); Assert.Equal("MS Sans Serif", balloon.FontName);
        var idle = ch.Animations[2]; Assert.Equal(((byte)0, "IdleReturn"), (idle.ReturnType, idle.ReturnName));
        Assert.Equal(((byte)2, ""), (ch.Animations[0].ReturnType, ch.Animations[0].ReturnName));
        Assert.All(ch.Animations.SelectMany(a => a.Frames), f => Assert.Equal(-1, f.ExitFrame));
        // Images: Show 2 + Speak 1 + 13 mouths (7 + 6, one empty dropped) + Idle 3 + IdleReturn 1 + Wave 1 + Hide 1
        Assert.Equal(22, doc.ImageOrigins.Count); Assert.Equal(13, doc.ImageOrigins.Count(o => o.Kind == Acs15ImageKind.Mouth));
        Assert.Equal([0u], ch.Animations[0].Frames[0].Layers.Select(l => l.Image));
        Assert.Empty(ch.Animations[4].Frames[1].Layers); // 0xFFFF
        Assert.Equal(17u, idle.Frames[1].Layers[0].Image); // Show 0–1, Speak 2, Speak mouths 3–15, Idle 16–18
        var mouths = MouthOverlayRecords.Read(ch.Animations[1].Frames[0].MouthOverlayBytes);
        Assert.Equal(7, mouths.Count); Assert.All(mouths, m => Assert.Equal("8,11,0,0,0", $"{m.X},{m.Y},{m.UnknownX},{m.UnknownY},{m.ImageIndex >> 16}"));
        Assert.Equal(6, MouthOverlayRecords.Read(ch.Animations[1].Frames[1].MouthOverlayBytes).Count);
        Assert.Contains(doc.Findings, f => f.Contains("1 empty mouth record"));
        Assert.Contains(doc.Findings, f => f.Contains("'Wave' returns to 'Missing', which does not exist"));
        Assert.Equal([0, 1, 0], ch.Animations[0].Frames.Select(f => (int)f.Layers[0].Image));
        Assert.Equal(0, ch.Animations[0].Frames[2].Sound); Assert.Equal(new short[] { -1, -1, 2, -1 }, idle.Frames.Select(f => f.Sound));
        Assert.Equal([(uint)2 | 40u << 16, 30u << 16], idle.Frames[0].Branches);
        var sound = doc.ReadSound(1); Assert.Equal(1, sound.Channels);
        Assert.Equal(c.Animations[2].Sounds![0], doc.ReadSoundBytes(1));
    }

    static string H(RgbaBitmap b) => Convert.ToHexString(SHA256.HashData(b.ToArray()))[..16];
    static RgbaBitmap Expected(Acs15Fixtures.LCharacter c, byte[]? visible, (Acs15Fixtures.LMouth Mouth, bool Draw)? mouth = null)
    {
        var rgba = new byte[c.Width * c.Height * 4];
        void Put(int x, int y, byte i) { if (i == c.Transparent || x < 0 || y < 0 || x >= c.Width || y >= c.Height) return; int at = (y * c.Width + x) * 4; uint p = c.Palette[i]; rgba[at] = (byte)(p >> 16); rgba[at + 1] = (byte)(p >> 8); rgba[at + 2] = (byte)p; rgba[at + 3] = 255; }
        if (visible != null) for (int y = 0; y < c.Height; y++) for (int x = 0; x < c.Width; x++) Put(x, y, visible[y * c.Width + x]);
        if (mouth is { Mouth: var m }) for (int y = 0; y < m.H; y++) for (int x = 0; x < m.W; x++) Put(m.X + x, m.Y + y, m.Visible[y * m.W + x]);
        return RgbaBitmap.Adopt(c.Width, c.Height, rgba);
    }

    [Fact]
    public void FramesAndMouthsComposeFromTheExplicitFixturePixels()
    {
        var c = Acs15Fixtures.Full131();
        var source = new Acs15CharacterSource(Acs15Document.Open(Acs15Fixtures.File(c), "fixture131.acs"));
        using var resources = new CharacterResources(source);
        for (int a = 0; a < c.Animations.Length; a++)
            for (int f = 0; f < c.Animations[a].Frames.Length; f++)
            {
                var lf = c.Animations[a].Frames[f];
                Assert.Equal(H(Expected(c, lf.Image == 0xFFFF ? null : c.Animations[a].Images[lf.Image])), H(resources.ComposeFrame(a, f)));
                foreach (var m in lf.Mouths ?? []) if (!m.Empty)
                    Assert.Equal(H(Expected(c, c.Animations[a].Images[lf.Image], (m, true))), H(resources.ComposeMouthFrame(a, f, (MouthShape)m.Shape)));
            }
        // The bulk decode (same composition rules as ACS 2.x: hold frames repeat the previous image) agrees with the lazy path.
        var bulk = source.DecodeAnimation(4);
        Assert.Equal(H(bulk.Frames[0]), H(bulk.Frames[1]));
        Assert.Contains("Auxiliary image regions/masks are not applied; preview uses palette color-key transparency only (fidelity unverified).", bulk.Warnings);
        var mouth = source.DecodeMouthFrame(1, 0, MouthShape.Wide2);
        Assert.Equal(H(resources.ComposeMouthFrame(1, 0, MouthShape.Wide2)), H(mouth.Bitmap));
        Assert.Throws<NotSupportedException>(() => resources.ComposeMouthFrame(1, 1, MouthShape.Narrow)); // the empty record was not converted
    }

    sealed class Sink(List<string> log) : IAudioSink
    {
        public void Play(WaveAudio clip, double offsetMs) => log.Add($"play {clip.CodecName} {clip.DurationMs:0.#}");
        public void Stop() => log.Add("stop");
        public void Dispose() { }
    }

    [Fact]
    public async Task LegacyCharactersPlayThroughTheSameAgent()
    {
        var source = (Acs15CharacterSource)CharacterFile.Open(Acs15Fixtures.File(Acs15Fixtures.Full131()), "fixture131.acs");
        var log = new List<string>();
        using var audio = new AgentAudio(() => new Sink(log), hostOwnsSink: false, () => source.Character) { Enabled = true };
        using var agent = Agent.Rgba(source, audio, presentation: new PresentationBudget(Lookahead: 0));
        agent.EnsureScheduler();
        int idle = Array.FindIndex(source.Character.Animations, a => a.Name == "Idle");
        var required = agent.RequiredAnimations(idle);
        Assert.Equal(2, required.Count); // Idle and its named return
        Assert.True(await agent.PrepareFramesAsync(required, () => true, CancellationToken.None));
        await audio.PrepareAsync(source, required, CancellationToken.None);
        agent.Request("Idle", 0);
        var frames = new List<string>();
        for (double t = 0; t <= 2000; t += 5)
            foreach (var e in agent.Advance(t)) { agent.ProcessAudio([e], t); if (agent.TryPresent(e, out var frame) && frame != null) frames.Add($"{e.AnimationIndex}/{e.FrameIndex}"); }
        Assert.NotEmpty(frames);
        Assert.Contains(log, l => l.StartsWith("play PCM"));
        Assert.Equal(RequestStatus.Completed, agent.Scheduler!.Requests.Single().Status);
        // A named return to a missing animation is not an error (as in Microsoft Agent 6.1). Wave plays and completes; the next animation
        // request skips the return with an explicit diagnostic record.
        long wave = agent.Request("Wave", 2005);
        agent.Advance(4000);
        Assert.Equal(RequestStatus.Completed, agent.Scheduler.Requests.Single(r => r.Id == wave).Status);
        agent.Request("Idle", 4005);
        Assert.Contains(agent.Advance(4010), e => e.Kind == "return-skipped" && e.Detail.Contains("does not exist"));
        // State dispatch keeps the state's unresolved member visible.
        var states = new StateCatalog(source.Character.States, source.Character.Animations.Select(a => a.Name));
        Assert.Contains("Missing", states.Select("Idling").Diagnostic);
    }

    [Fact]
    public async Task UnavailableAnimationsFailWithTheirReasonAndAreNeverRedirected()
    {
        var source = (Acs15CharacterSource)CharacterFile.Open(new MemoryStream(Acs15Fixtures.File(Acs15Fixtures.Damaged131())), "damaged.acs");
        Assert.Equal(4, source.UnavailableAnimations.Count);
        using var audio = new AgentAudio(() => new Sink([]), hostOwnsSink: false, () => source.Character);
        using var agent = Agent.Rgba(source, audio, presentation: new PresentationBudget(Lookahead: 0));
        agent.EnsureScheduler();
        long show = agent.Request("Show", 0);
        var failed = agent.Scheduler!.Requests.Single(r => r.Id == show);
        Assert.Equal(RequestStatus.Failed, failed.Status);
        Assert.StartsWith("Animation 'Show' is unavailable: stream anim1.aaf is damaged (compression:", failed.Detail);
        int move = Array.FindIndex(source.Character.Animations, a => a.Name == "Move");
        Assert.Equal([move], agent.RequiredAnimations(move)); // the damaged return is not required (it cannot be prepared)
        Assert.True(await agent.PrepareFramesAsync([move], () => true, CancellationToken.None));
        // An unavailable named return does not fail Move; the next animation request skips it with its reason.
        long id = agent.Request("Move", 1);
        long fine = agent.Request("Fine", 2);
        var events = agent.Advance(500).ToList(); events.AddRange(agent.Advance(1500));
        Assert.Equal(RequestStatus.Completed, agent.Scheduler.Requests.Single(r => r.Id == id).Status);
        Assert.Contains(events, e => e.Kind == "return-skipped" && e.RequestId == fine && e.Detail.Contains("is unavailable"));
        Assert.Equal(RequestStatus.Completed, agent.Scheduler.Requests.Single(r => r.Id == fine).Status);
        var states = new StateCatalog(source.Character.States, source.Character.Animations.Select(a => a.Name));
        Assert.Equal("State has no usable animation references.", states.Select("Showing").Diagnostic);
    }

    [Fact]
    public void FormatDetectionKeepsAcs2PathAndRefusesOtherCompoundFiles()
    {
        byte[] acs2 = SyntheticAcs.Character();
        Assert.Equal(CharacterFormat.Acs2, CharacterFile.Detect(acs2));
        Assert.IsType<AcsCharacterSource>(CharacterFile.Open(acs2, "baseline.acs"));
        Assert.Equal(CharacterFormat.Acs15, CharacterFile.Detect(Acs15Fixtures.File(Acs15Fixtures.Plain131())));
        Assert.Equal(CharacterFormat.Unknown, CharacterFile.Detect([1, 2, 3]));
        Assert.Equal("unsupported-format", Assert.Throws<AcsFormatException>(() => CharacterFile.Open(CfbWriter.Write([("Book", new byte[10])]), "x.xls")).Code);
        // The ACS 2.x reader still refuses compound files with its own message (unchanged API behavior).
        Assert.Equal("unsupported-version", Assert.Throws<AcsFormatException>(() => AcsDocument.Open(Acs15Fixtures.File(Acs15Fixtures.Plain131()), "x.acs")).Code);
        string path = Path.Combine(Path.GetTempPath(), $"acs15-{Guid.NewGuid():N}.acs");
        try { File.WriteAllBytes(path, Acs15Fixtures.File(Acs15Fixtures.Legacy130())); Assert.IsType<Acs15CharacterSource>(CharacterFile.Open(path)); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void DecodedStreamsAreBoundedAndReexpandedOnDemand()
    {
        var doc = Acs15Document.Open(Acs15Fixtures.File(Acs15Fixtures.Full131()), "fixture131.acs", budget: new Acs15StreamBudget(DecodedStreamBytes: 1));
        Assert.Equal(new Acs15StreamStatistics(7, 0, 0, 0, 0, 0), doc.Statistics); // opening expanded every stream once and kept none
        for (uint i = 0; i < doc.ImageOrigins.Count; i++) doc.DecodeIndexedImage(i);
        var s = doc.Statistics;
        Assert.Equal(1, s.CachedStreams); Assert.True(s.Decompressions >= 6 && s.Evictions == s.Decompressions - 1, s.ToString());
        var big = Acs15Document.Open(Acs15Fixtures.File(Acs15Fixtures.Full131()), "fixture131.acs");
        for (uint i = 0; i < big.ImageOrigins.Count; i++) big.DecodeIndexedImage(i);
        Assert.Equal(0, big.Statistics.Evictions); Assert.Equal(big.Statistics.Decompressions, big.Statistics.CachedStreams);
        big.ClearStreamCache(); Assert.Equal(0, big.Statistics.CachedBytes);
    }
}
