namespace CharacterRuntime.Script.Syntax;

/// <summary>
/// A source range (CharacterScript.md §16.1, coordinator decision B.5): offsets are 0-based UTF-16 code units of the decoded text
/// (without a byte-order mark); lines and columns are 1-based, columns counting UTF-16 code units. <see cref="End"/> is exclusive, and
/// <see cref="EndLine"/>/<see cref="EndColumn"/> give the position of <see cref="End"/>.
/// </summary>
public readonly record struct SourceSpan(int Start, int End, int StartLine, int StartColumn, int EndLine, int EndColumn)
{
    /// <summary>The number of UTF-16 code units covered.</summary>
    public int Length => End - Start;
    /// <inheritdoc/>
    public override string ToString() => $"{StartLine}:{StartColumn}-{EndLine}:{EndColumn}";
}

/// <summary>The decoded script text with its line table; maps offsets to lines and columns.</summary>
internal sealed class SourceText
{
    readonly int[] lineStarts;

    public SourceText(string text)
    {
        Text = text;
        var starts = new List<int> { 0 };
        for (int i = 0; i < text.Length; i++) if (text[i] == '\n') starts.Add(i + 1);
        lineStarts = [.. starts];
    }

    public string Text { get; }
    public int Length => Text.Length;
    public int LineCount => lineStarts.Length;
    public int LineStart(int line) => lineStarts[line - 1];

    /// <summary>The 1-based line and column of an offset (an offset at a line end belongs to that line).</summary>
    public (int Line, int Column) Position(int offset)
    {
        int index = Array.BinarySearch(lineStarts, offset);
        if (index < 0) index = ~index - 1;
        return (index + 1, offset - lineStarts[index] + 1);
    }

    public SourceSpan Span(int start, int end)
    {
        var (sl, sc) = Position(start);
        var (el, ec) = end == start ? (sl, sc) : Position(end);
        return new SourceSpan(start, end, sl, sc, el, ec);
    }
}
