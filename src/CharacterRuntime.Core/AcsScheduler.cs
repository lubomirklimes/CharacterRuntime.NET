using CharacterRuntime.Acs;

namespace CharacterRuntime.Core;

public static class AcsScheduler
{
    /// <summary>The request scheduler of an ACS character with the specified generator (<see cref="AgentRandom"/>) seeded by <paramref name="seed"/>.</summary>
    public static AnimationScheduler Create(Character character, int seed = 0, IReadOnlyDictionary<string, string>? unavailable = null)
        => Create(character, new AgentRandom(seed), unavailable);
    /// <summary>The request scheduler of an ACS character drawing from <paramref name="random"/> (for example a scripted test source).</summary>
    public static AnimationScheduler Create(Character character, IRandomSource random, IReadOnlyDictionary<string, string>? unavailable = null)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (character.Animations.Any(a => a.UninterpretedTrailingBytes != 0))
            throw new NotSupportedException("Request playback refuses uninterpreted animation tails.");
        return new(character.Animations.Select(a => new PlaybackAnimation(a.Name, a.ReturnType, a.ReturnName, AcsBranchPlayback.Frames(a))),
            random, unavailable: unavailable);
    }
}
