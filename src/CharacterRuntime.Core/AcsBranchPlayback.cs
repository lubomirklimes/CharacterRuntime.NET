using CharacterRuntime.Acs;

namespace CharacterRuntime.Core;

/// <summary>Preserves raw ACS records; rejects unsupported constructs in diagnostic playback only.</summary>
public static class AcsBranchPlayback
{
    public static BranchTimeline Create(Animation animation, int seed = 0) => Create(animation, () => new AgentRandom(seed));
    /// <summary>The branch/exit diagnostic drawing from a fresh source per play (<paramref name="randomFactory"/>). The diagnostic covers one
    /// animation; a named return (ReturnType 0) belongs to the next request and is not played here (conformance/specifications/Runtime.md §6).</summary>
    public static BranchTimeline Create(Animation animation, Func<IRandomSource> randomFactory)
    {
        ArgumentNullException.ThrowIfNull(randomFactory);
        if (animation.ReturnType > 2)
            throw new NotSupportedException($"Return type {animation.ReturnType} is unknown. Use sequential preview.");
        if (animation.UninterpretedTrailingBytes != 0)
            throw new NotSupportedException("Animation has uninterpreted trailing data. Use sequential preview.");
        return new(Frames(animation), randomFactory);
    }
    /// <summary>The playback frames of an ACS animation (durations in ms, exit values, branch records, image presence).</summary>
    public static BranchFrame[] Frames(Animation animation)
        => animation.Frames.Select(f => new BranchFrame(f.DurationTicks * 10, f.ExitFrame,
            f.Branches.Select(p => new WeightedBranch((int)(p & 0xffff), (int)(p >> 16))).ToArray(), f.Layers.Length > 0)).ToArray();
}
