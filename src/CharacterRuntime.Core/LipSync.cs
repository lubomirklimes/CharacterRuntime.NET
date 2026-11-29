using CharacterRuntime.Acs;

namespace CharacterRuntime.Core;

/// <summary>Where the mouth timing of a speech came from (conformance/specifications/Runtime.md §15).</summary>
public enum LipSyncSource
{
    /// <summary>No mouth movement (no text and no cues).</summary>
    None,
    /// <summary>Visemes reported by the speech provider (for example SAPI 5 viseme events).</summary>
    ProviderVisemes,
    /// <summary>Phonemes reported by the provider, mapped through the SAPI 5 viseme classes.</summary>
    Phonemes,
    /// <summary>Cues supplied with recorded speech.</summary>
    RecordedCues,
    /// <summary>Approximation from the spelling of the words and their timing. Not phoneme-accurate.</summary>
    Approximate,
}

/// <summary>
/// Speech-to-mouth mapping onto the seven ACS mouth shapes. Every path ends in the SAPI 5 viseme classes (SPVISEMES 0–21, documented by
/// Microsoft for SAPI 5) and the existing class-to-shape table <see cref="VisemeTimeline.FromSapi5Viseme"/>, so one table decides the
/// shape for provider visemes, phonemes and the spelling approximation.
/// </summary>
public static class LipSync
{
    /// <summary>Most cues of one speech (the <see cref="VisemeTimeline"/> limit).</summary>
    public const int MaxCues = 4096;

    /// <summary>The cues to use and their source: provider visemes, else phonemes, else the approximation from text and word marks.</summary>
    public static (IReadOnlyList<VisemeCue> Cues, LipSyncSource Source) Build(SpeechAudio speech, string text, bool recorded)
    {
        if (speech.Visemes.Count > 0) return (Bound(speech.Visemes, speech.DurationMs), recorded ? LipSyncSource.RecordedCues : LipSyncSource.ProviderVisemes);
        if (speech.Phonemes.Count > 0) return (Bound(FromPhonemes(speech.Phonemes, speech.DurationMs), speech.DurationMs), LipSyncSource.Phonemes);
        if (SpeechText.Words(text).Count == 0) return ([], LipSyncSource.None);
        return (Approximate(text, speech.Words, speech.DurationMs), LipSyncSource.Approximate);
    }

    /// <summary>Sorted, bounded cues ending closed at the speech end (at most <see cref="MaxCues"/>; later cues are merged away).</summary>
    public static IReadOnlyList<VisemeCue> Bound(IEnumerable<VisemeCue> cues, double durationMs)
    {
        var sorted = cues.Where(c => double.IsFinite(c.TimeMs) && c.TimeMs >= 0).OrderBy(c => c.TimeMs).ToList();
        var result = new List<VisemeCue>(Math.Min(sorted.Count + 1, MaxCues));
        foreach (var cue in sorted)
        {
            if (result.Count > 0 && result[^1].Shape == cue.Shape) continue;
            if (result.Count >= MaxCues - 1) break;
            result.Add(cue);
        }
        double end = Math.Max(durationMs, result.Count > 0 ? result[^1].TimeMs : 0);
        if (result.Count == 0 || result[^1].Shape != null) result.Add(new(end, null));
        return result;
    }

    /// <summary>SAPI 5 viseme class of an IPA phoneme (SPVISEMES; diphthongs by their first element where SAPI has no class).</summary>
    public static int VisemeOfPhoneme(string ipa)
    {
        string p = ipa.Trim().TrimEnd('ː', ':', 'ˈ', 'ˌ').TrimStart('ˈ', 'ˌ');
        return p switch
        {
            "" or "_" or "." => 0,
            "æ" or "ə" or "ʌ" or "a" => 1,
            "ɑ" or "ɒ" => 2,
            "ɔ" => 3,
            "ɛ" or "e" or "eɪ" or "ʊ" => 4,
            "ɝ" or "ɚ" or "ɜ" => 5,
            "j" or "i" or "ɪ" or "ɨ" or "y" => 6,
            "w" or "u" => 7,
            "oʊ" or "o" or "əʊ" => 8,
            "aʊ" => 9,
            "ɔɪ" => 10,
            "aɪ" => 11,
            "h" => 12,
            "ɹ" or "r" or "ɾ" => 13,
            "l" => 14,
            "s" or "z" => 15,
            "ʃ" or "tʃ" or "dʒ" or "ʒ" => 16,
            "θ" or "ð" => 17,
            "f" or "v" => 18,
            "d" or "t" or "n" => 19,
            "k" or "g" or "ɡ" or "ŋ" => 20,
            "p" or "b" or "m" => 21,
            _ => p.Length > 1 ? VisemeOfPhoneme(p[..1]) : 19,
        };
    }

    public static IReadOnlyList<VisemeCue> FromPhonemes(IReadOnlyList<SpeechPhoneme> phonemes, double durationMs)
        => phonemes.Select(p => new VisemeCue(p.OffsetMs, Shape(VisemeOfPhoneme(p.Ipa)))).Append(new(durationMs, null)).ToArray();

    /// <summary>The ACS shape of a SAPI 5 viseme class; class 0 (silence) is the closed rest mouth (null = no overlay).</summary>
    public static MouthShape? Shape(int sapiViseme) => sapiViseme == 0 ? null : VisemeTimeline.FromSapi5Viseme(sapiViseme);

    /// <summary>
    /// <b>Approximate</b> lip-sync from spelling (CharacterRuntime behavior, not phoneme-accurate): each word's interval (from the word marks,
    /// or the text distributed by length) is divided equally among its letters; each letter takes the SAPI 5 class of its usual sound
    /// (a → 2, e → 4, i/y → 6, o → 8, u → 7, m/b/p → 21, f/v → 18, w → 7, other letters → 19; Czech and other Latin diacritics map to
    /// their base vowel); punctuation and the gaps between words close the mouth.
    /// </summary>
    public static IReadOnlyList<VisemeCue> Approximate(string text, IReadOnlyList<SpeechWordMark> marks, double durationMs)
    {
        var words = SpeechText.Words(text);
        if (words.Count == 0 || !(durationMs > 0)) return [];
        var spans = new (double Start, double End, SpeechText.Word Word)[words.Count];
        if (marks.Count > 0)
        {
            // A word starts at the first mark inside it; a word without a mark shares the previous word's start.
            for (int i = 0; i < words.Count; i++)
            {
                var w = words[i]; double start = i == 0 ? 0 : spans[i - 1].Start;
                foreach (var m in marks) if (m.TextStart >= w.Start && m.TextStart < w.Start + w.Length) { start = m.OffsetMs; break; }
                spans[i] = (start, -1, w);
            }
        }
        else
        {
            double total = text.Length;
            for (int i = 0; i < words.Count; i++) spans[i] = (durationMs * words[i].Start / total, -1, words[i]);
        }
        for (int i = 0; i < spans.Length; i++)
        {
            double next = i + 1 < spans.Length ? spans[i + 1].Start : durationMs;
            // A word occupies its share of the time up to the next word, leaving a short closed gap.
            double length = Math.Max(0, next - spans[i].Start);
            spans[i].End = spans[i].Start + Math.Min(length, Math.Max(length * 0.85, length - 80));
        }
        var cues = new List<VisemeCue>();
        foreach (var (start, end, word) in spans)
        {
            if (end <= start) continue;
            double step = (end - start) / Math.Max(1, word.Length);
            for (int k = 0; k < word.Length; k++)
                cues.Add(new(start + k * step, Shape(LetterClass(text[word.Start + k]))));
            cues.Add(new(end, null));
        }
        return Bound(cues, durationMs);
    }

    /// <summary>The SAPI 5 viseme class used for a letter by <see cref="Approximate"/>.</summary>
    public static int LetterClass(char c) => char.ToLowerInvariant(c) switch
    {
        'a' or 'á' or 'à' or 'â' or 'ä' or 'ã' or 'å' or 'ą' => 2,
        'e' or 'é' or 'ě' or 'è' or 'ê' or 'ë' or 'ę' => 4,
        'i' or 'í' or 'ì' or 'î' or 'ï' or 'y' or 'ý' or 'ÿ' => 6,
        'o' or 'ó' or 'ò' or 'ô' or 'ö' or 'õ' or 'ő' => 8,
        'u' or 'ú' or 'ů' or 'ù' or 'û' or 'ü' or 'ű' or 'w' => 7,
        'm' or 'b' or 'p' => 21,
        'f' or 'v' => 18,
        var l when char.IsLetter(l) => 19,
        _ => 0,
    };
}
