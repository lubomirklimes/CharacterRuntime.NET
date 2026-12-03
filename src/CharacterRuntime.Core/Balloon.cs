using System.Globalization;
using CharacterRuntime.Acs;

namespace CharacterRuntime.Core;

public enum BalloonKind { Speech, Thought }

/// <summary>The presentation settings of a balloon, from the character's <see cref="BalloonMetadata"/> and Style bits (verified fields only;
/// the unknown balloon words are not interpreted). Colors are COLORREF values (0x00BBGGRR).</summary>
/// <param name="FontHeight">LOGFONT-style height as stored (negative = character height in pixels).</param>
public sealed record BalloonStyle(uint ForeColor, uint BackColor, uint BorderColor, string FontName, int FontHeight, ushort FontWeight,
    int Lines, int CharsPerLine, bool SizeToText, bool AutoHide, bool AutoPace)
{
    /// <summary>CharacterRuntime's default for characters without a balloon block (black on light yellow, as most corpus characters).</summary>
    public static BalloonStyle Default { get; } = new(0x000000, 0xE1FFFF, 0x000000, "Tahoma", -13, 400, 2, 32, false, true, true);

    /// <summary>The style of a character: its balloon block when present, otherwise <see cref="Default"/>; Style bits decide
    /// SizeToText, AutoHide (no <see cref="CharacterStyle.NoAutoHide"/>) and AutoPace (no <see cref="CharacterStyle.NoAutoPace"/>).</summary>
    public static BalloonStyle For(uint style, BalloonMetadata? balloon)
    {
        var b = Default;
        if (balloon != null)
            b = b with { ForeColor = balloon.ForeColor & 0xFFFFFF, BackColor = balloon.BackColor & 0xFFFFFF, BorderColor = balloon.BorderColor & 0xFFFFFF,
                FontName = balloon.FontName.Length > 0 ? balloon.FontName : b.FontName, FontHeight = balloon.FontHeight != 0 ? balloon.FontHeight : b.FontHeight,
                FontWeight = balloon.FontWeight != 0 ? balloon.FontWeight : b.FontWeight,
                Lines = balloon.Lines > 0 ? balloon.Lines : b.Lines, CharsPerLine = balloon.CharsPerLine > 0 ? balloon.CharsPerLine : b.CharsPerLine };
        return b with { SizeToText = (style & CharacterStyle.SizeToText) != 0, AutoHide = (style & CharacterStyle.NoAutoHide) == 0,
            AutoPace = (style & CharacterStyle.NoAutoPace) == 0 };
    }
}

/// <summary>
/// The logical state of an agent's word balloon (no rendering). <see cref="Lines"/> are the wrapped lines of the whole text;
/// <see cref="VisibleLines"/> is the window of at most <see cref="BalloonStyle.Lines"/> lines that contains the revealed text (the
/// balloon scrolls as the text progresses). Hosts draw it next to <see cref="Anchor"/> on the preferred side.
/// </summary>
public sealed record BalloonState(long RequestId, BalloonKind Kind, string Text, int RevealedLength, bool Visible, bool Complete, BalloonStyle Style,
    IReadOnlyList<string> Lines, IReadOnlyList<string> VisibleLines, AgentPoint Anchor)
{
    public static BalloonState Hidden { get; } = new(0, BalloonKind.Speech, "", 0, false, true, BalloonStyle.Default, [], [], default);
    /// <summary>The revealed part of the text.</summary>
    public string RevealedText => Text[..Math.Clamp(RevealedLength, 0, Text.Length)];
    /// <summary>Preferred side: above the character (hosts may flip it when there is no room).</summary>
    public string PreferredSide => "Top";
}

/// <summary>Word wrapping of balloon text (text elements, so Czech diacritics and combining sequences count as one character).</summary>
public static class BalloonLayout
{
    /// <summary>Wraps at whitespace to at most <paramref name="charsPerLine"/> text elements per line; explicit line breaks are kept and
    /// words longer than a line are broken. Returns the lines with the UTF-16 start offset of each.</summary>
    public static IReadOnlyList<(int Start, string Text)> Wrap(string text, int charsPerLine)
    {
        charsPerLine = Math.Max(1, charsPerLine);
        var lines = new List<(int, string)>();
        int paragraphStart = 0;
        foreach (string paragraph in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            int lineStart = -1; var line = new System.Text.StringBuilder(); int lineLength = 0;
            foreach (var word in SpeechText.Words(paragraph))
            {
                string w = paragraph.Substring(word.Start, word.Length); int wl = SpeechText.Length(w);
                if (lineLength > 0 && lineLength + 1 + wl > charsPerLine) { lines.Add((paragraphStart + lineStart, line.ToString())); line.Clear(); lineLength = 0; }
                while (wl > charsPerLine)
                {
                    if (lineLength > 0) { lines.Add((paragraphStart + lineStart, line.ToString())); line.Clear(); lineLength = 0; }
                    string head = TakeElements(w, charsPerLine);
                    lines.Add((paragraphStart + word.Start + (word.Length - w.Length), head));
                    w = w[head.Length..]; wl -= charsPerLine;
                }
                if (lineLength == 0) { lineStart = word.Start + (word.Length - w.Length); line.Append(w); lineLength = wl; }
                else { line.Append(' ').Append(w); lineLength += 1 + wl; }
            }
            if (lineLength > 0) lines.Add((paragraphStart + lineStart, line.ToString()));
            else if (paragraph.Length == 0 && lines.Count > 0) lines.Add((paragraphStart, ""));
            paragraphStart += paragraph.Length + 1;
        }
        return lines;
    }
    static string TakeElements(string s, int count)
    {
        var e = StringInfo.GetTextElementEnumerator(s); int n = 0, end = 0;
        while (n < count && e.MoveNext()) { n++; end = e.ElementIndex + ((string)e.Current).Length; }
        return s[..end];
    }
}

/// <summary>Balloon state machine of one agent (internal; the public view is <see cref="BalloonState"/>).</summary>
sealed class BalloonController
{
    readonly Action<AgentEvent> emit;
    BalloonState state = BalloonState.Hidden;
    IReadOnlyList<(int Start, string Text)> layout = [];
    double? hideAt;
    public BalloonController(Action<AgentEvent> emit) => this.emit = emit;
    public BalloonState State => state;
    /// <summary>When an auto-hiding balloon hides (null: no hide is pending). Read by <see cref="CharacterAgent.NextDueTime"/>.</summary>
    public double? HideAt => hideAt;

    public void Show(double time, long request, BalloonKind kind, string text, BalloonStyle style, AgentPoint anchor, bool revealAll)
    {
        layout = BalloonLayout.Wrap(text, style.CharsPerLine); hideAt = null;
        Set(time, new(request, kind, text, revealAll ? text.Length : 0, true, false, style, layout.Select(l => l.Text).ToArray(), [], anchor));
    }
    /// <summary>Reveals the text up to <paramref name="length"/> UTF-16 units (monotonic).</summary>
    public void Reveal(double time, long request, int length)
    {
        if (!state.Visible || state.RequestId != request) return;
        length = Math.Clamp(length, state.RevealedLength, state.Text.Length);
        if (length != state.RevealedLength) Set(time, state with { RevealedLength = length });
    }
    public void Finish(double time, long request, bool completed, double hideDelay)
    {
        if (!state.Visible || state.RequestId != request) return;
        if (completed) Set(time, state with { RevealedLength = state.Text.Length, Complete = true });
        if (!completed || state.Style.AutoHide) hideAt = completed ? time + hideDelay : time;
        if (hideAt <= time) Hide(time);
    }
    public void Move(AgentPoint anchor) { if (state.Visible && state.Anchor != anchor) state = state with { Anchor = anchor }; }
    public void Tick(double now) { if (hideAt is double t && t <= now) Hide(t); }
    public void Shift(double delta) { if (hideAt != null) hideAt += delta; }
    public void Hide(double time)
    {
        hideAt = null;
        if (state.Visible) Set(time, BalloonState.Hidden with { Style = state.Style });
    }
    void Set(double time, BalloonState next)
    {
        // The visible window: the last Lines lines that contain revealed text (the balloon scrolls with the speech).
        if (next.Visible)
        {
            int revealedLine = 0;
            for (int i = 0; i < layout.Count; i++) if (layout[i].Start < Math.Max(1, next.RevealedLength)) revealedLine = i;
            int lines = Math.Max(1, next.Style.Lines), first = Math.Max(0, revealedLine - lines + 1);
            next = next with { VisibleLines = layout.Skip(first).Take(lines).Select(l => l.Text).ToArray() };
        }
        state = next; emit(new BalloonChangedEvent(time, next));
    }
}
