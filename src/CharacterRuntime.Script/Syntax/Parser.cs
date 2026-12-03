using System.Globalization;
using static CharacterRuntime.Script.ScriptDiagnosticCodes;
using K = CharacterRuntime.Script.Syntax.ScriptTokenKind;

namespace CharacterRuntime.Script.Syntax;

/// <summary>
/// The recursive-descent parser of CharacterScript.md §15 with the resolved ambiguities of §15.5. It never executes code. Errors are
/// reported once and the parser recovers at the next logical line (an <see cref="InvalidStatement"/> keeps the tokens of the line); a
/// block whose header cannot be read keeps its body inside an <see cref="InvalidStatement"/>, so later lines still pair with their
/// block ends. Block nesting, <c>Parallel</c> nesting and expression size are limited (§17).
/// </summary>
internal sealed class Parser
{
    readonly List<ScriptToken> tokens;
    readonly ScriptLimits limits;
    readonly List<ScriptDiagnostic> diagnostics;
    readonly SourceText source;
    int pos;
    // open blocks of the current procedure (innermost last), for block ends and nesting limits
    readonly List<Block> open = [];
    int parallelDepth;
    // expression limits: the first token of the current top-level expression and the recursion depth inside it
    ScriptToken? expressionStart;
    int expressionRecursion;
    bool singleLineIf;

    enum Block { Procedure, Type, If, Select, For, Do, While, With, Parallel }

    /// <summary>Thrown after a parse error has been reported; caught where the parser recovers.</summary>
    sealed class SyntaxError : Exception { }

    Parser(SourceText source, List<ScriptToken> tokens, ScriptLimits limits, List<ScriptDiagnostic> diagnostics)
    { this.source = source; this.tokens = tokens; this.limits = limits; this.diagnostics = diagnostics; }

    /// <summary>Parses the tokens; returns null when the version is unsupported (the text is then not read further).</summary>
    public static ScriptRoot? Parse(SourceText source, List<ScriptToken> tokens, ScriptLimits limits, List<ScriptDiagnostic> diagnostics, out int consumedEnd)
    {
        var parser = new Parser(source, tokens, limits, diagnostics);
        var root = parser.ParseScript(out consumedEnd);
        return root;
    }

    // ───────────────────────────── token helpers ─────────────────────────────

    ScriptToken Current => tokens[pos];
    ScriptToken PeekToken(int ahead) => tokens[Math.Min(pos + ahead, tokens.Count - 1)];
    ScriptToken Take() { var t = tokens[pos]; if (pos < tokens.Count - 1) pos++; return t; }
    bool Is(K kind) => Current.Kind == kind;
    static bool IsLineEnd(K kind) => kind is K.NewLine or K.EndOfFile;
    bool AtStatementEnd => IsLineEnd(Current.Kind) || Is(K.Colon) || (singleLineIf && Is(K.Else));

    ScriptToken Expect(List<ScriptSyntaxElement> e, K kind, string what)
    {
        if (!Is(kind)) throw Unexpected(what);
        var t = Take(); e.Add(t); return t;
    }

    void Report(string code, ScriptToken at, string message) => Report(code, at.Span, message);
    void Report(string code, SourceSpan span, string message) => diagnostics.Add(new(code, ScriptDiagnosticSeverity.Error, span, message));

    SyntaxError Fail(string code, ScriptToken at, string message) { Report(code, at, message); return new SyntaxError(); }

    /// <summary>The diagnostic for an unexpected token: <c>not-supported</c> for the reserved words without meaning (naming the
    /// alternative), <c>unexpected-token</c> otherwise.</summary>
    SyntaxError Unexpected(string expected)
    {
        var t = Current;
        if (t.IsKeyword && Keywords.Unsupported(t.Kind) is { } alternative) return Fail(NotSupported, t, alternative);
        string found = t.Kind switch { K.NewLine => "the end of the line", K.EndOfFile => "the end of the script", _ => $"'{t.Text}'" };
        return Fail(UnexpectedToken, t, $"{expected} expected, but {found} was found.");
    }

    /// <summary>An identifier in a declaring position: keywords are <c>reserved-word</c> (§4.3).</summary>
    ScriptToken ExpectName(List<ScriptSyntaxElement> e, string what)
    {
        if (Current.IsKeyword) throw Fail(ReservedWord, Current, $"'{Current.Text}' is a reserved word and cannot be used as a name (CharacterScript.md §4.3).");
        return Expect(e, K.Identifier, what);
    }

    /// <summary>Adds the remaining tokens of the logical line (not its line end) to <paramref name="e"/>.</summary>
    void SkipRestOfLine(List<ScriptSyntaxElement> e) { while (!IsLineEnd(Current.Kind)) e.Add(Take()); }

    void EndLine(List<ScriptSyntaxElement> e)
    {
        if (!IsLineEnd(Current.Kind)) throw Unexpected("The end of the line");
        if (Is(K.NewLine)) e.Add(Take());
    }

    /// <summary>Recovery: the tokens from <paramref name="start"/> to the end of the logical line become an invalid statement.</summary>
    InvalidStatement Recover(int start)
    {
        pos = start;
        var e = new List<ScriptSyntaxElement>();
        SkipRestOfLine(e);
        if (Is(K.NewLine)) e.Add(Take());
        if (e.Count == 0) throw new InvalidOperationException("The parser cannot recover at the end of the script.");
        return new InvalidStatement([.. e]);
    }

    // ───────────────────────────── module ─────────────────────────────

    ScriptRoot? ParseScript(out int consumedEnd)
    {
        var e = new List<ScriptSyntaxElement>();
        var members = new List<ScriptNode>();
        VersionDirective? version = null;
        consumedEnd = source.Length;
        if (Is(K.Version))
        {
            int start = pos;
            try
            {
                version = ParseVersion(out var number);
                e.Add(version);
                // §3.1 (decision G.3): a major other than 1 (there is no version 0), or major 1 with a higher minor
                if (version.Major != CharacterScript.SupportedMajor || version.Minor > CharacterScript.SupportedMinor)
                {
                    Report(UnsupportedVersion, number.Span, $"Version {version.Major}.{version.Minor} is not supported; this implementation supports CharacterScript {CharacterScript.SupportedMajor}.{CharacterScript.SupportedMinor} (CharacterScript.md §3.1).");
                    consumedEnd = version.Span.End;
                    return null;
                }
            }
            catch (SyntaxError) { var bad = Recover(start); e.Add(bad); members.Add(bad); }
        }
        else Report(MissingVersion, Current, "The first line must be 'Version 1.0' (CharacterScript.md §3.1).");

        while (!Is(K.EndOfFile)) ParseModuleLine(e, members);
        e.Add(Take());
        return new ScriptRoot([.. e], version, members);
    }

    VersionDirective ParseVersion(out ScriptToken number)
    {
        var e = new List<ScriptSyntaxElement> { Take() };
        number = Current;
        if (number.Kind != K.FloatLiteral || !IsVersionNumber(number.Text, out int major, out int minor))
            throw Unexpected("A version number 'major.minor' (for example 1.0)");
        e.Add(Take());
        EndLine(e);
        return new VersionDirective([.. e], major, minor);
    }

    /// <summary>Decision B.4: <c>digits "." digits</c>, no exponent; major and minor are decimal integers (leading zeros allowed).</summary>
    static bool IsVersionNumber(string text, out int major, out int minor)
    {
        major = minor = 0;
        int dot = text.IndexOf('.');
        if (dot <= 0 || dot == text.Length - 1) return false;
        string a = text[..dot], b = text[(dot + 1)..];
        if (!a.All(char.IsAsciiDigit) || !b.All(char.IsAsciiDigit)) return false;
        major = Number(a); minor = Number(b);
        return true;
        static int Number(string digits)
        {
            digits = digits.TrimStart('0');
            return digits.Length == 0 ? 0 : digits.Length > 9 ? int.MaxValue : int.Parse(digits, CultureInfo.InvariantCulture);
        }
    }

    void ParseModuleLine(List<ScriptSyntaxElement> e, List<ScriptNode> members)
    {
        int start = pos;
        try
        {
            ScriptNode node = Current.Kind switch
            {
                K.Option => ParseOption(),
                K.Const => ParseConst(moduleLevel: true),
                K.Dim => ParseDim(moduleLevel: true),
                K.Event => ParseEvent(),
                K.Type => ParseType(null),
                K.Sub or K.Function => ParseProcedure(null),
                K.Private => PeekToken(1).Kind switch
                {
                    K.Type => ParseType(Take()),
                    K.Sub or K.Function => ParseProcedure(Take()),
                    K.Identifier => throw Fail(NotSupported, Current, "Module variables are declared with Dim (CharacterScript.md §5.1)."),
                    _ => throw UnexpectedAfter(),
                },
                K.Public => PeekToken(1).Kind switch
                {
                    K.Sub or K.Function => ParseProcedure(Take()),
                    K.Type => PublicType(),
                    K.Identifier => throw Fail(NotSupported, Current, "Module variables are declared with Dim; hosts reach scripts through entry points and events (CharacterScript.md §5.1)."),
                    _ => throw UnexpectedAfter(),
                },
                _ when IsCloserLine() is not null => throw Fail(BlockMismatch, Current, $"'{LineText()}' has no matching block start."),
                _ when Current.IsKeyword && Keywords.Unsupported(Current.Kind) is { } alternative => throw Fail(NotSupported, Current, alternative),
                K.Identifier or K.Dot or K.StringFunctionName or K.Call or K.Let or K.Set or K.If or K.For or K.Do or K.While or K.Select
                    or K.With or K.Parallel or K.ReDim or K.Erase or K.Exit or K.On or K.Resume or K.RaiseEvent or K.Sleep or K.Wait
                    or K.Unload or K.DoEvents or K.End or K.Static
                    => throw Fail(UnexpectedToken, Current, "Executable statements and Static declarations must be inside a procedure (CharacterScript.md §3.1)."),
                _ => throw Unexpected("A declaration or a procedure"),
            };
            e.Add(node); members.Add(node);
        }
        catch (SyntaxError) { var bad = Recover(start); e.Add(bad); members.Add(bad); }
    }

    SyntaxError UnexpectedAfter() { Take(); return Unexpected("Sub, Function or Type"); }

    /// <summary><c>Public Type</c> (decision I.2): reported once as <c>not-supported</c> at <c>Public</c>, then parsed as a type
    /// declaration so that its fields and <c>End Type</c> give no follow-on diagnostics.</summary>
    TypeDeclaration PublicType()
    {
        Report(NotSupported, Current, "Records cannot be Public: they do not cross the host boundary; write Private Type or Type (CharacterScript.md §5.3).");
        return ParseType(Take());
    }

    string LineText()
    {
        int i = pos;
        var parts = new List<string>();
        while (i < tokens.Count && !IsLineEnd(tokens[i].Kind) && parts.Count < 2) parts.Add(tokens[i++].Text);
        return string.Join(' ', parts);
    }

    OptionExplicitStatement ParseOption()
    {
        var e = new List<ScriptSyntaxElement> { Take() };
        if (Is(K.Identifier) && Current.Text.Equals("Explicit", StringComparison.OrdinalIgnoreCase)) { Current.Class = ScriptTokenClass.Keyword; e.Add(Take()); }
        else if (Is(K.Identifier) && Current.Text.ToUpperInvariant() is "BASE" or "COMPARE" or "PRIVATE")
            throw Fail(NotSupported, Current, $"Option {Current.Text} is not available: there is one language definition (CharacterScript.md §2).");
        else throw Unexpected("'Explicit'");
        EndLine(e);
        return new OptionExplicitStatement([.. e]);
    }

    EventDeclaration ParseEvent()
    {
        var e = new List<ScriptSyntaxElement> { Take() };
        var name = ExpectName(e, "An event name");
        var parameters = Is(K.OpenParen) ? ParseParameterList(e, isEvent: true) : [];
        EndLine(e);
        return new EventDeclaration([.. e], name, parameters);
    }

    TypeDeclaration ParseType(ScriptToken? access)
    {
        var e = new List<ScriptSyntaxElement>();
        if (access is not null) e.Add(access);
        bool isPrivate = access?.Kind == K.Private;
        var typeKeyword = Take(); e.Add(typeKeyword);
        var name = ExpectName(e, "A record type name");
        EndLine(e);
        var fields = new List<FieldDeclarator>();
        open.Add(Block.Type);
        try
        {
            while (true)
            {
                if (Is(K.End) && PeekToken(1).Kind == K.Type) break;
                if (Is(K.EndOfFile) || IsCloserLine() is not null)
                {
                    Report(BlockMismatch, Current, "'End Type' expected (CharacterScript.md §5.3).");
                    return new TypeDeclaration([.. e], isPrivate, name, fields);
                }
                int start = pos;
                try
                {
                    var fe = new List<ScriptSyntaxElement>();
                    var fieldName = ExpectName(fe, "A field name");
                    IReadOnlyList<ArrayBound>? bounds = null;
                    if (Is(K.OpenParen))
                    {
                        if (PeekToken(1).Kind == K.CloseParen) throw Fail(NotSupported, Current, "Dynamic array fields are not available in version 1; give the field constant bounds (CharacterScript.md §5.3, §19).");
                        fe.Add(Take()); bounds = ParseDimList(fe); Expect(fe, K.CloseParen, "')'");
                    }
                    var type = ParseAsType(fe, allowMissing: true);
                    var field = new FieldDeclarator([.. fe], fieldName, bounds, type);
                    e.Add(field); fields.Add(field);
                    EndLine(e);
                }
                catch (SyntaxError) { e.Add(Recover(start)); }
            }
        }
        finally { open.RemoveAt(open.Count - 1); }
        e.Add(Take()); e.Add(Take());
        Header(e, () => { });
        return new TypeDeclaration([.. e], isPrivate, name, fields);
    }

    ScriptNode ParseProcedure(ScriptToken? access)
    {
        var e = new List<ScriptSyntaxElement>();
        if (access is not null) e.Add(access);
        var keyword = Take(); e.Add(keyword);
        bool isFunction = keyword.Kind == K.Function;
        ScriptToken? name = null, returnType = null;
        IReadOnlyList<ParameterDeclaration> parameters = [];
        bool failed = false;
        try
        {
            name = ExpectName(e, isFunction ? "A function name" : "A procedure name");
            if (Is(K.OpenParen)) parameters = ParseParameterList(e, isEvent: false);
            if (isFunction)
            {
                returnType = ParseAsType(e, allowMissing: true);
                if (Is(K.OpenParen)) throw Fail(NotSupported, Current, "A Function cannot return an array (CharacterScript.md §5.2).");
            }
            EndLine(e);
        }
        catch (SyntaxError)
        {
            failed = true;
            SkipRestOfLine(e);
            if (Is(K.NewLine)) e.Add(Take());
        }
        open.Clear(); parallelDepth = 0;
        open.Add(Block.Procedure);
        var body = ParseBody(e);
        open.Clear();
        if (Is(K.End) && PeekToken(1).Kind is K.Sub or K.Function)
        {
            if ((PeekToken(1).Kind == K.Function) != isFunction)
                Report(BlockMismatch, Current, isFunction ? "'End Function' expected." : "'End Sub' expected.");
            e.Add(Take()); e.Add(Take());
            if (!IsLineEnd(Current.Kind)) { Report(UnexpectedToken, Current, "The end of the line expected."); SkipRestOfLine(e); }
            if (Is(K.NewLine)) e.Add(Take());
        }
        else Report(BlockMismatch, Current, isFunction ? "'End Function' expected (CharacterScript.md §7.3)." : "'End Sub' expected (CharacterScript.md §7.3).");
        if (failed) return new InvalidStatement([.. e]);
        return isFunction
            ? new FunctionProcedure([.. e], access, name!, parameters, returnType, body)
            : new SubProcedure([.. e], access, name!, parameters, body);
    }

    IReadOnlyList<ParameterDeclaration> ParseParameterList(List<ScriptSyntaxElement> e, bool isEvent)
    {
        e.Add(Take());
        var result = new List<ParameterDeclaration>();
        bool optionalSeen = false;
        if (!Is(K.CloseParen))
        {
            while (true)
            {
                var p = ParseParameter(isEvent);
                if (optionalSeen && !p.IsOptional) { Report(UnexpectedToken, p.Span, "Optional parameters must follow the required ones (CharacterScript.md §7.3)."); throw new SyntaxError(); }
                optionalSeen |= p.IsOptional;
                result.Add(p); e.Add(p);
                if (!Is(K.Comma)) break;
                e.Add(Take());
            }
        }
        Expect(e, K.CloseParen, "')'");
        return result;
    }

    ParameterDeclaration ParseParameter(bool isEvent)
    {
        var e = new List<ScriptSyntaxElement>();
        bool optional = false;
        ScriptToken? passing = null;
        if (Is(K.ParamArray)) throw Fail(NotSupported, Current, Keywords.Unsupported(K.ParamArray)!);
        if (Is(K.Optional))
        {
            if (isEvent) throw Fail(NotSupported, Current, "Event parameters cannot be Optional (CharacterScript.md §9.5).");
            optional = true; e.Add(Take());
        }
        if (Is(K.ByVal) || Is(K.ByRef))
        {
            if (isEvent && Is(K.ByRef)) throw Fail(NotSupported, Current, "Event parameters are ByVal (CharacterScript.md §5.1, §9.5).");
            passing = Take(); e.Add(passing);
        }
        else if (isEvent) throw Fail(NotSupported, Current, "Event parameters are passed by value: write ByVal (CharacterScript.md §5.1, §9.5).");
        var name = ExpectName(e, "A parameter name");
        bool isArray = false;
        if (Is(K.OpenParen))
        {
            if (isEvent) throw Fail(NotSupported, Current, "Event parameters are scalars (CharacterScript.md §9.5).");
            e.Add(Take()); Expect(e, K.CloseParen, "')' (an array parameter is written Name() As Type)"); isArray = true;
        }
        var type = ParseAsType(e, allowMissing: true);
        ScriptExpression? defaultValue = null;
        if (Is(K.Equals))
        {
            if (!optional) throw Fail(UnexpectedToken, Current, "Only Optional parameters have a default value (CharacterScript.md §7.3).");
            e.Add(Take());
            defaultValue = ParseTopExpression(); e.Add(defaultValue);
        }
        else if (optional) throw Fail(UnexpectedToken, Current, "An Optional parameter needs a default value: '= constant' (CharacterScript.md §7.3).");
        return new ParameterDeclaration([.. e], optional, passing, name, isArray, type, defaultValue);
    }

    /// <summary><c>As type-name</c>; with <paramref name="allowMissing"/> a missing <c>As</c> is left to the binder (<c>missing-type</c>).</summary>
    ScriptToken? ParseAsType(List<ScriptSyntaxElement> e, bool allowMissing)
    {
        if (!Is(K.As))
        {
            if (allowMissing) return null;
            throw Unexpected("'As'");
        }
        e.Add(Take());
        if (Is(K.New)) throw Fail(NotSupported, Current, Keywords.Unsupported(K.New)!);
        if (Current.Kind is K.Byte or K.Integer or K.Long or K.Single or K.Double or K.Boolean or K.String or K.Identifier)
        {
            var type = Take(); e.Add(type);
            type.Class = ScriptTokenClass.TypeName;
            if (type.Kind == K.String && Is(K.Asterisk)) throw Fail(NotSupported, Current, "Fixed-length strings are not available (CharacterScript.md §2).");
            return type;
        }
        if (Current.IsKeyword && Keywords.Unsupported(Current.Kind) is { } alternative) throw Fail(NotSupported, Current, alternative);
        throw Unexpected("A type name");
    }

    IReadOnlyList<ArrayBound> ParseDimList(List<ScriptSyntaxElement> e)
    {
        var bounds = new List<ArrayBound>();
        while (true)
        {
            var be = new List<ScriptSyntaxElement>();
            var first = ParseTopExpression(); be.Add(first);
            ArrayBound bound;
            if (Is(K.To)) { be.Add(Take()); var upper = ParseTopExpression(); be.Add(upper); bound = new ArrayBound([.. be], first, upper); }
            else bound = new ArrayBound([.. be], null, first);
            bounds.Add(bound); e.Add(bound);
            if (!Is(K.Comma)) break;
            e.Add(Take());
        }
        return bounds;
    }

    VariableDeclarator ParseVariable()
    {
        var e = new List<ScriptSyntaxElement>();
        var name = ExpectName(e, "A variable name");
        IReadOnlyList<ArrayBound>? bounds = null;
        if (Is(K.OpenParen))
        {
            e.Add(Take());
            bounds = Is(K.CloseParen) ? [] : ParseDimList(e);
            Expect(e, K.CloseParen, "')'");
        }
        var type = ParseAsType(e, allowMissing: true);
        return new VariableDeclarator([.. e], name, bounds, type);
    }

    DimStatement ParseDim(bool moduleLevel)
    {
        var e = new List<ScriptSyntaxElement> { Take() };
        bool withEvents = false;
        if (Is(K.WithEvents))
        {
            if (!moduleLevel) throw Fail(UnexpectedToken, Current, "Dim WithEvents is allowed only at module level (CharacterScript.md §5.1).");
            withEvents = true; e.Add(Take());
        }
        var variables = ParseVariableList(e);
        if (moduleLevel) EndLine(e);
        return new DimStatement([.. e], withEvents, variables);
    }

    List<VariableDeclarator> ParseVariableList(List<ScriptSyntaxElement> e)
    {
        var variables = new List<VariableDeclarator>();
        while (true)
        {
            var v = ParseVariable(); variables.Add(v); e.Add(v);
            if (!Is(K.Comma)) break;
            e.Add(Take());
        }
        return variables;
    }

    ConstStatement ParseConst(bool moduleLevel)
    {
        var e = new List<ScriptSyntaxElement> { Take() };
        var items = new List<ConstantDeclarator>();
        while (true)
        {
            var ce = new List<ScriptSyntaxElement>();
            var name = ExpectName(ce, "A constant name");
            var type = ParseAsType(ce, allowMissing: true);
            Expect(ce, K.Equals, "'='");
            var value = ParseTopExpression(); ce.Add(value);
            var item = new ConstantDeclarator([.. ce], name, type, value);
            items.Add(item); e.Add(item);
            if (!Is(K.Comma)) break;
            e.Add(Take());
        }
        if (moduleLevel) EndLine(e);
        return new ConstStatement([.. e], items);
    }

    // ───────────────────────────── bodies and blocks ─────────────────────────────

    /// <summary>Classifies a line that ends or continues a block: returns the block kind it belongs to, or null.</summary>
    Block? IsCloserLine()
    {
        var t = Current; var n = PeekToken(1);
        return t.Kind switch
        {
            K.End => n.Kind switch
            {
                K.If => Block.If, K.Select => Block.Select, K.With => Block.With, K.Parallel => Block.Parallel,
                K.Sub or K.Function => Block.Procedure, K.Type => Block.Type, _ => null,
            },
            K.ElseIf => Block.If,
            K.Else => Block.If,
            K.Case => Block.Select,
            K.Next => Block.For,
            K.Loop => Block.Do,
            K.Wend => Block.While,
            K.Branch => Block.Parallel,
            K.Sub or K.Function => Block.Procedure,
            K.Private or K.Public when n.Kind is K.Sub or K.Function or K.Type => Block.Procedure,
            K.Type => Block.Procedure,
            K.Event => Block.Procedure,
            _ => null,
        };
    }

    /// <summary>Parses body lines until a line that ends or continues an open block (or the end of the script).</summary>
    List<ScriptNode> ParseBody(List<ScriptSyntaxElement> e)
    {
        var items = new List<ScriptNode>();
        while (!Is(K.EndOfFile))
        {
            if (IsCloserLine() is { } closer)
            {
                if (open.Contains(closer)) return items;
                // decision I.1: a block end that does not match the innermost open block closes that block (see Close)
                if (IsBlockEndLine() && open[^1] is not (Block.Procedure or Block.Type)) return items;
                Report(BlockMismatch, Current, $"'{LineText()}' has no matching block start.");
                var bad = Recover(pos); e.Add(bad); items.Add(bad);
                continue;
            }
            ParseBodyLine(e, items);
        }
        return items;
    }

    void ParseBodyLine(List<ScriptSyntaxElement> e, List<ScriptNode> items)
    {
        int start = pos, elementCount = e.Count, itemCount = items.Count;
        try
        {
            if (Is(K.Identifier) && PeekToken(1).Kind == K.Colon)
            {
                var le = new List<ScriptSyntaxElement>();
                var name = Take(); name.Class = ScriptTokenClass.Label;
                le.Add(name); le.Add(Take());
                var label = new LabelNode([.. le], name);
                e.Add(label); items.Add(label);
                if (IsLineEnd(Current.Kind)) { if (Is(K.NewLine)) e.Add(Take()); return; }
                Report(LabelNotAlone, name, "A label must stand alone on its line; write the statement on the next line, or use Call to call a procedure (CharacterScript.md §4.2).");
            }
            if (BlockStart() is { } block)
            {
                var node = ParseBlock(block);
                e.Add(node); items.Add(node);
                return;
            }
            ParseStatementList(e, items);
            EndLine(e);
        }
        catch (SyntaxError)
        {
            e.RemoveRange(elementCount, e.Count - elementCount);
            items.RemoveRange(itemCount, items.Count - itemCount);
            var bad = Recover(start); e.Add(bad); items.Add(bad);
        }
    }

    /// <summary>The block a line starts, or null. An <c>If</c> line is a block when <c>Then</c> is its last token (§15.5 rule 6).</summary>
    Block? BlockStart() => Current.Kind switch
    {
        K.If => LastTokenOfLine().Kind == K.Then ? Block.If : null,
        K.Select => Block.Select, K.For => Block.For, K.Do => Block.Do, K.While => Block.While, K.With => Block.With, K.Parallel => Block.Parallel,
        _ => null,
    };

    ScriptToken LastTokenOfLine()
    {
        int i = pos;
        while (!IsLineEnd(tokens[i + 1].Kind)) i++;
        return tokens[i];
    }

    ScriptNode ParseBlock(Block block)
    {
        var header = Current;
        int nesting = open.Count(b => b != Block.Procedure) + 1;
        if (nesting > limits.MaxBlockNesting)
            return SkipBlock(header, $"Blocks may be nested at most {limits.MaxBlockNesting} deep (CharacterScript.md §17).");
        if (block == Block.Parallel && parallelDepth + 1 > limits.MaxParallelNesting)
            return SkipBlock(header, $"Parallel blocks may be nested at most {limits.MaxParallelNesting} deep (CharacterScript.md §9.4).");
        open.Add(block);
        if (block == Block.Parallel) parallelDepth++;
        try
        {
            return block switch
            {
                Block.If => ParseIfBlock(),
                Block.Select => ParseSelect(),
                Block.For => ParseFor(),
                Block.Do => ParseDo(),
                Block.While => ParseWhile(),
                Block.With => ParseWith(),
                _ => ParseParallel(),
            };
        }
        finally
        {
            open.RemoveAt(open.Count - 1);
            if (block == Block.Parallel) parallelDepth--;
        }
    }

    /// <summary>Reports <c>nesting-too-deep</c> and keeps the whole block (up to its matching end) as one invalid statement without
    /// parsing it, so that hostile nesting cannot exhaust the parser's stack.</summary>
    InvalidStatement SkipBlock(ScriptToken header, string message)
    {
        Report(NestingTooDeep, header, message);
        var e = new List<ScriptSyntaxElement>();
        int depth = 0;
        while (!Is(K.EndOfFile))
        {
            if (BlockStart() is not null) depth++;
            else if ((Is(K.End) && PeekToken(1).Kind is K.If or K.Select or K.With or K.Parallel) || Is(K.Next) || Is(K.Loop) || Is(K.Wend)) depth--;
            else if (IsCloserLine() is Block.Procedure or Block.Type) break;
            SkipRestOfLine(e);
            if (Is(K.NewLine)) e.Add(Take());
            if (depth <= 0) break;
        }
        return new InvalidStatement([.. e]);
    }

    /// <summary>Parses a block header part; on error the rest of the line is kept and the block becomes invalid.</summary>
    bool Header(List<ScriptSyntaxElement> e, Action action)
    {
        int count = e.Count, start = pos;
        try { action(); EndLine(e); return true; }
        catch (SyntaxError)
        {
            e.RemoveRange(count, e.Count - count);
            pos = start;
            SkipRestOfLine(e);
            if (Is(K.NewLine)) e.Add(Take());
            return false;
        }
    }

    /// <summary>Consumes the end of a block (<paramref name="first"/> [<paramref name="second"/>]); reports <c>block-mismatch</c> when
    /// another line stands there.</summary>
    bool Close(List<ScriptSyntaxElement> e, K first, K? second, string text)
    {
        if (Is(first) && (second is null || PeekToken(1).Kind == second))
        {
            e.Add(Take());
            if (second is not null) e.Add(Take());
            return true;
        }
        Report(BlockMismatch, Current, $"'{text}' expected.");
        if (IsBlockEndLine())
        {
            // decision I.1: the wrong block end closes the innermost block (which becomes invalid)
            SkipRestOfLine(e);
            if (Is(K.NewLine)) e.Add(Take());
        }
        return false;
    }

    /// <summary>True on a line that ends a block statement: <c>End If|Select|With|Parallel</c>, <c>Next</c>, <c>Loop</c>, <c>Wend</c>.</summary>
    bool IsBlockEndLine() => Current.Kind is K.Next or K.Loop or K.Wend
        || (Current.Kind == K.End && PeekToken(1).Kind is K.If or K.Select or K.With or K.Parallel);

    ScriptNode ParseIfBlock()
    {
        var e = new List<ScriptSyntaxElement>();
        ScriptExpression? condition = null;
        bool ok = Header(e, () => { e.Add(Take()); condition = ParseTopExpression(); e.Add(condition); Expect(e, K.Then, "'Then'"); });
        var body = ParseBody(e);
        var elseIfs = new List<ElseIfClause>();
        ElseClause? elseClause = null;
        while (Is(K.ElseIf) && elseClause is null)
        {
            var ce = new List<ScriptSyntaxElement>();
            ScriptExpression? c = null;
            bool cok = Header(ce, () => { ce.Add(Take()); c = ParseTopExpression(); ce.Add(c); Expect(ce, K.Then, "'Then'"); });
            var cbody = ParseBody(ce);
            if (cok) { var clause = new ElseIfClause([.. ce], c!, cbody); elseIfs.Add(clause); e.Add(clause); }
            else { ok = false; e.Add(new InvalidStatement([.. ce])); }
        }
        if (Is(K.Else))
        {
            var ce = new List<ScriptSyntaxElement>();
            bool cok = Header(ce, () => ce.Add(Take()));
            var cbody = ParseBody(ce);
            if (cok) { elseClause = new ElseClause([.. ce], cbody); e.Add(elseClause); }
            else { ok = false; e.Add(new InvalidStatement([.. ce])); }
            if (Is(K.ElseIf) || Is(K.Else)) { Report(BlockMismatch, Current, "'End If' expected: Else must be the last clause."); ok = false; }
        }
        if (Close(e, K.End, K.If, "End If")) ok &= Header(e, () => { });
        return ok ? new IfBlock([.. e], condition!, body, elseIfs, elseClause) : new InvalidStatement([.. e]);
    }

    ScriptNode ParseSelect()
    {
        var e = new List<ScriptSyntaxElement>();
        ScriptExpression? selector = null;
        bool ok = Header(e, () => { e.Add(Take()); Expect(e, K.Case, "'Case'"); selector = ParseTopExpression(); e.Add(selector); });
        var cases = new List<CaseClause>();
        CaseElseClause? elseClause = null;
        if (!Is(K.Case) && !(Is(K.End) && PeekToken(1).Kind == K.Select) && !Is(K.EndOfFile))
        {
            Report(UnexpectedToken, Current, "'Case' expected: nothing may stand between Select Case and the first Case (CharacterScript.md §15.3).");
            ok = false;
            var junk = new List<ScriptSyntaxElement>();
            var items = new List<ScriptNode>();
            while (!Is(K.Case) && !Is(K.EndOfFile) && !(IsCloserLine() is { } c && open.Contains(c))) ParseBodyLine(junk, items);
            e.Add(new InvalidStatement([.. junk]));
        }
        while (Is(K.Case))
        {
            var ce = new List<ScriptSyntaxElement>();
            bool isElse = PeekToken(1).Kind == K.Else;
            var caseItems = new List<ScriptNode>();
            bool cok = Header(ce, () =>
            {
                ce.Add(Take());
                if (isElse) { ce.Add(Take()); return; }
                while (true)
                {
                    var item = ParseCaseItem(); caseItems.Add(item); ce.Add(item);
                    if (!Is(K.Comma)) break;
                    ce.Add(Take());
                }
            });
            var body = ParseBody(ce);
            if (!cok) { ok = false; e.Add(new InvalidStatement([.. ce])); }
            else if (elseClause is not null) { ok = false; Report(BlockMismatch, ce[0].FirstToken!, "'End Select' expected: Case Else must be the last clause."); e.Add(new InvalidStatement([.. ce])); }
            else if (isElse) { elseClause = new CaseElseClause([.. ce], body); e.Add(elseClause); }
            else { var clause = new CaseClause([.. ce], caseItems, body); cases.Add(clause); e.Add(clause); }
        }
        if (Close(e, K.End, K.Select, "End Select")) ok &= Header(e, () => { });
        return ok ? new SelectBlock([.. e], selector!, cases, elseClause) : new InvalidStatement([.. e]);
    }

    ScriptNode ParseCaseItem()
    {
        var e = new List<ScriptSyntaxElement>();
        if (Is(K.Is))
        {
            e.Add(Take());
            if (Current.Kind is not (K.Equals or K.NotEquals or K.Less or K.Greater or K.LessOrEqual or K.GreaterOrEqual))
                throw Unexpected("A comparison operator (= <> < > <= >=)");
            var op = Take(); e.Add(op);
            var value = ParseTopExpression(); e.Add(value);
            return new CaseIsItem([.. e], op, value);
        }
        var first = ParseTopExpression(); e.Add(first);
        if (!Is(K.To)) return new CaseValueItem([.. e], first);
        e.Add(Take());
        var upper = ParseTopExpression(); e.Add(upper);
        return new CaseRangeItem([.. e], first, upper);
    }

    ScriptNode ParseFor()
    {
        var e = new List<ScriptSyntaxElement>();
        ScriptToken? variable = null;
        ScriptExpression? start = null, end = null, step = null;
        bool ok = Header(e, () =>
        {
            e.Add(Take());
            if (Is(K.Each)) throw Fail(NotSupported, Current, Keywords.Unsupported(K.Each)!);
            variable = ExpectName(e, "A loop variable");
            Expect(e, K.Equals, "'='");
            start = ParseTopExpression(); e.Add(start);
            Expect(e, K.To, "'To'");
            end = ParseTopExpression(); e.Add(end);
            if (Is(K.Step)) { e.Add(Take()); step = ParseTopExpression(); e.Add(step); }
        });
        var body = ParseBody(e);
        ScriptToken? next = null;
        if (Close(e, K.Next, null, "Next"))
        {
            ok &= Header(e, () =>
            {
                if (Is(K.Identifier))
                {
                    next = Take(); e.Add(next);
                    if (variable is not null && !next.Text.Equals(variable.Text, StringComparison.OrdinalIgnoreCase))
                        throw Fail(BlockMismatch, next, $"'Next {variable.Text}' expected: Next names the variable of the innermost For.");
                }
            });
        }
        return ok ? new ForBlock([.. e], variable!, start!, end!, step, body, next) : new InvalidStatement([.. e]);
    }

    LoopCondition? ParseLoopCondition()
    {
        if (!Is(K.While) && !Is(K.Until)) return null;
        var e = new List<ScriptSyntaxElement>();
        var keyword = Take(); e.Add(keyword);
        var condition = ParseTopExpression(); e.Add(condition);
        return new LoopCondition([.. e], keyword.Kind == K.Until, condition);
    }

    ScriptNode ParseDo()
    {
        var e = new List<ScriptSyntaxElement>();
        LoopCondition? doCondition = null, loopCondition = null;
        bool ok = Header(e, () => { e.Add(Take()); doCondition = ParseLoopCondition(); if (doCondition is not null) e.Add(doCondition); });
        var body = ParseBody(e);
        if (Close(e, K.Loop, null, "Loop"))
        {
            ok &= Header(e, () =>
            {
                if ((Is(K.While) || Is(K.Until)) && doCondition is not null)
                    throw Fail(UnexpectedToken, Current, "A Do loop has a condition at one end at most (CharacterScript.md §7.2).");
                loopCondition = ParseLoopCondition(); if (loopCondition is not null) e.Add(loopCondition);
            });
        }
        return ok ? new DoBlock([.. e], doCondition, body, loopCondition) : new InvalidStatement([.. e]);
    }

    ScriptNode ParseWhile()
    {
        var e = new List<ScriptSyntaxElement>();
        ScriptExpression? condition = null;
        bool ok = Header(e, () => { e.Add(Take()); condition = ParseTopExpression(); e.Add(condition); });
        var body = ParseBody(e);
        if (Close(e, K.Wend, null, "Wend")) ok &= Header(e, () => { });
        return ok ? new WhileBlock([.. e], condition!, body) : new InvalidStatement([.. e]);
    }

    ScriptNode ParseWith()
    {
        var e = new List<ScriptSyntaxElement>();
        ScriptExpression? expression = null;
        bool ok = Header(e, () => { e.Add(Take()); expression = ParseTopExpression(); e.Add(expression); });
        var body = ParseBody(e);
        if (Close(e, K.End, K.With, "End With")) ok &= Header(e, () => { });
        return ok ? new WithBlock([.. e], expression!, body) : new InvalidStatement([.. e]);
    }

    ScriptNode ParseParallel()
    {
        var e = new List<ScriptSyntaxElement>();
        bool any = false;
        bool ok = Header(e, () => { e.Add(Take()); if (Is(K.Any)) { any = true; e.Add(Take()); } });
        var branches = new List<BranchClause>();
        if (!Is(K.Branch) && !Is(K.EndOfFile))
        {
            Report(UnexpectedToken, Current, "'Branch' expected: nothing may stand between Parallel and the first Branch (CharacterScript.md §9.4).");
            ok = false;
            var junk = new List<ScriptSyntaxElement>();
            var items = new List<ScriptNode>();
            while (!Is(K.Branch) && !Is(K.EndOfFile) && !(IsCloserLine() is { } c && open.Contains(c))) ParseBodyLine(junk, items);
            e.Add(new InvalidStatement([.. junk]));
        }
        while (Is(K.Branch))
        {
            var ce = new List<ScriptSyntaxElement>();
            bool cok = Header(ce, () => ce.Add(Take()));
            var body = ParseBody(ce);
            if (cok) { var branch = new BranchClause([.. ce], body); branches.Add(branch); e.Add(branch); }
            else { ok = false; e.Add(new InvalidStatement([.. ce])); }
        }
        if (Is(K.End) && PeekToken(1).Kind == K.Parallel && branches.Count < 2 && ok)
        {
            Report(UnexpectedToken, Current, "A Parallel block needs at least two Branch sections (CharacterScript.md §9.4).");
            ok = false;
        }
        if (Close(e, K.End, K.Parallel, "End Parallel")) ok &= Header(e, () => { });
        return ok ? new ParallelBlock([.. e], any, branches) : new InvalidStatement([.. e]);
    }

    // ───────────────────────────── statements ─────────────────────────────

    /// <summary><c>statement-list</c>: simple statements separated by <c>:</c>, possibly ending in a single-line <c>If</c>. A trailing
    /// <c>:</c> (for example before a <c>Rem</c> comment) is allowed.</summary>
    void ParseStatementList(List<ScriptSyntaxElement> e, List<ScriptNode> items)
    {
        while (true)
        {
            var statement = Is(K.If) ? ParseSingleLineIf() : ParseSimpleStatement();
            e.Add(statement); items.Add(statement);
            if (statement is SingleLineIfStatement) return;
            if (!Is(K.Colon)) return;
            e.Add(Take());
            if (IsLineEnd(Current.Kind)) return;
        }
    }

    SingleLineIfStatement ParseSingleLineIf()
    {
        if (singleLineIf) throw Fail(NestedSingleLineIf, Current, "A single-line If cannot contain another If; use a block If (CharacterScript.md §15.5).");
        var e = new List<ScriptSyntaxElement> { Take() };
        var condition = ParseTopExpression(); e.Add(condition);
        Expect(e, K.Then, "'Then'");
        singleLineIf = true;
        try
        {
            var thenStatements = ParseInlineList(e);
            List<ScriptStatement>? elseStatements = null;
            if (Is(K.Else)) { e.Add(Take()); elseStatements = ParseInlineList(e); }
            if (!IsLineEnd(Current.Kind)) throw Unexpected("The end of the line");
            return new SingleLineIfStatement([.. e], condition, thenStatements, elseStatements);
        }
        finally { singleLineIf = false; }
    }

    List<ScriptStatement> ParseInlineList(List<ScriptSyntaxElement> e)
    {
        var list = new List<ScriptStatement>();
        while (true)
        {
            if (Is(K.If)) throw Fail(NestedSingleLineIf, Current, "A single-line If cannot contain another If; use a block If (CharacterScript.md §15.5).");
            var s = ParseSimpleStatement(); list.Add(s); e.Add(s);
            if (!Is(K.Colon)) return list;
            e.Add(Take());
            if (IsLineEnd(Current.Kind)) return list;
        }
    }

    ScriptStatement ParseSimpleStatement()
    {
        var t = Current;
        switch (t.Kind)
        {
            case K.Dim: return ParseDim(moduleLevel: false);
            case K.Static: { var e = new List<ScriptSyntaxElement> { Take() }; var v = ParseVariableList(e); return new StaticStatement([.. e], v); }
            case K.Const: return ParseConst(moduleLevel: false);
            case K.ReDim: return ParseReDim();
            case K.Erase:
            {
                var e = new List<ScriptSyntaxElement> { Take() };
                var targets = new List<ScriptExpression>();
                while (true) { var d = ParseTopDesignator(); targets.Add(d); e.Add(d); if (!Is(K.Comma)) break; e.Add(Take()); }
                return new EraseStatement([.. e], targets);
            }
            case K.Let:
            {
                var e = new List<ScriptSyntaxElement> { Take() };
                var target = ParseTopDesignator(); e.Add(target);
                Expect(e, K.Equals, "'='");
                var value = ParseTopExpression(); e.Add(value);
                return new AssignmentStatement([.. e], true, target, value);
            }
            case K.Set:
            {
                var e = new List<ScriptSyntaxElement> { Take() };
                var target = ParseTopDesignator(); e.Add(target);
                Expect(e, K.Equals, "'='");
                if (Is(K.New)) throw Fail(NotSupported, Current, Keywords.Unsupported(K.New)!);
                var value = ParseTopExpression(); e.Add(value);
                return new SetStatement([.. e], target, value);
            }
            case K.Call: return ParseCallKeyword();
            case K.Exit:
            {
                var e = new List<ScriptSyntaxElement> { Take() };
                if (Current.Kind is not (K.Do or K.For or K.Sub or K.Function)) throw Unexpected("Do, For, Sub or Function");
                var target = Take(); e.Add(target);
                return new ExitStatement([.. e], target);
            }
            case K.On: return ParseOnError();
            case K.Resume:
            {
                var e = new List<ScriptSyntaxElement> { Take() };
                if (Is(K.Next)) { e.Add(Take()); return new ResumeStatement([.. e], null); }
                if (Is(K.Identifier)) { var label = Take(); label.Class = ScriptTokenClass.Label; e.Add(label); return new ResumeStatement([.. e], label); }
                if (AtStatementEnd || (Is(K.IntegerLiteral) && Current.Text == "0"))
                    throw Fail(NotSupported, t, "Resume without Next or a label (retrying the failed statement) is deferred; use Resume Next or Resume label (CharacterScript.md §12.2).");
                throw Unexpected("Next or a label");
            }
            case K.RaiseEvent:
            {
                var e = new List<ScriptSyntaxElement> { Take() };
                var name = Expect(e, K.Identifier, "An event name");
                IReadOnlyList<ArgumentNode> args = [];
                if (Is(K.OpenParen)) { e.Add(Take()); args = Is(K.CloseParen) ? [] : ParseArgumentList(e, nested: false); Expect(e, K.CloseParen, "')'"); }
                return new RaiseEventStatement([.. e], name, args);
            }
            case K.Sleep:
            {
                var e = new List<ScriptSyntaxElement> { Take() };
                var duration = ParseTopExpression(); e.Add(duration);
                return new SleepStatement([.. e], duration);
            }
            case K.Wait: return ParseWaitFor();
            case K.Unload:
            {
                var e = new List<ScriptSyntaxElement> { Take() };
                var target = ParseTopExpression(); e.Add(target);
                return new UnloadStatement([.. e], target);
            }
            case K.DoEvents: return new DoEventsStatement([Take()]);
            case K.End:
            {
                if (PeekToken(1).Kind is K.If or K.Select or K.Sub or K.Function or K.With or K.Type or K.Parallel)
                    throw Fail(BlockMismatch, t, $"'End {PeekToken(1).Text}' must stand on its own line after the block it ends.");
                return new EndStatement([Take()]);
            }
            case K.Identifier or K.Dot or K.StringFunctionName or K.String: return ParseCallOrAssignment();
            case K.If or K.Select or K.For or K.Do or K.While or K.With or K.Parallel:
                throw Fail(UnexpectedToken, t, "A block statement must start its own line (CharacterScript.md §15.3).");
            default:
                if (IsCloserLine() is not null) throw Fail(BlockMismatch, t, $"'{t.Text}' must stand on its own line.");
                throw Unexpected("A statement");
        }
    }

    ReDimStatement ParseReDim()
    {
        var e = new List<ScriptSyntaxElement> { Take() };
        bool preserve = false;
        if (Is(K.Preserve)) { preserve = true; e.Add(Take()); }
        var items = new List<ReDimItem>();
        while (true)
        {
            var ie = new List<ScriptSyntaxElement>();
            BeginExpression();
            ScriptExpression target = Is(K.Dot) ? Member(ie, null) : Name(ie);
            while (Is(K.Dot)) { var me = new List<ScriptSyntaxElement> { target }; target = Member(me, target); }
            ie.Clear(); ie.Add(target);
            Expect(ie, K.OpenParen, "'(' and the new bounds");
            var bounds = ParseDimList(ie);
            Expect(ie, K.CloseParen, "')'");
            var type = ParseAsType(ie, allowMissing: true);
            var item = new ReDimItem([.. ie], target, bounds, type);
            items.Add(item); e.Add(item);
            if (!Is(K.Comma)) break;
            e.Add(Take());
        }
        return new ReDimStatement([.. e], preserve, items);
    }

    OnErrorStatement ParseOnError()
    {
        var e = new List<ScriptSyntaxElement> { Take() };
        Expect(e, K.Error, "'Error'");
        if (Is(K.GoTo))
        {
            e.Add(Take());
            if (Is(K.IntegerLiteral) && Current.Value is { } v && v.IsInteger && v.IntegerValue == 0 && Current.Text.All(char.IsAsciiDigit))
            { e.Add(Take()); return new OnErrorStatement([.. e], OnErrorMode.Disable, null); }
            if (Is(K.Identifier)) { var label = Take(); label.Class = ScriptTokenClass.Label; e.Add(label); return new OnErrorStatement([.. e], OnErrorMode.GoTo, label); }
            throw Unexpected("A label or 0");
        }
        if (Is(K.Resume))
        {
            e.Add(Take());
            Expect(e, K.Next, "'Next'");
            return new OnErrorStatement([.. e], OnErrorMode.ResumeNext, null);
        }
        throw Unexpected("GoTo or Resume Next");
    }

    WaitForStatement ParseWaitFor()
    {
        var e = new List<ScriptSyntaxElement> { Take() };
        Expect(e, K.For, "'For' (Wait at the start of a statement is Wait For; the character method is written Owl.Wait)");
        var source = Expect(e, K.Identifier, "A WithEvents variable");
        Expect(e, K.Dot, "'.'");
        if (Current.Kind != K.Identifier && !Current.IsKeyword) throw Unexpected("An event name");
        var eventName = Take(); eventName.Class = ScriptTokenClass.Member; e.Add(eventName);
        var captures = new List<ScriptToken>();
        if (Is(K.OpenParen))
        {
            e.Add(Take());
            while (true)
            {
                captures.Add(ExpectName(e, "A variable that receives an event argument"));
                if (!Is(K.Comma)) break;
                e.Add(Take());
            }
            Expect(e, K.CloseParen, "')'");
        }
        return new WaitForStatement([.. e], source, eventName, captures);
    }

    CallStatement ParseCallKeyword()
    {
        var e = new List<ScriptSyntaxElement> { Take() };
        BeginExpression();
        var designator = ParseDesignator();
        if (!AtStatementEnd) throw Unexpected("The end of the statement (with Call, the arguments are written in parentheses: Call Name(a, b))");
        if (designator is InvocationExpression invocation)
        {
            var callee = invocation.Target;
            e.Add(callee);
            var args = invocation.Arguments;
            foreach (var element in invocation.Elements.Skip(1)) e.Add(element);
            return new CallStatement([.. e], true, callee, args);
        }
        e.Add(designator);
        return new CallStatement([.. e], true, designator, []);
    }

    /// <summary>§15.5 rules 1, 2 and 4: an assignment when the designator is followed by <c>=</c>; otherwise a call whose callee is the
    /// designator without its final parenthesized group, and whose arguments are the rest of the statement.</summary>
    ScriptStatement ParseCallOrAssignment()
    {
        int start = pos;
        BeginExpression();
        var designator = ParseDesignator();
        if (Is(K.Equals))
        {
            var e = new List<ScriptSyntaxElement> { designator, Take() };
            var value = ParseTopExpression(); e.Add(value);
            return new AssignmentStatement([.. e], false, designator, value);
        }
        if (AtStatementEnd)
        {
            if (designator is not InvocationExpression invocation) return new CallStatement([designator], false, designator, []);
            var callee = invocation.Target;
            if (invocation.Arguments.Count == 0)
            {
                var e0 = new List<ScriptSyntaxElement> { callee };
                e0.AddRange(invocation.Elements.Skip(1));
                return new CallStatement([.. e0], false, callee, []);
            }
            if (invocation.Arguments.Count > 1 || invocation.Arguments[0].Name is not null)
                throw Fail(CallParentheses, invocation.Elements[1].FirstToken!,
                    $"A call statement does not put its arguments in parentheses: write '{callee.ToFullString().Trim()} a, b' or 'Call {callee.ToFullString().Trim()}(a, b)' (CharacterScript.md §7.3).");
            // Name (x): one parenthesized argument (a temporary, §7.4)
            var open = (ScriptToken)invocation.Elements[1];
            var argument = invocation.Arguments[0];
            var close = (ScriptToken)invocation.Elements[^1];
            var inner = argument.Value;
            var paren = Track(new ParenthesizedExpression([open, inner, close], inner), inner);
            var arg = new ArgumentNode([paren], null, paren);
            return new CallStatement([callee, arg], false, callee, [arg]);
        }
        // more tokens follow: strip a final parenthesized group and read the arguments from its '('
        var calleeNode = designator;
        if (designator is InvocationExpression last)
        {
            calleeNode = last.Target;
            pos = tokens.IndexOf(((ScriptToken)last.Elements[1]), start);
        }
        var ce = new List<ScriptSyntaxElement> { calleeNode };
        var args = ParseArgumentList(ce, nested: false);
        if (!AtStatementEnd) throw Unexpected("',' or the end of the statement");
        return new CallStatement([.. ce], false, calleeNode, args);
    }

    /// <summary><c>arg-list</c>: positional arguments first, then named ones (§7.3). In a call statement (<paramref name="nested"/> false)
    /// every argument is a top-level expression for the expression limits.</summary>
    List<ArgumentNode> ParseArgumentList(List<ScriptSyntaxElement> e, bool nested)
    {
        var args = new List<ArgumentNode>();
        bool namedSeen = false;
        while (true)
        {
            var ae = new List<ScriptSyntaxElement>();
            ScriptToken? name = null;
            if (Is(K.Identifier) && PeekToken(1).Kind == K.ColonEquals) { name = Take(); ae.Add(name); ae.Add(Take()); namedSeen = true; }
            else if (namedSeen) throw Fail(UnexpectedToken, Current, "Positional arguments must come before named arguments (CharacterScript.md §7.3).");
            var value = nested ? ParseExpression() : ParseTopExpression();
            ae.Add(value);
            var arg = new ArgumentNode([.. ae], name, value);
            args.Add(arg); e.Add(arg);
            if (!Is(K.Comma)) break;
            e.Add(Take());
        }
        return args;
    }

    // ───────────────────────────── expressions ─────────────────────────────

    void BeginExpression() { expressionStart = Current; expressionRecursion = 0; }

    ScriptExpression ParseTopExpression() { BeginExpression(); return ParseExpression(); }
    ScriptExpression ParseTopDesignator() { BeginExpression(); return ParseDesignator(); }

    /// <summary>Records the size of a new expression node and enforces the limits of §17 (depth 32, 256 nodes per top-level
    /// expression): <paramref name="children"/> are its direct sub-expressions.</summary>
    T Track<T>(T node, params ScriptExpression?[] children) where T : ScriptExpression
    {
        int depth = 0, count = 1;
        foreach (var c in children) if (c is not null) { depth = Math.Max(depth, c.TreeDepth); count += c.TreeNodes; }
        node.TreeDepth = depth + 1; node.TreeNodes = count;
        if (node.TreeDepth > limits.MaxExpressionDepth || node.TreeNodes > limits.MaxExpressionNodes) throw TooComplex();
        return node;
    }

    SyntaxError TooComplex() => Fail(ExpressionTooComplex, expressionStart ?? Current,
        $"An expression may have at most depth {limits.MaxExpressionDepth} and {limits.MaxExpressionNodes} nodes (CharacterScript.md §17).");

    void Enter() { if (++expressionRecursion > limits.MaxExpressionDepth) throw TooComplex(); }
    void Leave() => expressionRecursion--;

    ScriptExpression ParseExpression() => Binary(ParseEqv, K.Imp);
    ScriptExpression ParseEqv() => Binary(ParseXor, K.Eqv);
    ScriptExpression ParseXor() => Binary(ParseOr, K.Xor);
    ScriptExpression ParseOr() => Binary(ParseAnd, K.Or);
    ScriptExpression ParseAnd() => Binary(ParseNot, K.And);

    ScriptExpression Binary(Func<ScriptExpression> operand, params K[] operators)
    {
        var left = operand();
        while (Array.IndexOf(operators, Current.Kind) >= 0)
        {
            var op = Take();
            var right = operand();
            left = Track(new BinaryExpression([left, op, right], left, op, right), left, right);
        }
        return left;
    }

    ScriptExpression ParseNot()
    {
        if (!Is(K.Not)) return ParseComparison();
        Enter();
        var op = Take();
        var operand = ParseNot();
        Leave();
        return Track(new UnaryExpression([op, operand], op, operand), operand);
    }

    ScriptExpression ParseComparison()
    {
        if (Is(K.Like)) throw Fail(NotSupported, Current, Keywords.Unsupported(K.Like)!);
        var left = ParseConcatenation();
        while (Current.Kind is K.Equals or K.NotEquals or K.Less or K.Greater or K.LessOrEqual or K.GreaterOrEqual or K.Is or K.Like)
        {
            if (Is(K.Like)) throw Fail(NotSupported, Current, Keywords.Unsupported(K.Like)!);
            var op = Take();
            var right = ParseConcatenation();
            left = Track(new BinaryExpression([left, op, right], left, op, right), left, right);
        }
        return left;
    }

    ScriptExpression ParseConcatenation() => Binary(ParseAdditive, K.Ampersand);
    ScriptExpression ParseAdditive() => Binary(ParseModulo, K.Plus, K.Minus);
    ScriptExpression ParseModulo() => Binary(ParseIntegerDivision, K.Mod);
    ScriptExpression ParseIntegerDivision() => Binary(ParseMultiplicative, K.Backslash);
    ScriptExpression ParseMultiplicative() => Binary(ParseNegation, K.Asterisk, K.Slash);

    ScriptExpression ParseNegation()
    {
        if (!Is(K.Minus)) return ParsePower();
        Enter();
        var op = Take();
        var operand = ParseNegation();
        Leave();
        return Track(new UnaryExpression([op, operand], op, operand), operand);
    }

    ScriptExpression ParsePower()
    {
        var left = ParsePrimary();
        while (Is(K.Caret))
        {
            var op = Take();
            var right = ParsePowerOperand();
            left = Track(new BinaryExpression([left, op, right], left, op, right), left, right);
        }
        return left;
    }

    ScriptExpression ParsePowerOperand()
    {
        if (!Is(K.Minus)) return ParsePrimary();
        Enter();
        var op = Take();
        var operand = ParsePowerOperand();
        Leave();
        return Track(new UnaryExpression([op, operand], op, operand), operand);
    }

    ScriptExpression ParsePrimary()
    {
        var t = Current;
        switch (t.Kind)
        {
            case K.IntegerLiteral or K.FloatLiteral:
                if (t.Value is null) throw new SyntaxError();   // invalid-number already reported by the lexer
                return Track(new LiteralExpression([Take()], t));
            case K.StringLiteral or K.True or K.False or K.Nothing:
                return Track(new LiteralExpression([Take()], t));
            case K.OpenParen:
            {
                Enter();
                var open = Take();
                var inner = ParseExpression();
                var e = new List<ScriptSyntaxElement> { open, inner };
                Expect(e, K.CloseParen, "')'");
                Leave();
                return Track(new ParenthesizedExpression([.. e], inner), inner);
            }
            case K.Identifier or K.StringFunctionName or K.String or K.Dot:
                return ParseDesignator();
            default:
                throw Unexpected("An expression");
        }
    }

    NameExpression Name(List<ScriptSyntaxElement> e)
    {
        var t = Current;
        if (t.Kind is not (K.Identifier or K.StringFunctionName or K.String))
        {
            if (t.IsKeyword && Keywords.Unsupported(t.Kind) is { } alternative) throw Fail(NotSupported, t, alternative);
            throw Unexpected("A name");
        }
        if (t.Kind == K.String && PeekToken(1).Kind != K.OpenParen) throw Unexpected("A name");
        e.Add(Take());
        return Track(new NameExpression([.. e], t));
    }

    MemberAccessExpression Member(List<ScriptSyntaxElement> e, ScriptExpression? target)
    {
        e.Add(Take());
        var m = Current;
        if (m.Kind != K.Identifier && !m.IsKeyword) throw Unexpected("A member name");
        m.Class = ScriptTokenClass.Member;
        e.Add(Take());
        return Track(new MemberAccessExpression([.. e], target, m), target);
    }

    /// <summary><c>designator</c> of §15.4: a name, string-function name or (inside <c>With</c>) <c>.member</c>, followed by member
    /// accesses and parenthesized argument groups. <c>Rnd</c> with arguments is <c>not-supported</c> (§11.5).</summary>
    ScriptExpression ParseDesignator()
    {
        ScriptExpression node = Is(K.Dot) ? Member([], null) : Name([]);
        while (true)
        {
            if (Is(K.Dot)) node = Member([node], node);
            else if (Is(K.OpenParen))
            {
                Enter();
                var e = new List<ScriptSyntaxElement> { node, Take() };
                var args = Is(K.CloseParen) ? [] : ParseArgumentList(e, nested: true);
                Expect(e, K.CloseParen, "')'");
                Leave();
                if (node is NameExpression { Name.Kind: K.Identifier } n && n.Name.Text.Equals("Rnd", StringComparison.OrdinalIgnoreCase) && args.Count > 0)
                    throw Fail(NotSupported, n.Name, "Rnd(n) is deferred; use Randomize seed to restart a sequence (CharacterScript.md §11.5).");
                var children = new ScriptExpression?[args.Count + 1];
                children[0] = node;
                for (int i = 0; i < args.Count; i++) children[i + 1] = args[i].Value;
                node = Track(new InvocationExpression([.. e], node, args), children);
            }
            else return node;
        }
    }
}
