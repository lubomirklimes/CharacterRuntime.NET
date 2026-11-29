using CharacterRuntime.Acs;

namespace CharacterRuntime.Core;

/// <summary>Audio and mouth budgets of a runtime session. Frame memory is bounded by <see cref="ResourceBudget"/> and
/// <see cref="PresentationBudget"/>.</summary>
/// <param name="MaxSounds">Sound clips kept (including sounds that could not be decoded).</param>
/// <param name="MaxSoundBytes">Decoded sound bytes kept.</param>
/// <param name="MaxMouthBytes">Estimated bytes of the seven mouth frames of one source frame (prepared together for lip-sync).</param>
public sealed record AgentLimits(int MaxSounds = 256, long MaxSoundBytes = 64L * 1024 * 1024, long MaxMouthBytes = 16L * 1024 * 1024);

/// <summary>What happened while sound clips were prepared: the status to show and, for a sound that was skipped, its index and reason.</summary>
public sealed record AudioPreparationNotice(string Status, int? SkippedSound = null, string? Reason = null);

/// <summary>
/// Host-neutral sound effects of one character session: a bounded clip cache filled from a <see cref="ICharacterSource"/>, the nominal
/// effect durations the scheduler may wait for, and one <see cref="AudioEventPlayer"/> voice over a platform <see cref="IAudioSink"/>.
/// The sink is created on first use; a host-owned sink is kept (only stopped) when the session is reset.
/// </summary>
public sealed class AgentAudio(Func<IAudioSink> createSink, bool hostOwnsSink, Func<Character?> character, AgentLimits? limits = null) : IDisposable
{
    readonly AgentLimits limits = limits ?? new();
    readonly Dictionary<int, WaveAudio?> clips = new();
    long bytes;
    bool enabled;
    /// <summary>The effect player, or null before the first sound was needed (and again after a reset that released a session-owned sink).</summary>
    public AudioEventPlayer? Player { get; private set; }
    /// <summary>Global sound switch. Effects are selected only while enabled; effect durations count only while enabled.</summary>
    public bool Enabled
    {
        get => enabled;
        set { enabled = value; if (Player != null) Player.Enabled = value; }
    }
    /// <summary>Whether sound <paramref name="index"/> was prepared (decoded, or recorded as unsupported).</summary>
    public bool HasClip(int index) => clips.ContainsKey(index);
    /// <summary>Creates the effect player when it does not exist yet.</summary>
    public AudioEventPlayer EnsurePlayer()
    {
        Player ??= new(createSink(), (a, f) => character()?.Animations[a].Frames[f].Sound ?? -1, i => clips.GetValueOrDefault(i));
        Player.Enabled = enabled;
        return Player;
    }
    /// <summary>Selects and plays the effect cue of these scheduler events (one voice, latest cue, bounded catch-up).</summary>
    public void Process(IReadOnlyList<AnimationEvent> events, double now)
    {
        if (enabled) EnsurePlayer();
        Player?.Process(events, now);
    }
    /// <summary>Nominal duration of the effect started by a frame, for completion waiting (0 when sound is off or the clip is unsupported).</summary>
    public double EffectDuration(int animation, int frame)
    {
        int index = character()?.Animations[animation].Frames[frame].Sound ?? -1;
        return enabled && index >= 0 ? clips.GetValueOrDefault(index)?.DurationMs ?? 0 : 0;
    }
    /// <summary>Decodes the sounds used by <paramref name="animations"/> that are not prepared yet, on the thread pool, within the session
    /// budgets. Continuations resume on the caller's synchronization context.</summary>
    public async Task PrepareAsync(ICharacterSource source, IEnumerable<int> animations, CancellationToken token, Action<AudioPreparationNotice>? notify = null)
    {
        foreach (int index in Needed(source, animations))
        {
            if (clips.ContainsKey(index)) continue;
            if (clips.Count >= limits.MaxSounds) { notify?.Invoke(new($"Sound cache limit ({limits.MaxSounds} entries). Further effects skipped.")); break; }
            WaveAudio? clip = null;
            try
            {
                clip = await Task.Run(() => source.ReadSound(index), token);
                if (clip.ByteLength + bytes > limits.MaxSoundBytes) { clip = null; notify?.Invoke(new($"Audio cache {limits.MaxSoundBytes / (1024 * 1024)} MiB limit; effect skipped.")); }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
            { if (!token.IsCancellationRequested) notify?.Invoke(new($"Sound {index}: {ex.Message}", index, ex.Message)); }
            if (token.IsCancellationRequested) return;
            clips.Add(index, clip); bytes += clip?.ByteLength ?? 0;
        }
    }
    /// <summary>The synchronous form of <see cref="PrepareAsync"/> for deterministic hosts (<see cref="CharacterAgent"/> prepares the sounds
    /// of an animation when it is submitted or chosen): same budgets, same notices, same results.</summary>
    public void Prepare(ICharacterSource source, IEnumerable<int> animations, Action<AudioPreparationNotice>? notify = null)
    {
        foreach (int index in Needed(source, animations))
        {
            if (clips.ContainsKey(index)) continue;
            if (clips.Count >= limits.MaxSounds) { notify?.Invoke(new($"Sound cache limit ({limits.MaxSounds} entries). Further effects skipped.")); break; }
            WaveAudio? clip = null;
            try
            {
                clip = source.ReadSound(index);
                if (clip.ByteLength + bytes > limits.MaxSoundBytes) { clip = null; notify?.Invoke(new($"Audio cache {limits.MaxSoundBytes / (1024 * 1024)} MiB limit; effect skipped.")); }
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { notify?.Invoke(new($"Sound {index}: {ex.Message}", index, ex.Message)); }
            clips.Add(index, clip); bytes += clip?.ByteLength ?? 0;
        }
    }
    static IEnumerable<int> Needed(ICharacterSource source, IEnumerable<int> animations)
        => animations.SelectMany(a => source.Character.Animations[a].Frames).Where(f => f.Sound >= 0).Select(f => (int)f.Sound).Distinct();
    /// <summary>Stops the voice and forgets every prepared clip. A session-owned sink is released; a host-owned sink is kept.</summary>
    public void Reset()
    {
        Player?.Stop();
        if (!hostOwnsSink) { Player?.Dispose(); Player = null; }
        clips.Clear(); bytes = 0;
    }
    public void Dispose() => Player?.Dispose();
}
