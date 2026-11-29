using CharacterRuntime.Tests.Baseline;

namespace CharacterRuntime.Tests;

/// <summary>
/// Synthetic long-animation stress character: one long animation that repeats a small set of poses many times and also uses
/// many distinct images, with branches, an exit path and mouth overlays, plus a short rest animation. Every byte is generated here.
/// </summary>
internal static class StressAcs
{
    /// <param name="frames">Frames of the long animation.</param>
    /// <param name="distinct">Distinct full-canvas images (the rest of the frames repeat earlier poses).</param>
    internal static byte[] Build(ushort width, ushort height, int frames, int distinct)
    {
        const byte key = 0;
        uint[] palette = Enumerable.Range(0, 256).Select(i => (uint)(i * 0x010203 & 0xFFFFFF)).ToArray(); palette[0] = 0x00FF00FF;
        var images = new List<byte[]>();
        for (int i = 0; i < distinct; i++)
        {
            var v = new byte[width * height];
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
                v[y * width + x] = (byte)((x / 16 + y / 16 + i) % 7 == 0 ? key : 1 + (x + y * 3 + i * 11) % 250);
            images.Add(SyntheticAcs.Image(width, height, v, key, compressed: true, region: false));
        }
        int mouthW = Math.Max(4, width / 10), mouthH = Math.Max(3, height / 20);
        for (int m = 0; m < 2; m++)
            images.Add(SyntheticAcs.Image(mouthW, mouthH, Enumerable.Range(0, mouthW * mouthH).Select(p => (byte)(m == 0 ? 200 : (p % 3 == 0 ? 0 : 201))).ToArray(), key, compressed: true, region: false));
        int mouthA = distinct, mouthB = distinct + 1;
        byte[] mouths = new[] { 0, 1, 2, 3, 4, 5, 6 }.SelectMany(t => SyntheticAcs.Mouth(t, t % 2 == 0 ? mouthA : mouthB, (short)(width / 2 - mouthW / 2), (short)(height / 2))).ToArray();
        var longFrames = new List<SyntheticAcs.SFrame>();
        for (int f = 0; f < frames; f++)
        {
            // Every 4th frame is a new pose (until the distinct images are used up); the others repeat one of 8 recent poses.
            int image = f % 4 == 0 ? f / 4 % distinct : (f / 4 + f % 8) % Math.Min(8, distinct);
            var layers = new (int, short, short)[] { (image, 0, 0) };
            var branches = f % 97 == 50 ? new[] { (Target: Math.Max(0, f - 40), Percent: 30) } : null;
            short exit = f % 50 == 25 ? (short)Math.Min(frames - 1, f + 20) : (short)-1;
            longFrames.Add(new(10, layers, Exit: exit, Branches: branches, Mouth: f % 20 == 0 ? mouths : null));
        }
        var animations = new List<SyntheticAcs.SAnimation>
        {
            new("Long", 1, "", longFrames.ToArray()),
            new("Rest", 2, "", [new(10, [(0, 0, 0)], Mouth: mouths), new(10, [(1 % distinct, 0, 0)])]),
        };
        return SyntheticAcs.Build(width, height, key, palette, [("IDLINGLEVEL1", ["Rest"])], animations, images, [], Guid.Parse("a5b2c3d4-0000-4000-8000-00000000beef"));
    }
}
