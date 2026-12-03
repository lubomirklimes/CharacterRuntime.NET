using System.Globalization;
using System.Text;

namespace CharacterRuntime.Script.Syntax;

/// <summary>
/// The canonical form of a syntax tree (CharacterScript.md §16.1), in the value model of Conformance.md §3: objects with sorted keys,
/// lists, strings, integers (<see cref="long"/>), booleans and null. Every node becomes an object with
/// <c>kind</c> (the <see cref="ScriptSyntaxKind"/> name), <c>line</c> and <c>column</c> (the start of its first token), <c>id</c>
/// (statement and clause kinds only: the statement id, null outside procedures) and the members of its kind. Trivia and punctuation
/// are omitted; keywords are in canonical spelling; names as written; floating literals as their source text.
/// </summary>
internal static class ScriptCanonicalForm
{
    public static SortedDictionary<string, object?> Of(ScriptNode node)
    {
        var members = new SortedDictionary<string, object?>(StringComparer.Ordinal);
        node.AddCanonical(members);
        members.Add("kind", node.Kind.ToString());
        var span = node.Span;
        members.Add("line", (long)span.StartLine);
        members.Add("column", (long)span.StartColumn);
        if (node.IsStatement) members.Add("id", node.StatementId < 0 ? null : (long)node.StatementId);
        return members;
    }

    /// <summary>Operator text in the canonical form: symbols as written, word operators in canonical keyword spelling.</summary>
    public static string OperatorText(ScriptToken op) => op.IsKeyword ? op.CanonicalText : op.Text;

    /// <summary>The canonical serialization of Conformance.md §3.2 (UTF-8 text without insignificant whitespace).</summary>
    public static string Serialize(object? value) { var text = new StringBuilder(); Write(text, value); return text.ToString(); }

    static void Write(StringBuilder text, object? value)
    {
        switch (value)
        {
            case null: text.Append("null"); break;
            case bool b: text.Append(b ? "true" : "false"); break;
            case long n: text.Append(n.ToString(CultureInfo.InvariantCulture)); break;
            case int n: text.Append(n.ToString(CultureInfo.InvariantCulture)); break;
            case string s: WriteString(text, s); break;
            case SortedDictionary<string, object?> map:
                text.Append('{');
                bool first = true;
                foreach (var (key, item) in map)
                {
                    if (!first) text.Append(',');
                    first = false;
                    WriteString(text, key); text.Append(':'); Write(text, item);
                }
                text.Append('}');
                break;
            case IEnumerable<object?> list:
                text.Append('[');
                bool firstItem = true;
                foreach (var item in list) { if (!firstItem) text.Append(','); firstItem = false; Write(text, item); }
                text.Append(']');
                break;
            default: throw new InvalidOperationException($"A canonical value cannot be a {value.GetType().Name}.");
        }
    }

    static void WriteString(StringBuilder text, string s)
    {
        text.Append('"');
        foreach (char c in s)
        {
            if (c == '"') text.Append("\\\"");
            else if (c == '\\') text.Append("\\\\");
            else if (c < 0x20) text.Append("\\u00").Append(((int)c).ToString("x2", CultureInfo.InvariantCulture));
            else text.Append(c);
        }
        text.Append('"');
    }
}
