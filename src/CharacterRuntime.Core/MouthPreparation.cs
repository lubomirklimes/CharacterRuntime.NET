using CharacterRuntime.Acs;

namespace CharacterRuntime.Core;

/// <summary>Prepares the mouth frames of one source frame for lip-sync presentation (externally timed visemes, see <see cref="VisemeTimeline"/>).</summary>
public static class MouthPreparation
{
    /// <summary>Refuses characters whose seven mouth frames would exceed the session's mouth budget.</summary>
    public static void CheckBudget(Character character, AgentLimits? limits = null)
    {
        long max = (limits ?? new()).MaxMouthBytes;
        long estimate = (long)character.Width * character.Height * 4 * 7;
        if (estimate > max) throw new NotSupportedException($"Mouth cache exceeds {max / (1024 * 1024)} MiB policy.");
    }

    /// <summary>Composes <paramref name="frame"/> with each of <paramref name="shapes"/> through the presenter (cached under mouth frame
    /// keys, shared with animation frames' resources). Runs synchronously; hosts call it on a worker thread.</summary>
    public static Dictionary<MouthShape, TFrame> Prepare<TFrame>(FramePresenter<TFrame> presenter, int animation, int frame, IEnumerable<MouthShape> shapes,
        CancellationToken token) where TFrame : class
    {
        var result = new Dictionary<MouthShape, TFrame>();
        foreach (var shape in shapes)
        {
            token.ThrowIfCancellationRequested();
            result.Add(shape, presenter.Mouth(animation, frame, shape, token));
        }
        return result;
    }
}
