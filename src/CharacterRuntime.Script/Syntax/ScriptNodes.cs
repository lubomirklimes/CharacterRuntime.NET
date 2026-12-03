using System.Text;

namespace CharacterRuntime.Script.Syntax;

/// <summary>Node kinds of the concrete tree, one per production of CharacterScript.md §15 (§16.1). The names are the <c>kind</c> values
/// of the canonical form.</summary>
public enum ScriptSyntaxKind
{
    Script, VersionDirective, OptionExplicitStatement, ConstStatement, Constant, DimStatement, StaticStatement, Variable, ArrayBound,
    EventDeclaration, TypeDeclaration, Field, SubProcedure, FunctionProcedure, Parameter, ReDimStatement, ReDimItem, EraseStatement,
    AssignmentStatement, SetStatement, CallStatement, Argument, ExitStatement, OnErrorStatement, ResumeStatement, RaiseEventStatement,
    SleepStatement, WaitForStatement, UnloadStatement, DoEventsStatement, EndStatement, Label, SingleLineIf, IfBlock, ElseIfClause,
    ElseClause, SelectBlock, CaseClause, CaseElseClause, CaseValue, CaseRange, CaseIs, ForBlock, DoBlock, LoopCondition, WhileBlock,
    WithBlock, ParallelBlock, BranchClause, LiteralExpression, NameExpression, MemberAccess, InvocationExpression, UnaryExpression,
    BinaryExpression, ParenthesizedExpression, InvalidStatement,
}

/// <summary>
/// A node of the concrete syntax tree (CharacterScript.md §16.1). <see cref="Elements"/> holds every token and child node in source order,
/// so the tree reproduces the source exactly; the typed properties of each node kind give the parts. <see cref="StatementId"/> is the
/// statement id (pre-order index, §16.1) for statement and clause nodes inside procedures, otherwise −1.
/// </summary>
public abstract class ScriptNode : ScriptSyntaxElement
{
    readonly ScriptSyntaxElement[] elements;

    private protected ScriptNode(ScriptSyntaxElement[] elements)
    {
        this.elements = elements;
        foreach (var e in elements) if (e is ScriptNode n) n.Parent = this;
    }

    public abstract ScriptSyntaxKind Kind { get; }
    public ScriptNode? Parent { get; private set; }
    /// <summary>Tokens and child nodes in source order.</summary>
    public IReadOnlyList<ScriptSyntaxElement> Elements => elements;
    public IEnumerable<ScriptNode> ChildNodes => elements.OfType<ScriptNode>();
    /// <summary>The statement id (§16.1), or −1 when the node is not a statement or clause inside a procedure.</summary>
    public int StatementId { get; internal set; } = -1;
    /// <summary>True for the kinds that receive statement ids inside procedures: statements, block statements and the clauses
    /// <c>ElseIf</c>, <c>Else</c>, <c>Case</c>, <c>Case Else</c> and <c>Branch</c>.</summary>
    public virtual bool IsStatement => false;

    internal override ScriptToken? FirstToken { get { foreach (var e in elements) if (e.FirstToken is { } t) return t; return null; } }
    internal override ScriptToken? LastToken { get { for (int i = elements.Length - 1; i >= 0; i--) if (elements[i].LastToken is { } t) return t; return null; } }

    public override SourceSpan Span
    {
        get
        {
            var first = FirstToken!; var last = SignificantLast();
            return first.Source.Span(first.Offset, Math.Max(first.Offset, last.Offset + last.Text.Length));
        }
    }
    public override SourceSpan FullSpan
    {
        get { var first = FirstToken!; var last = LastToken!; return first.Source.Span(first.FullSpan.Start, last.Offset + last.Text.Length); }
    }
    /// <summary>The last token that is not a line end (spans of statements and blocks end before their final line end).</summary>
    ScriptToken SignificantLast()
    {
        ScriptToken? candidate = null;
        foreach (var t in Tokens()) if (t.Kind is not (ScriptTokenKind.NewLine or ScriptTokenKind.EndOfFile)) candidate = t;
        return candidate ?? FirstToken!;
    }

    /// <summary>All tokens of the subtree in source order.</summary>
    public IEnumerable<ScriptToken> Tokens()
    {
        foreach (var e in elements)
        {
            if (e is ScriptToken t) yield return t;
            else foreach (var inner in ((ScriptNode)e).Tokens()) yield return inner;
        }
    }

    /// <summary>All nodes of the subtree in pre-order (this node first).</summary>
    public IEnumerable<ScriptNode> DescendantsAndSelf()
    {
        yield return this;
        foreach (var e in elements) if (e is ScriptNode n) foreach (var d in n.DescendantsAndSelf()) yield return d;
    }

    public override void WriteTo(StringBuilder text) { foreach (var e in elements) e.WriteTo(text); }

    /// <summary>The members of the canonical form other than <c>kind</c>, <c>line</c>, <c>column</c> and <c>id</c> (see <see cref="ScriptCanonicalForm"/>).</summary>
    internal abstract void AddCanonical(SortedDictionary<string, object?> members);
}

/// <summary>Base of statement nodes (§15.3) and of the module-level declarations that share their productions.</summary>
public abstract class ScriptStatement : ScriptNode
{
    private protected ScriptStatement(ScriptSyntaxElement[] elements) : base(elements) { }
    public override bool IsStatement => true;
}

/// <summary>Base of expression nodes (§15.4).</summary>
public abstract class ScriptExpression : ScriptNode
{
    private protected ScriptExpression(ScriptSyntaxElement[] elements) : base(elements) { }
    /// <summary>Depth of the expression tree below and including this node (§17 expression limits).</summary>
    internal int TreeDepth { get; set; } = 1;
    /// <summary>Expression nodes of the subtree (§17 expression limits).</summary>
    internal int TreeNodes { get; set; } = 1;
}

static class Canon
{
    public static object? Node(ScriptNode? node) => node is null ? null : ScriptCanonicalForm.Of(node);
    public static List<object?> Nodes<T>(IEnumerable<T> nodes) where T : ScriptNode => [.. nodes.Select(n => (object?)ScriptCanonicalForm.Of(n))];
    public static string? Name(ScriptToken? token) => token?.CanonicalText;
    public static List<object?>? Bounds(IReadOnlyList<ArrayBound>? bounds) => bounds is null ? null : Nodes(bounds);
}

// ───────────────────────────────── module ─────────────────────────────────

/// <summary>The whole script (§15.2).</summary>
public sealed class ScriptRoot : ScriptNode
{
    internal ScriptRoot(ScriptSyntaxElement[] e, VersionDirective? version, IReadOnlyList<ScriptNode> members) : base(e) { Version = version; Members = members; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.Script;
    /// <summary>The version line; null only in a tree with a <c>missing-version</c> diagnostic.</summary>
    public VersionDirective? Version { get; }
    /// <summary>Module lines: declarations, procedures and (in a tree with errors) invalid statements.</summary>
    public IReadOnlyList<ScriptNode> Members { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["version"] = Canon.Node(Version); m["members"] = Canon.Nodes(Members); }
}

/// <summary><c>Version major.minor</c> (§3.1, decision B.4).</summary>
public sealed class VersionDirective : ScriptNode
{
    internal VersionDirective(ScriptSyntaxElement[] e, int major, int minor) : base(e) { Major = major; Minor = minor; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.VersionDirective;
    public int Major { get; }
    public int Minor { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["major"] = (long)Major; m["minor"] = (long)Minor; }
}

/// <summary><c>Option Explicit</c> (no effect: declarations are always required).</summary>
public sealed class OptionExplicitStatement : ScriptStatement
{
    internal OptionExplicitStatement(ScriptSyntaxElement[] e) : base(e) { }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.OptionExplicitStatement;
    public override bool IsStatement => false;
    internal override void AddCanonical(SortedDictionary<string, object?> m) { }
}

/// <summary><c>Const</c> with one or more items (module or procedure).</summary>
public sealed class ConstStatement : ScriptStatement
{
    internal ConstStatement(ScriptSyntaxElement[] e, IReadOnlyList<ConstantDeclarator> constants) : base(e) { Constants = constants; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.ConstStatement;
    public IReadOnlyList<ConstantDeclarator> Constants { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) => m["constants"] = Canon.Nodes(Constants);
}

/// <summary><c>Name [As Type] = expression</c> of a <c>Const</c>.</summary>
public sealed class ConstantDeclarator : ScriptNode
{
    internal ConstantDeclarator(ScriptSyntaxElement[] e, ScriptToken name, ScriptToken? type, ScriptExpression value) : base(e) { Name = name; TypeName = type; Value = value; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.Constant;
    public ScriptToken Name { get; }
    /// <summary>The type token, or null when <c>As</c> is missing (<c>missing-type</c>).</summary>
    public ScriptToken? TypeName { get; }
    public ScriptExpression Value { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["name"] = Name.Text; m["type"] = Canon.Name(TypeName); m["value"] = Canon.Node(Value); }
}

/// <summary><c>Dim [WithEvents] var, …</c> (module or procedure).</summary>
public sealed class DimStatement : ScriptStatement
{
    internal DimStatement(ScriptSyntaxElement[] e, bool withEvents, IReadOnlyList<VariableDeclarator> variables) : base(e) { WithEvents = withEvents; Variables = variables; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.DimStatement;
    public bool WithEvents { get; }
    public IReadOnlyList<VariableDeclarator> Variables { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["withEvents"] = WithEvents; m["variables"] = Canon.Nodes(Variables); }
}

/// <summary><c>Static var, …</c> (procedure).</summary>
public sealed class StaticStatement : ScriptStatement
{
    internal StaticStatement(ScriptSyntaxElement[] e, IReadOnlyList<VariableDeclarator> variables) : base(e) { Variables = variables; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.StaticStatement;
    public IReadOnlyList<VariableDeclarator> Variables { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) => m["variables"] = Canon.Nodes(Variables);
}

/// <summary><c>name[(bounds)] [As Type]</c>: <see cref="Bounds"/> is null for a scalar, empty for a dynamic array (<c>()</c>), else the
/// dimensions of a fixed-size array.</summary>
public sealed class VariableDeclarator : ScriptNode
{
    internal VariableDeclarator(ScriptSyntaxElement[] e, ScriptToken name, IReadOnlyList<ArrayBound>? bounds, ScriptToken? type) : base(e) { Name = name; Bounds = bounds; TypeName = type; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.Variable;
    public ScriptToken Name { get; }
    public IReadOnlyList<ArrayBound>? Bounds { get; }
    public ScriptToken? TypeName { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["name"] = Name.Text; m["bounds"] = Canon.Bounds(Bounds); m["type"] = Canon.Name(TypeName); }
}

/// <summary>One dimension <c>[lower To] upper</c>.</summary>
public sealed class ArrayBound : ScriptNode
{
    internal ArrayBound(ScriptSyntaxElement[] e, ScriptExpression? lower, ScriptExpression upper) : base(e) { Lower = lower; Upper = upper; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.ArrayBound;
    public ScriptExpression? Lower { get; }
    public ScriptExpression Upper { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["lower"] = Canon.Node(Lower); m["upper"] = Canon.Node(Upper); }
}

/// <summary><c>Event Name[(params)]</c> (§9.5).</summary>
public sealed class EventDeclaration : ScriptStatement
{
    internal EventDeclaration(ScriptSyntaxElement[] e, ScriptToken name, IReadOnlyList<ParameterDeclaration> parameters) : base(e) { Name = name; Parameters = parameters; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.EventDeclaration;
    public override bool IsStatement => false;
    public ScriptToken Name { get; }
    public IReadOnlyList<ParameterDeclaration> Parameters { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["name"] = Name.Text; m["parameters"] = Canon.Nodes(Parameters); }
}

/// <summary><c>[Private] Type Name … End Type</c> (§5.3).</summary>
public sealed class TypeDeclaration : ScriptStatement
{
    internal TypeDeclaration(ScriptSyntaxElement[] e, bool isPrivate, ScriptToken name, IReadOnlyList<FieldDeclarator> fields) : base(e) { IsPrivate = isPrivate; Name = name; Fields = fields; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.TypeDeclaration;
    public override bool IsStatement => false;
    public bool IsPrivate { get; }
    public ScriptToken Name { get; }
    public IReadOnlyList<FieldDeclarator> Fields { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["private"] = IsPrivate; m["name"] = Name.Text; m["fields"] = Canon.Nodes(Fields); }
}

/// <summary>A record field <c>name[(bounds)] [As Type]</c>.</summary>
public sealed class FieldDeclarator : ScriptNode
{
    internal FieldDeclarator(ScriptSyntaxElement[] e, ScriptToken name, IReadOnlyList<ArrayBound>? bounds, ScriptToken? type) : base(e) { Name = name; Bounds = bounds; TypeName = type; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.Field;
    public ScriptToken Name { get; }
    public IReadOnlyList<ArrayBound>? Bounds { get; }
    public ScriptToken? TypeName { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["name"] = Name.Text; m["bounds"] = Canon.Bounds(Bounds); m["type"] = Canon.Name(TypeName); }
}

/// <summary>Base of <c>Sub</c> and <c>Function</c> procedures (§7.3).</summary>
public abstract class ProcedureDeclaration : ScriptStatement
{
    private protected ProcedureDeclaration(ScriptSyntaxElement[] e, ScriptToken? access, ScriptToken name, IReadOnlyList<ParameterDeclaration> parameters, IReadOnlyList<ScriptNode> body) : base(e)
    { Access = access; Name = name; Parameters = parameters; Body = body; }
    public override bool IsStatement => false;
    /// <summary>The <c>Public</c> or <c>Private</c> keyword, or null.</summary>
    public ScriptToken? Access { get; }
    public bool IsPublic => Access?.Kind == ScriptTokenKind.Public;
    public ScriptToken Name { get; }
    public IReadOnlyList<ParameterDeclaration> Parameters { get; }
    /// <summary>Statements and labels.</summary>
    public IReadOnlyList<ScriptNode> Body { get; }
}

public sealed class SubProcedure : ProcedureDeclaration
{
    internal SubProcedure(ScriptSyntaxElement[] e, ScriptToken? access, ScriptToken name, IReadOnlyList<ParameterDeclaration> parameters, IReadOnlyList<ScriptNode> body) : base(e, access, name, parameters, body) { }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.SubProcedure;
    internal override void AddCanonical(SortedDictionary<string, object?> m)
    { m["access"] = Canon.Name(Access); m["name"] = Name.Text; m["parameters"] = Canon.Nodes(Parameters); m["body"] = Canon.Nodes(Body); }
}

public sealed class FunctionProcedure : ProcedureDeclaration
{
    internal FunctionProcedure(ScriptSyntaxElement[] e, ScriptToken? access, ScriptToken name, IReadOnlyList<ParameterDeclaration> parameters, ScriptToken? returnType, IReadOnlyList<ScriptNode> body) : base(e, access, name, parameters, body) { ReturnType = returnType; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.FunctionProcedure;
    public ScriptToken? ReturnType { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m)
    { m["access"] = Canon.Name(Access); m["name"] = Name.Text; m["parameters"] = Canon.Nodes(Parameters); m["returnType"] = Canon.Name(ReturnType); m["body"] = Canon.Nodes(Body); }
}

/// <summary><c>[Optional] [ByVal|ByRef] name[()] [As Type] [= default]</c>.</summary>
public sealed class ParameterDeclaration : ScriptNode
{
    internal ParameterDeclaration(ScriptSyntaxElement[] e, bool optional, ScriptToken? passing, ScriptToken name, bool isArray, ScriptToken? type, ScriptExpression? defaultValue) : base(e)
    { IsOptional = optional; Passing = passing; Name = name; IsArray = isArray; TypeName = type; Default = defaultValue; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.Parameter;
    public bool IsOptional { get; }
    /// <summary>The <c>ByVal</c> or <c>ByRef</c> keyword, or null (ByRef by default, §7.4).</summary>
    public ScriptToken? Passing { get; }
    public bool IsByVal => Passing?.Kind == ScriptTokenKind.ByVal;
    public ScriptToken Name { get; }
    public bool IsArray { get; }
    public ScriptToken? TypeName { get; }
    public ScriptExpression? Default { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m)
    { m["optional"] = IsOptional; m["passing"] = Canon.Name(Passing); m["name"] = Name.Text; m["array"] = IsArray; m["type"] = Canon.Name(TypeName); m["default"] = Canon.Node(Default); }
}

// ───────────────────────────────── statements ─────────────────────────────────

/// <summary><c>ReDim [Preserve] item, …</c>.</summary>
public sealed class ReDimStatement : ScriptStatement
{
    internal ReDimStatement(ScriptSyntaxElement[] e, bool preserve, IReadOnlyList<ReDimItem> items) : base(e) { Preserve = preserve; Items = items; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.ReDimStatement;
    public bool Preserve { get; }
    public IReadOnlyList<ReDimItem> Items { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["preserve"] = Preserve; m["items"] = Canon.Nodes(Items); }
}

/// <summary><c>target(bounds) [As Type]</c> of a <c>ReDim</c>.</summary>
public sealed class ReDimItem : ScriptNode
{
    internal ReDimItem(ScriptSyntaxElement[] e, ScriptExpression target, IReadOnlyList<ArrayBound> bounds, ScriptToken? type) : base(e) { Target = target; Bounds = bounds; TypeName = type; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.ReDimItem;
    public ScriptExpression Target { get; }
    public IReadOnlyList<ArrayBound> Bounds { get; }
    public ScriptToken? TypeName { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["target"] = Canon.Node(Target); m["bounds"] = Canon.Nodes(Bounds); m["type"] = Canon.Name(TypeName); }
}

public sealed class EraseStatement : ScriptStatement
{
    internal EraseStatement(ScriptSyntaxElement[] e, IReadOnlyList<ScriptExpression> targets) : base(e) { Targets = targets; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.EraseStatement;
    public IReadOnlyList<ScriptExpression> Targets { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) => m["targets"] = Canon.Nodes(Targets);
}

/// <summary><c>[Let] target = value</c>.</summary>
public sealed class AssignmentStatement : ScriptStatement
{
    internal AssignmentStatement(ScriptSyntaxElement[] e, bool hasLet, ScriptExpression target, ScriptExpression value) : base(e) { HasLet = hasLet; Target = target; Value = value; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.AssignmentStatement;
    public bool HasLet { get; }
    public ScriptExpression Target { get; }
    public ScriptExpression Value { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["let"] = HasLet; m["target"] = Canon.Node(Target); m["value"] = Canon.Node(Value); }
}

/// <summary><c>Set target = value</c>.</summary>
public sealed class SetStatement : ScriptStatement
{
    internal SetStatement(ScriptSyntaxElement[] e, ScriptExpression target, ScriptExpression value) : base(e) { Target = target; Value = value; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.SetStatement;
    public ScriptExpression Target { get; }
    public ScriptExpression Value { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["target"] = Canon.Node(Target); m["value"] = Canon.Node(Value); }
}

/// <summary>A call statement (§7.3, §15.5 rules 2 and 4): <c>Name args</c> or <c>Call Name(args)</c>. An argument written as a
/// parenthesized expression is a <see cref="ParenthesizedExpression"/> (it passes a temporary, §7.4).</summary>
public sealed class CallStatement : ScriptStatement
{
    internal CallStatement(ScriptSyntaxElement[] e, bool hasCall, ScriptExpression callee, IReadOnlyList<ArgumentNode> arguments) : base(e) { HasCall = hasCall; Callee = callee; Arguments = arguments; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.CallStatement;
    public bool HasCall { get; }
    public ScriptExpression Callee { get; }
    public IReadOnlyList<ArgumentNode> Arguments { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["call"] = HasCall; m["callee"] = Canon.Node(Callee); m["arguments"] = Canon.Nodes(Arguments); }
}

/// <summary><c>[Name :=] value</c>.</summary>
public sealed class ArgumentNode : ScriptNode
{
    internal ArgumentNode(ScriptSyntaxElement[] e, ScriptToken? name, ScriptExpression value) : base(e) { Name = name; Value = value; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.Argument;
    public ScriptToken? Name { get; }
    public ScriptExpression Value { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["name"] = Name?.Text; m["value"] = Canon.Node(Value); }
}

/// <summary><c>Exit Do|For|Sub|Function</c>.</summary>
public sealed class ExitStatement : ScriptStatement
{
    internal ExitStatement(ScriptSyntaxElement[] e, ScriptToken target) : base(e) { Target = target; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.ExitStatement;
    public ScriptToken Target { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) => m["target"] = Target.CanonicalText;
}

/// <summary>The forms of <c>On Error</c> (§12.2).</summary>
public enum OnErrorMode { GoTo, Disable, ResumeNext }

public sealed class OnErrorStatement : ScriptStatement
{
    internal OnErrorStatement(ScriptSyntaxElement[] e, OnErrorMode mode, ScriptToken? label) : base(e) { Mode = mode; Label = label; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.OnErrorStatement;
    public OnErrorMode Mode { get; }
    public ScriptToken? Label { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["mode"] = Mode.ToString(); m["label"] = Label?.Text; }
}

/// <summary><c>Resume Next</c> (<see cref="Label"/> null) or <c>Resume label</c>.</summary>
public sealed class ResumeStatement : ScriptStatement
{
    internal ResumeStatement(ScriptSyntaxElement[] e, ScriptToken? label) : base(e) { Label = label; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.ResumeStatement;
    public ScriptToken? Label { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) => m["label"] = Label?.Text;
}

public sealed class RaiseEventStatement : ScriptStatement
{
    internal RaiseEventStatement(ScriptSyntaxElement[] e, ScriptToken name, IReadOnlyList<ArgumentNode> arguments) : base(e) { Name = name; Arguments = arguments; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.RaiseEventStatement;
    public ScriptToken Name { get; }
    public IReadOnlyList<ArgumentNode> Arguments { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["name"] = Name.Text; m["arguments"] = Canon.Nodes(Arguments); }
}

public sealed class SleepStatement : ScriptStatement
{
    internal SleepStatement(ScriptSyntaxElement[] e, ScriptExpression duration) : base(e) { Duration = duration; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.SleepStatement;
    public ScriptExpression Duration { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) => m["duration"] = Canon.Node(Duration);
}

/// <summary><c>Wait For object.Event[(captures)]</c> (§9.5).</summary>
public sealed class WaitForStatement : ScriptStatement
{
    internal WaitForStatement(ScriptSyntaxElement[] e, ScriptToken source, ScriptToken eventName, IReadOnlyList<ScriptToken> captures) : base(e) { Source = source; EventName = eventName; Captures = captures; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.WaitForStatement;
    public ScriptToken Source { get; }
    public ScriptToken EventName { get; }
    public IReadOnlyList<ScriptToken> Captures { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m)
    { m["object"] = Source.Text; m["event"] = EventName.Text; m["captures"] = Captures.Select(c => (object?)c.Text).ToList(); }
}

public sealed class UnloadStatement : ScriptStatement
{
    internal UnloadStatement(ScriptSyntaxElement[] e, ScriptExpression target) : base(e) { Target = target; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.UnloadStatement;
    public ScriptExpression Target { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) => m["target"] = Canon.Node(Target);
}

public sealed class DoEventsStatement : ScriptStatement
{
    internal DoEventsStatement(ScriptSyntaxElement[] e) : base(e) { }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.DoEventsStatement;
    internal override void AddCanonical(SortedDictionary<string, object?> m) { }
}

/// <summary><c>End</c> alone: ends the instance (§9.7).</summary>
public sealed class EndStatement : ScriptStatement
{
    internal EndStatement(ScriptSyntaxElement[] e) : base(e) { }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.EndStatement;
    internal override void AddCanonical(SortedDictionary<string, object?> m) { }
}

/// <summary>A label line <c>name:</c> (§4.2); not a statement.</summary>
public sealed class LabelNode : ScriptNode
{
    internal LabelNode(ScriptSyntaxElement[] e, ScriptToken name) : base(e) { Name = name; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.Label;
    public ScriptToken Name { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) => m["name"] = Name.Text;
}

/// <summary>A single-line <c>If c Then stmts [Else stmts]</c> (§15.5 rule 6).</summary>
public sealed class SingleLineIfStatement : ScriptStatement
{
    internal SingleLineIfStatement(ScriptSyntaxElement[] e, ScriptExpression condition, IReadOnlyList<ScriptStatement> thenStatements, IReadOnlyList<ScriptStatement>? elseStatements) : base(e)
    { Condition = condition; ThenStatements = thenStatements; ElseStatements = elseStatements; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.SingleLineIf;
    public ScriptExpression Condition { get; }
    public IReadOnlyList<ScriptStatement> ThenStatements { get; }
    public IReadOnlyList<ScriptStatement>? ElseStatements { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m)
    { m["condition"] = Canon.Node(Condition); m["then"] = Canon.Nodes(ThenStatements); m["else"] = ElseStatements is null ? null : Canon.Nodes(ElseStatements); }
}

/// <summary>Base of block statements, whose body is a list of statements and labels.</summary>
public abstract class BlockStatement : ScriptStatement
{
    private protected BlockStatement(ScriptSyntaxElement[] e, IReadOnlyList<ScriptNode> body) : base(e) { Body = body; }
    public IReadOnlyList<ScriptNode> Body { get; }
}

/// <summary>Base of the clauses that carry statement ids (<c>ElseIf</c>, <c>Else</c>, <c>Case</c>, <c>Case Else</c>, <c>Branch</c>).</summary>
public abstract class ScriptClause : ScriptNode
{
    private protected ScriptClause(ScriptSyntaxElement[] e, IReadOnlyList<ScriptNode> body) : base(e) { Body = body; }
    public override bool IsStatement => true;
    public IReadOnlyList<ScriptNode> Body { get; }
}

public sealed class IfBlock : BlockStatement
{
    internal IfBlock(ScriptSyntaxElement[] e, ScriptExpression condition, IReadOnlyList<ScriptNode> body, IReadOnlyList<ElseIfClause> elseIfs, ElseClause? elseClause) : base(e, body)
    { Condition = condition; ElseIfs = elseIfs; Else = elseClause; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.IfBlock;
    public ScriptExpression Condition { get; }
    public IReadOnlyList<ElseIfClause> ElseIfs { get; }
    public ElseClause? Else { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m)
    { m["condition"] = Canon.Node(Condition); m["body"] = Canon.Nodes(Body); m["elseIfs"] = Canon.Nodes(ElseIfs); m["else"] = Canon.Node(Else); }
}

public sealed class ElseIfClause : ScriptClause
{
    internal ElseIfClause(ScriptSyntaxElement[] e, ScriptExpression condition, IReadOnlyList<ScriptNode> body) : base(e, body) { Condition = condition; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.ElseIfClause;
    public ScriptExpression Condition { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["condition"] = Canon.Node(Condition); m["body"] = Canon.Nodes(Body); }
}

public sealed class ElseClause : ScriptClause
{
    internal ElseClause(ScriptSyntaxElement[] e, IReadOnlyList<ScriptNode> body) : base(e, body) { }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.ElseClause;
    internal override void AddCanonical(SortedDictionary<string, object?> m) => m["body"] = Canon.Nodes(Body);
}

public sealed class SelectBlock : BlockStatement
{
    internal SelectBlock(ScriptSyntaxElement[] e, ScriptExpression selector, IReadOnlyList<CaseClause> cases, CaseElseClause? elseClause) : base(e, [])
    { Selector = selector; Cases = cases; Else = elseClause; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.SelectBlock;
    public ScriptExpression Selector { get; }
    public IReadOnlyList<CaseClause> Cases { get; }
    public CaseElseClause? Else { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["expression"] = Canon.Node(Selector); m["cases"] = Canon.Nodes(Cases); m["else"] = Canon.Node(Else); }
}

public sealed class CaseClause : ScriptClause
{
    internal CaseClause(ScriptSyntaxElement[] e, IReadOnlyList<ScriptNode> items, IReadOnlyList<ScriptNode> body) : base(e, body) { Items = items; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.CaseClause;
    /// <summary><see cref="CaseValueItem"/>, <see cref="CaseRangeItem"/> and <see cref="CaseIsItem"/> nodes.</summary>
    public IReadOnlyList<ScriptNode> Items { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["items"] = Canon.Nodes(Items); m["body"] = Canon.Nodes(Body); }
}

public sealed class CaseElseClause : ScriptClause
{
    internal CaseElseClause(ScriptSyntaxElement[] e, IReadOnlyList<ScriptNode> body) : base(e, body) { }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.CaseElseClause;
    internal override void AddCanonical(SortedDictionary<string, object?> m) => m["body"] = Canon.Nodes(Body);
}

public sealed class CaseValueItem : ScriptNode
{
    internal CaseValueItem(ScriptSyntaxElement[] e, ScriptExpression value) : base(e) { Value = value; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.CaseValue;
    public ScriptExpression Value { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) => m["value"] = Canon.Node(Value);
}

public sealed class CaseRangeItem : ScriptNode
{
    internal CaseRangeItem(ScriptSyntaxElement[] e, ScriptExpression lower, ScriptExpression upper) : base(e) { Lower = lower; Upper = upper; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.CaseRange;
    public ScriptExpression Lower { get; }
    public ScriptExpression Upper { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["lower"] = Canon.Node(Lower); m["upper"] = Canon.Node(Upper); }
}

/// <summary><c>Is op value</c> (op one of <c>= &lt;&gt; &lt; &gt; &lt;= &gt;=</c>, decision B.3).</summary>
public sealed class CaseIsItem : ScriptNode
{
    internal CaseIsItem(ScriptSyntaxElement[] e, ScriptToken op, ScriptExpression value) : base(e) { Operator = op; Value = value; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.CaseIs;
    public ScriptToken Operator { get; }
    public ScriptExpression Value { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["operator"] = Operator.Text; m["value"] = Canon.Node(Value); }
}

public sealed class ForBlock : BlockStatement
{
    internal ForBlock(ScriptSyntaxElement[] e, ScriptToken variable, ScriptExpression start, ScriptExpression end, ScriptExpression? step, IReadOnlyList<ScriptNode> body, ScriptToken? nextVariable) : base(e, body)
    { Variable = variable; Start = start; End = end; Step = step; NextVariable = nextVariable; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.ForBlock;
    public ScriptToken Variable { get; }
    public ScriptExpression Start { get; }
    public ScriptExpression End { get; }
    public ScriptExpression? Step { get; }
    public ScriptToken? NextVariable { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m)
    {
        m["variable"] = Variable.Text; m["start"] = Canon.Node(Start); m["end"] = Canon.Node(End); m["step"] = Canon.Node(Step);
        m["body"] = Canon.Nodes(Body); m["next"] = NextVariable?.Text;
    }
}

/// <summary><c>While c</c> or <c>Until c</c> after <c>Do</c> or <c>Loop</c>.</summary>
public sealed class LoopCondition : ScriptNode
{
    internal LoopCondition(ScriptSyntaxElement[] e, bool isUntil, ScriptExpression condition) : base(e) { IsUntil = isUntil; Condition = condition; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.LoopCondition;
    public bool IsUntil { get; }
    public ScriptExpression Condition { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["until"] = IsUntil; m["condition"] = Canon.Node(Condition); }
}

public sealed class DoBlock : BlockStatement
{
    internal DoBlock(ScriptSyntaxElement[] e, LoopCondition? doCondition, IReadOnlyList<ScriptNode> body, LoopCondition? loopCondition) : base(e, body)
    { DoCondition = doCondition; LoopCondition = loopCondition; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.DoBlock;
    public LoopCondition? DoCondition { get; }
    public LoopCondition? LoopCondition { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m)
    { m["doCondition"] = Canon.Node(DoCondition); m["body"] = Canon.Nodes(Body); m["loopCondition"] = Canon.Node(LoopCondition); }
}

public sealed class WhileBlock : BlockStatement
{
    internal WhileBlock(ScriptSyntaxElement[] e, ScriptExpression condition, IReadOnlyList<ScriptNode> body) : base(e, body) { Condition = condition; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.WhileBlock;
    public ScriptExpression Condition { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["condition"] = Canon.Node(Condition); m["body"] = Canon.Nodes(Body); }
}

public sealed class WithBlock : BlockStatement
{
    internal WithBlock(ScriptSyntaxElement[] e, ScriptExpression expression, IReadOnlyList<ScriptNode> body) : base(e, body) { Expression = expression; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.WithBlock;
    public ScriptExpression Expression { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["expression"] = Canon.Node(Expression); m["body"] = Canon.Nodes(Body); }
}

/// <summary><c>Parallel [Any]</c> … <c>End Parallel</c> (§9.4).</summary>
public sealed class ParallelBlock : BlockStatement
{
    internal ParallelBlock(ScriptSyntaxElement[] e, bool isAny, IReadOnlyList<BranchClause> branches) : base(e, []) { IsAny = isAny; Branches = branches; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.ParallelBlock;
    public bool IsAny { get; }
    public IReadOnlyList<BranchClause> Branches { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["any"] = IsAny; m["branches"] = Canon.Nodes(Branches); }
}

public sealed class BranchClause : ScriptClause
{
    internal BranchClause(ScriptSyntaxElement[] e, IReadOnlyList<ScriptNode> body) : base(e, body) { }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.BranchClause;
    internal override void AddCanonical(SortedDictionary<string, object?> m) => m["body"] = Canon.Nodes(Body);
}

/// <summary>Text the parser could not read (always with a parse diagnostic); keeps the tokens for round-tripping.</summary>
public sealed class InvalidStatement : ScriptStatement
{
    internal InvalidStatement(ScriptSyntaxElement[] e) : base(e) { }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.InvalidStatement;
    public override bool IsStatement => false;
    internal override void AddCanonical(SortedDictionary<string, object?> m) { }
}

// ───────────────────────────────── expressions ─────────────────────────────────

/// <summary>A literal (§4.2): numeric, string, <c>True</c>, <c>False</c> or <c>Nothing</c>.</summary>
public sealed class LiteralExpression : ScriptExpression
{
    internal LiteralExpression(ScriptSyntaxElement[] e, ScriptToken token) : base(e) { Token = token; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.LiteralExpression;
    public ScriptToken Token { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m)
    {
        switch (Token.Kind)
        {
            case ScriptTokenKind.StringLiteral: m["type"] = "String"; m["value"] = Token.StringValue; break;
            case ScriptTokenKind.True or ScriptTokenKind.False: m["type"] = "Boolean"; m["value"] = Token.Kind == ScriptTokenKind.True; break;
            case ScriptTokenKind.Nothing: m["type"] = "Nothing"; m["value"] = null; break;
            default:
                var v = Token.Value!.Value;
                m["type"] = v.Type.ToString();
                m["value"] = v.IsInteger ? v.IntegerValue : Token.Text;
                break;
        }
    }
}

/// <summary>A name (identifier, string-function name such as <c>Left$</c>, or the keyword <c>String</c> used as a function).</summary>
public sealed class NameExpression : ScriptExpression
{
    internal NameExpression(ScriptSyntaxElement[] e, ScriptToken name) : base(e) { Name = name; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.NameExpression;
    public ScriptToken Name { get; }
    /// <summary>The name as written (a keyword in canonical spelling), with <c>$</c> for string-function names.</summary>
    public string Identifier => Name.CanonicalText;
    internal override void AddCanonical(SortedDictionary<string, object?> m) => m["name"] = Identifier;
}

/// <summary><c>target.Member</c>, or <c>.Member</c> inside <c>With</c> (<see cref="Target"/> null).</summary>
public sealed class MemberAccessExpression : ScriptExpression
{
    internal MemberAccessExpression(ScriptSyntaxElement[] e, ScriptExpression? target, ScriptToken member) : base(e) { Target = target; Member = member; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.MemberAccess;
    public ScriptExpression? Target { get; }
    public ScriptToken Member { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["target"] = Canon.Node(Target); m["member"] = Member.Text; }
}

/// <summary><c>target(args)</c>: a call, an array index or the index of an array field (§15.5 rule 3; the binder decides).</summary>
public sealed class InvocationExpression : ScriptExpression
{
    internal InvocationExpression(ScriptSyntaxElement[] e, ScriptExpression target, IReadOnlyList<ArgumentNode> arguments) : base(e) { Target = target; Arguments = arguments; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.InvocationExpression;
    public ScriptExpression Target { get; }
    public IReadOnlyList<ArgumentNode> Arguments { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["target"] = Canon.Node(Target); m["arguments"] = Canon.Nodes(Arguments); }
}

/// <summary>Unary <c>-</c> or <c>Not</c>.</summary>
public sealed class UnaryExpression : ScriptExpression
{
    internal UnaryExpression(ScriptSyntaxElement[] e, ScriptToken op, ScriptExpression operand) : base(e) { Operator = op; Operand = operand; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.UnaryExpression;
    public ScriptToken Operator { get; }
    public ScriptExpression Operand { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) { m["operator"] = ScriptCanonicalForm.OperatorText(Operator); m["operand"] = Canon.Node(Operand); }
}

public sealed class BinaryExpression : ScriptExpression
{
    internal BinaryExpression(ScriptSyntaxElement[] e, ScriptExpression left, ScriptToken op, ScriptExpression right) : base(e) { Left = left; Operator = op; Right = right; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.BinaryExpression;
    public ScriptExpression Left { get; }
    public ScriptToken Operator { get; }
    public ScriptExpression Right { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m)
    { m["operator"] = ScriptCanonicalForm.OperatorText(Operator); m["left"] = Canon.Node(Left); m["right"] = Canon.Node(Right); }
}

public sealed class ParenthesizedExpression : ScriptExpression
{
    internal ParenthesizedExpression(ScriptSyntaxElement[] e, ScriptExpression expression) : base(e) { Expression = expression; }
    public override ScriptSyntaxKind Kind => ScriptSyntaxKind.ParenthesizedExpression;
    public ScriptExpression Expression { get; }
    internal override void AddCanonical(SortedDictionary<string, object?> m) => m["expression"] = Canon.Node(Expression);
}
