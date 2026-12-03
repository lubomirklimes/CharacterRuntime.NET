namespace CharacterRuntime.Conformance.Fixtures.Script;

/// <summary>
/// The statement numbering used by the expectations (CS §16.1: "its index in a pre-order walk of the module"; coordinator decision
/// G.1, the syntax agent's rule), as a small scanner over the fixture sources, independent of any parser:
/// <list type="bullet">
/// <item>ids are numbered from 0 over the whole script, procedures in document order, pre-order within each (a block statement before
/// its body, clauses and bodies in source order), so they follow source order;</item>
/// <item>every simple statement inside a procedure gets an id (each <c>:</c>-separated one, <c>Dim</c>, <c>Static</c> and <c>Const</c>
/// included), every block statement (<c>If … Then</c>, <c>Select Case</c>, <c>For</c>, <c>Do</c>, <c>While</c>, <c>With</c>,
/// <c>Parallel</c>) and the clauses <c>ElseIf</c>, <c>Else</c>, <c>Case</c>, <c>Case Else</c> and <c>Branch</c>; a single-line <c>If</c> is
/// one statement followed by the statements of its <c>Then</c> and <c>Else</c> lists (its <c>Else</c> is not a clause);</item>
/// <item>no id: labels, procedures and their ends, module-level declarations, block ends (<c>End If</c>, <c>Next</c>, <c>Loop</c>,
/// <c>Wend</c>, …) and comments.</item>
/// </list>
/// The scanner handles the constructs the suite's sources use (continuations, comments, strings, <c>:=</c>).
/// </summary>
public static class StatementIds
{
    public static long Resolve(string source, int line, int ordinal)
    {
        long id = 0;
        foreach (var (start, count) in Scan(source))
        {
            if (start == line)
            {
                if (ordinal < 1 || ordinal > count) break;
                return id + ordinal - 1;
            }
            id += count;
        }
        throw new InvalidOperationException($"no statement {ordinal} on line {line}");
    }

    /// <summary>For each logical line inside a procedure: its first physical line and the number of statements it holds.</summary>
    public static IEnumerable<(int Line, int Count)> Scan(string source)
    {
        string[] physical = source.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        bool inProcedure = false;
        for (int i = 0; i < physical.Length; i++)
        {
            int start = i + 1;
            string text = physical[i];
            while (text.EndsWith(" _", StringComparison.Ordinal) && i + 1 < physical.Length) text = text[..^1] + physical[++i];
            string code = StripComment(text).Trim(' ', '\t');
            if (code.Length == 0) continue;
            string[] words = code.Split([' ', '\t', '('], StringSplitOptions.RemoveEmptyEntries);
            string first = words[0].ToLowerInvariant(), second = words.Length > 1 ? words[1].ToLowerInvariant() : "";
            if (!inProcedure)
            {
                if (first is "sub" or "function" || (first is "public" or "private" && second is "sub" or "function")) inProcedure = true;
                continue;
            }
            if (first == "end" && second is "sub" or "function") { inProcedure = false; continue; }
            if (IsLabel(code)) continue;
            int count = 0; bool singleIf = false;
            foreach (string piece in SplitStatements(code))
            {
                string p = piece.Trim(' ', '\t');
                if (p.Length == 0) continue;
                if (singleIf) { count += SplitElse(p).Count(s => s.Trim().Length > 0); continue; }
                string[] w = p.Split([' ', '\t', '('], StringSplitOptions.RemoveEmptyEntries);
                string a = w[0].ToLowerInvariant(), b = w.Length > 1 ? w[1].ToLowerInvariant() : "";
                if (a == "end" && b is "if" or "select" or "with" or "parallel" or "type") continue;
                if (a is "next" or "loop" or "wend") continue;
                if (a == "if")
                {
                    int then = IndexOfWord(p, "Then");
                    string rest = then < 0 ? "" : p[(then + 4)..].Trim();
                    count++;
                    if (rest.Length > 0) { singleIf = true; count += SplitElse(rest).Count(s => s.Trim().Length > 0); }
                    continue;
                }
                count++;
            }
            if (count > 0) yield return (start, count);
        }
    }

    static bool IsLabel(string code)
        => code.EndsWith(':') && code.Length > 1 && char.IsAsciiLetter(code[0]) && code[..^1].All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    static string StripComment(string text)
    {
        bool inString = false;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '"') inString = !inString;
            else if (!inString && text[i] == '\'') return text[..i];
        }
        string t = text.TrimStart(' ', '\t');
        if (t.Equals("Rem", StringComparison.OrdinalIgnoreCase) || t.StartsWith("Rem ", StringComparison.OrdinalIgnoreCase)) return "";
        return text;
    }

    static IEnumerable<string> SplitStatements(string code)
    {
        bool inString = false; int from = 0;
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i] == '"') inString = !inString;
            else if (!inString && code[i] == ':' && (i + 1 >= code.Length || code[i + 1] != '='))
            {
                yield return code[from..i];
                from = i + 1;
            }
        }
        yield return code[from..];
    }

    static IEnumerable<string> SplitElse(string text)
    {
        int e = IndexOfWord(text, "Else");
        if (e < 0) return [text];
        return [text[..e], text[(e + 4)..]];
    }

    /// <summary>The index of <paramref name="word"/> as a whole word outside strings, ignoring ASCII case, or −1.</summary>
    static int IndexOfWord(string text, string word)
    {
        bool inString = false;
        for (int i = 0; i + word.Length <= text.Length; i++)
        {
            if (text[i] == '"') { inString = !inString; continue; }
            if (inString) continue;
            if (string.Compare(text, i, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) != 0) continue;
            bool before = i == 0 || !(char.IsAsciiLetterOrDigit(text[i - 1]) || text[i - 1] == '_');
            bool after = i + word.Length == text.Length || !(char.IsAsciiLetterOrDigit(text[i + word.Length]) || text[i + word.Length] == '_');
            if (before && after) return i;
        }
        return -1;
    }
}
