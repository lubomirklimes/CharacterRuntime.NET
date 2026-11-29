namespace CharacterRuntime.Core;

/// <summary>The random source of the runtime: branch selection draws <see cref="NextPercent"/>, state and idle selection draw
/// <see cref="NextInt"/>. Implementations must be deterministic for a given construction; tests may script samples.</summary>
public interface IRandomSource
{
    /// <summary>A sample in [0, 100).</summary>
    int NextPercent();
    /// <summary>A uniformly distributed sample in [0, <paramref name="bound"/>). The default implementation draws percent samples and
    /// rejects the biased tail (only for bounds up to 100), so scripted test sources need to implement <see cref="NextPercent"/> only.</summary>
    int NextInt(int bound)
    {
        if (bound is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(bound), "Scripted sources support bounds 1..100.");
        if (bound == 1) return 0;
        int limit = 100 - 100 % bound, sample;
        do { sample = NextPercent(); if (sample is < 0 or >= 100) throw new InvalidOperationException("NextPercent must return [0, 100)."); }
        while (sample >= limit);
        return sample % bound;
    }
}

/// <summary>
/// The specified CharacterRuntime pseudo-random generator, version 1: <b>xoshiro128**</b> (Blackman and Vigna, 2018) on four 32-bit words,
/// seeded by two outputs of <b>SplitMix64</b> (Steele, Lea and Flood, 2014; the seeding the xoshiro authors recommend). Both algorithms
/// are public domain and small enough to be reproduced exactly in TypeScript (32-bit <c>Math.imul</c>; 64-bit BigInt only for seeding)
/// and Swift.
/// </summary>
/// <remarks>
/// <para>Seed normalization: the 64-bit two's-complement value of the seed (<c>long</c> −1 is 0xFFFFFFFFFFFFFFFF). SplitMix64 is run
/// from that state; output 1 gives words s0 = low 32 bits, s1 = high 32 bits, output 2 gives s2 = low, s3 = high. All arithmetic is
/// modulo 2^32 (xoshiro) or 2^64 (SplitMix64); there is no other overflow behavior. An all-zero state (not produced by any seed in
/// practice) is replaced by s0 = 1.</para>
/// <para>Bounded sampling (<see cref="NextInt"/>): threshold = 2^32 mod bound; draw words until one is ≥ threshold and return it mod bound
/// (exactly uniform, deterministic number of draws per input). <see cref="NextPercent"/> = <c>NextInt(100)</c>.</para>
/// <para>Test vectors: conformance/specifications/Runtime.md §3 and conformance/vectors/RandomVectors.json, cross-checked by
/// independent Python and JavaScript implementations (conformance/tools/random-vectors).</para>
/// </remarks>
public sealed class AgentRandom : IRandomSource
{
    uint s0, s1, s2, s3;

    public AgentRandom(long seed)
    {
        ulong state = unchecked((ulong)seed);
        ulong a = SplitMix64(ref state), b = SplitMix64(ref state);
        s0 = (uint)a; s1 = (uint)(a >> 32); s2 = (uint)b; s3 = (uint)(b >> 32);
        if ((s0 | s1 | s2 | s3) == 0) s0 = 1;
    }

    /// <summary>The generator state (s0, s1, s2, s3), for conformance tests.</summary>
    public (uint S0, uint S1, uint S2, uint S3) State => (s0, s1, s2, s3);

    /// <summary>One SplitMix64 step: state += 0x9E3779B97F4A7C15, then the variant-13 mix.</summary>
    public static ulong SplitMix64(ref ulong state)
    {
        ulong z = unchecked(state += 0x9E3779B97F4A7C15UL);
        z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL);
        z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL);
        return z ^ (z >> 31);
    }

    static uint Rotl(uint x, int k) => (x << k) | (x >> (32 - k));

    /// <summary>The next 32-bit output of xoshiro128**.</summary>
    public uint NextUInt32()
    {
        uint result = unchecked(Rotl(s1 * 5, 7) * 9);
        uint t = s1 << 9;
        s2 ^= s0; s3 ^= s1; s1 ^= s2; s0 ^= s3;
        s2 ^= t;
        s3 = Rotl(s3, 11);
        return result;
    }

    /// <summary>A uniformly distributed sample in [0, <paramref name="bound"/>) by rejection (see remarks).</summary>
    public int NextInt(int bound)
    {
        if (bound < 1) throw new ArgumentOutOfRangeException(nameof(bound));
        uint threshold = (uint)(0x1_0000_0000UL % (uint)bound);
        while (true) { uint r = NextUInt32(); if (r >= threshold) return (int)(r % (uint)bound); }
    }

    public int NextPercent() => NextInt(100);
}
