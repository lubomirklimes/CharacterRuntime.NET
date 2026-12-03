using System.Text;
using CharacterRuntime.Script.Values;
using static CharacterRuntime.Script.ScriptDiagnosticCodes;

namespace CharacterRuntime.Script.Syntax;

/// <summary>
/// The lexer (CharacterScript.md §4, §15.1). Produces every token with its leading trivia, so that the tokens reproduce the text exactly.
/// A <see cref="ScriptTokenKind.NewLine"/> token ends each logical line that contains a token; blank lines, comment-only lines, comments,
/// <c>Rem</c> comments, whitespace and line continuations are trivia. Refused characters become <see cref="ScriptTriviaKind.Skipped"/>
/// trivia with a diagnostic, so the parser never sees them.
/// </summary>
internal sealed class Lexer
{
    /// <summary>Line continuations allowed in one logical line (§4.1).</summary>
    public const int MaxContinuations = 24;
    /// <summary>Identifier length (§4.2).</summary>
    public const int MaxIdentifierLength = 255;

    readonly SourceText source;
    readonly string text;
    readonly ScriptLimits limits;
    readonly List<ScriptDiagnostic> diagnostics;
    readonly List<ScriptToken> tokens = [];
    readonly List<ScriptTrivia> trivia = [];
    int position;
    bool lineHasTokens;
    bool statementStart = true;
    int continuations;

    Lexer(SourceText source, ScriptLimits limits, List<ScriptDiagnostic> diagnostics)
    { this.source = source; text = source.Text; this.limits = limits; this.diagnostics = diagnostics; }

    public static List<ScriptToken> Tokenize(SourceText source, ScriptLimits limits, List<ScriptDiagnostic> diagnostics)
    {
        var lexer = new Lexer(source, limits, diagnostics);
        lexer.CheckLineLengths();
        lexer.Run();
        return lexer.tokens;
    }

    void Report(string code, int start, int end, string message) => diagnostics.Add(new(code, ScriptDiagnosticSeverity.Error, source.Span(start, end), message));

    void CheckLineLengths()
    {
        int lineStart = 0;
        for (int i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && text[i] != '\n') continue;
            int end = i > lineStart && text[i - 1] == '\r' && i < text.Length ? i - 1 : i;
            int bytes = Encoding.UTF8.GetByteCount(text.AsSpan(lineStart, end - lineStart));
            if (bytes > limits.MaxLineBytes)
                Report(LineTooLong, lineStart, end, $"A physical line has {bytes} bytes; at most {limits.MaxLineBytes} are allowed (CharacterScript.md §4.1).");
            lineStart = i + 1;
        }
    }

    char Peek(int ahead = 0) => position + ahead < text.Length ? text[position + ahead] : '\0';
    bool AtLineEnd(int index) => index >= text.Length || text[index] == '\n' || (text[index] == '\r' && index + 1 < text.Length && text[index + 1] == '\n');
    int LineEndLength(int index) => index >= text.Length ? 0 : text[index] == '\n' ? 1 : 2;

    void AddTrivia(ScriptTriviaKind kind, int start) => trivia.Add(new(kind, text[start..position], start));

    void Emit(ScriptTokenKind kind, int start, ScriptTokenClass tokenClass)
    {
        var token = new ScriptToken(source, kind, start, text[start..position], [.. trivia], tokenClass);
        trivia.Clear();
        tokens.Add(token);
        if (kind != ScriptTokenKind.NewLine && kind != ScriptTokenKind.EndOfFile) lineHasTokens = true;
        statementStart = kind is ScriptTokenKind.Colon or ScriptTokenKind.NewLine or ScriptTokenKind.Then or ScriptTokenKind.Else;
    }

    ScriptToken Last => tokens[^1];

    void Run()
    {
        while (position < text.Length)
        {
            char c = text[position];
            int start = position;
            if (c is ' ' or '\t')
            {
                while (Peek() is ' ' or '\t') position++;
                AddTrivia(ScriptTriviaKind.Whitespace, start);
            }
            else if (c == '\n' || (c == '\r' && Peek(1) == '\n'))
            {
                position += c == '\n' ? 1 : 2;
                if (lineHasTokens) { Emit(ScriptTokenKind.NewLine, start, ScriptTokenClass.None); lineHasTokens = false; }
                else { AddTrivia(ScriptTriviaKind.EndOfLine, start); statementStart = true; }
                continuations = 0;
            }
            else if (c == '\'') { SkipToLineEnd(); AddTrivia(ScriptTriviaKind.Comment, start); }
            else if (c == '_' && position > 0 && text[position - 1] is ' ' or '\t' && AtLineEnd(position + 1))
            {
                position += 1 + LineEndLength(position + 1);
                AddTrivia(ScriptTriviaKind.LineContinuation, start);
                if (++continuations == MaxContinuations + 1)
                    Report(LineTooLong, LineStartOf(start), LineStartOf(start), $"A logical line may have at most {MaxContinuations} line continuations (CharacterScript.md §4.1).");
            }
            else if (IsLetter(c)) LexWord(start);
            else if (IsDigit(c) || (c == '.' && IsDigit(Peek(1)))) LexNumber(start);
            else if (c == '&' && (Peek(1) is 'H' or 'h' or 'O' or 'o')) LexRadix(start);
            else if (c == '"') LexString(start);
            else if (!LexOperator(start))
            {
                position += char.IsHighSurrogate(c) && char.IsLowSurrogate(Peek(1)) ? 2 : 1;
                AddTrivia(ScriptTriviaKind.Skipped, start);
                Report(InvalidCharacter, start, position, c > 127 || char.IsControl(c)
                    ? $"The character U+{char.ConvertToUtf32(text, start):X4} is not allowed outside strings and comments; only ASCII is (CharacterScript.md §4.1)."
                    : $"The character '{c}' cannot start a token (CharacterScript.md §4.2).");
            }
        }
        if (lineHasTokens) Emit(ScriptTokenKind.NewLine, position, ScriptTokenClass.None);
        Emit(ScriptTokenKind.EndOfFile, position, ScriptTokenClass.None);
    }

    /// <summary>Skips a comment to the end of its line; a CR not followed by LF is <c>invalid-character</c> there too (§4.1).</summary>
    void SkipToLineEnd()
    {
        while (!AtLineEnd(position))
        {
            ReportLoneCarriageReturn(position);
            position++;
        }
    }

    void ReportLoneCarriageReturn(int index)
    {
        if (text[index] == '\r') Report(InvalidCharacter, index, index + 1, "A CR that is not followed by LF is not a line end (CharacterScript.md §4.1).");
    }

    /// <summary>The offset of the start of the physical line containing <paramref name="index"/> (<c>line-too-long</c> is reported at
    /// column 1, §16.3).</summary>
    int LineStartOf(int index)
    {
        while (index > 0 && text[index - 1] != '\n') index--;
        return index;
    }

    static bool IsLetter(char c) => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z';
    static bool IsDigit(char c) => c is >= '0' and <= '9';
    static bool IsWordChar(char c) => IsLetter(c) || IsDigit(c) || c == '_';
    static bool IsHex(char c) => IsDigit(c) || c is >= 'A' and <= 'F' or >= 'a' and <= 'f';

    void LexWord(int start)
    {
        while (IsWordChar(Peek())) position++;
        string word = text[start..position];
        if (Peek() == '$')
        {
            if (Keywords.IsStringFunction(word))
            {
                position++;
                Emit(ScriptTokenKind.StringFunctionName, start, ScriptTokenClass.Identifier);
                return;
            }
        }
        var keyword = Keywords.Lookup(word);
        if (keyword == ScriptTokenKind.Rem && statementStart && (Peek() is ' ' or '\t' || AtLineEnd(position)))
        {
            SkipToLineEnd();
            AddTrivia(ScriptTriviaKind.RemComment, start);
            return;
        }
        if (keyword is { } k)
        {
            Emit(k, start, k is ScriptTokenKind.Boolean or ScriptTokenKind.Byte or ScriptTokenKind.Double or ScriptTokenKind.Integer
                or ScriptTokenKind.Long or ScriptTokenKind.Single or ScriptTokenKind.String ? ScriptTokenClass.TypeName : ScriptTokenClass.Keyword);
            return;
        }
        if (word.Length > MaxIdentifierLength)
            Report(UnexpectedToken, start, position, $"An identifier has {word.Length} characters; at most {MaxIdentifierLength} are allowed (CharacterScript.md §4.2).");
        Emit(ScriptTokenKind.Identifier, start, ScriptTokenClass.Identifier);
        CheckSuffix();
    }

    /// <summary>A type-suffix character directly after an identifier or a number (§4.2). <c>%</c>, <c>!</c>, <c>#</c>, <c>@</c> and
    /// <c>$</c> always are; <c>&amp;</c> and <c>^</c> only when the next character cannot begin an operand (otherwise they are the
    /// operators, as in <c>2^3</c> and <c>a&amp;b</c>).</summary>
    void CheckSuffix()
    {
        char c = Peek();
        bool suffix = c is '%' or '!' or '#' or '@' or '$';
        if (c is '&' or '^')
        {
            char next = Peek(1);
            suffix = !(IsLetter(next) || IsDigit(next) || next is '.' or '"' or '(' or '-' or '&');
        }
        if (!suffix) return;
        int start = position++;
        AddTrivia(ScriptTriviaKind.Skipped, start);
        Report(TypeSuffix, start, position, c == '$'
            ? $"'$' may follow only the string-function names of CharacterScript.md §11 (Left$, Mid$, …); declare the type with As."
            : $"Type suffixes such as '{c}' are not part of CharacterScript; declare the type with As (CharacterScript.md §4.2).");
    }

    void LexNumber(int start)
    {
        bool floating = false;
        while (IsDigit(Peek())) position++;
        if (Peek() == '.') { floating = true; position++; while (IsDigit(Peek())) position++; }
        if (Peek() is 'E' or 'e' && (IsDigit(Peek(1)) || (Peek(1) is '+' or '-' && IsDigit(Peek(2)))))
        {
            floating = true; position += 2;
            while (IsDigit(Peek())) position++;
        }
        bool malformed = false;
        if (IsWordChar(Peek()) || Peek() == '.') { malformed = true; while (IsWordChar(Peek()) || Peek() == '.') position++; }
        string literal = text[start..position];
        Emit(floating ? ScriptTokenKind.FloatLiteral : ScriptTokenKind.IntegerLiteral, start, floating ? ScriptTokenClass.FloatLiteral : ScriptTokenClass.IntegerLiteral);
        if (malformed) { Report(InvalidNumber, start, position, $"'{literal}' is not a number (CharacterScript.md §4.2)."); return; }
        if (floating)
        {
            if (ScriptFormatting.TryParseFloatLiteral(literal, out double value)) Last.Value = ScriptValue.FromDouble(value);
            else Report(InvalidNumber, start, position, $"The literal {literal} is too large for a Double (CharacterScript.md §4.2).");
        }
        else
        {
            string digits = literal.TrimStart('0');
            if (digits.Length <= 10 && long.Parse(digits.Length == 0 ? "0" : digits, System.Globalization.CultureInfo.InvariantCulture) is long n && n <= int.MaxValue)
                Last.Value = n <= short.MaxValue ? ScriptValue.FromInteger((short)n) : ScriptValue.FromLong((int)n);
            else if (ScriptFormatting.TryParseFloatLiteral(literal + ".", out double value)) Last.Value = ScriptValue.FromDouble(value);
            else Report(InvalidNumber, start, position, $"The literal {literal} is too large for a Double (CharacterScript.md §4.2).");
        }
        CheckSuffix();
    }

    void LexRadix(int start)
    {
        bool hex = Peek(1) is 'H' or 'h';
        position += 2;
        int digitsStart = position;
        while (hex ? IsHex(Peek()) : Peek() is >= '0' and <= '7') position++;
        int count = position - digitsStart;
        bool malformed = IsWordChar(Peek());
        while (IsWordChar(Peek())) position++;
        Emit(ScriptTokenKind.IntegerLiteral, start, ScriptTokenClass.IntegerLiteral);
        string literal = text[start..position];
        ulong value = 0;
        if (!malformed && count > 0)
            foreach (char d in text.AsSpan(digitsStart, count)) value = value * (hex ? 16UL : 8UL) + (ulong)Convert.ToInt32(d.ToString(), 16);
        if (malformed || count == 0 || count > (hex ? 8 : 11) || value > uint.MaxValue)
        {
            Report(InvalidNumber, start, position, hex
                ? $"'{literal}' is not a hexadecimal literal: &H needs 1 to 8 hexadecimal digits (CharacterScript.md §4.2)."
                : $"'{literal}' is not an octal literal: &O needs 1 to 11 octal digits with a value below 2^32 (CharacterScript.md §4.2).");
            return;
        }
        Last.Value = ScriptValue.FromLong(unchecked((int)(uint)value));
        CheckSuffix();
    }

    void LexString(int start)
    {
        position++;
        var content = new StringBuilder();
        bool closed = false;
        while (!AtLineEnd(position))
        {
            char c = text[position];
            if (c == '"')
            {
                if (Peek(1) == '"') { content.Append('"'); position += 2; continue; }
                position++; closed = true; break;
            }
            ReportLoneCarriageReturn(position);
            content.Append(c); position++;
        }
        Emit(ScriptTokenKind.StringLiteral, start, ScriptTokenClass.StringLiteral);
        Last.StringValue = content.ToString();
        if (!closed) Report(UnterminatedString, start, position, "A string literal must end with \" on the same line (CharacterScript.md §4.2).");
    }

    bool LexOperator(int start)
    {
        char c = text[position], n = Peek(1);
        (ScriptTokenKind kind, int length) = c switch
        {
            '+' => (ScriptTokenKind.Plus, 1), '-' => (ScriptTokenKind.Minus, 1), '*' => (ScriptTokenKind.Asterisk, 1), '/' => (ScriptTokenKind.Slash, 1),
            '\\' => (ScriptTokenKind.Backslash, 1), '^' => (ScriptTokenKind.Caret, 1), '&' => (ScriptTokenKind.Ampersand, 1), '=' => (ScriptTokenKind.Equals, 1),
            '<' => n == '>' ? (ScriptTokenKind.NotEquals, 2) : n == '=' ? (ScriptTokenKind.LessOrEqual, 2) : (ScriptTokenKind.Less, 1),
            '>' => n == '=' ? (ScriptTokenKind.GreaterOrEqual, 2) : (ScriptTokenKind.Greater, 1),
            '(' => (ScriptTokenKind.OpenParen, 1), ')' => (ScriptTokenKind.CloseParen, 1), ',' => (ScriptTokenKind.Comma, 1), '.' => (ScriptTokenKind.Dot, 1),
            ':' => n == '=' ? (ScriptTokenKind.ColonEquals, 2) : (ScriptTokenKind.Colon, 1),
            _ => (ScriptTokenKind.EndOfFile, 0),
        };
        if (length == 0) return false;
        position += length;
        Emit(kind, start, kind is ScriptTokenKind.OpenParen or ScriptTokenKind.CloseParen or ScriptTokenKind.Comma or ScriptTokenKind.Dot or ScriptTokenKind.Colon
            ? ScriptTokenClass.Punctuation : ScriptTokenClass.Operator);
        return true;
    }
}
