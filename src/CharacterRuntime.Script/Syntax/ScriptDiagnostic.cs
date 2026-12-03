using CharacterRuntime.Script.Syntax;

namespace CharacterRuntime.Script;

/// <summary>The category of a diagnostic code (CharacterScript.md §16.3).</summary>
public enum ScriptDiagnosticCategory { Parse, Static, Resolve, Runtime, Host }

/// <summary>The severity of a diagnostic (CharacterScript.md §16.3). A script with any error cannot run.</summary>
public enum ScriptDiagnosticSeverity { Error, Warning }

/// <summary>
/// One diagnostic (CharacterScript.md §16.3): a normative kebab-case <see cref="Code"/>, its category and severity, the source span,
/// the statement id when the diagnostic concerns a statement, related spans and a non-normative message.
/// </summary>
public sealed class ScriptDiagnostic
{
    internal ScriptDiagnostic(string code, ScriptDiagnosticSeverity severity, SourceSpan span, string message, int? statementId = null, IReadOnlyList<SourceSpan>? related = null)
    {
        Code = code; Severity = severity; Span = span; Message = message; StatementId = statementId; RelatedSpans = related ?? [];
        Category = ScriptDiagnosticCodes.CategoryOf(code);
    }

    /// <summary>The normative code, e.g. <c>type-mismatch</c>.</summary>
    public string Code { get; }
    public ScriptDiagnosticCategory Category { get; }
    public ScriptDiagnosticSeverity Severity { get; }
    /// <summary>The source span; conformance reports the line and column of its start (coordinator decision B.5).</summary>
    public SourceSpan Span { get; }
    /// <summary>The id of the statement the diagnostic concerns (CharacterScript.md §16.1), when there is one.</summary>
    public int? StatementId { get; }
    public IReadOnlyList<SourceSpan> RelatedSpans { get; }
    /// <summary>A human-readable explanation (not normative).</summary>
    public string Message { get; }
    public bool IsError => Severity == ScriptDiagnosticSeverity.Error;

    /// <inheritdoc/>
    public override string ToString() => $"{Span.StartLine}:{Span.StartColumn} {(IsError ? "error" : "warning")} {Code}: {Message}";
}

/// <summary>The diagnostic codes of CharacterScript.md §16.3 and their categories.</summary>
internal static class ScriptDiagnosticCodes
{
    public const string InvalidEncoding = "invalid-encoding", InvalidCharacter = "invalid-character", LineTooLong = "line-too-long",
        UnterminatedString = "unterminated-string", InvalidNumber = "invalid-number", TypeSuffix = "type-suffix", UnexpectedToken = "unexpected-token",
        MissingVersion = "missing-version", UnsupportedVersion = "unsupported-version", ReservedWord = "reserved-word", NotSupported = "not-supported",
        LabelNotAlone = "label-not-alone", CallParentheses = "call-parentheses", NestedSingleLineIf = "nested-single-line-if",
        BlockMismatch = "block-mismatch", DocumentTooLarge = "document-too-large", NestingTooDeep = "nesting-too-deep",
        ExpressionTooComplex = "expression-too-complex";

    public const string MissingType = "missing-type", DuplicateDeclaration = "duplicate-declaration", ShadowedName = "shadowed-name",
        UnknownName = "unknown-name", UnknownMember = "unknown-member", UnknownType = "unknown-type", TypeMismatch = "type-mismatch",
        ByRefTypeMismatch = "byref-type-mismatch", ArrayByVal = "array-byval", RecordByVal = "record-byval", ArrayFixed = "array-fixed",
        RedimFixed = "redim-fixed", IndexCount = "index-count", RecursiveType = "recursive-type", SetRequired = "set-required",
        SetNotAllowed = "set-not-allowed", ReadOnly = "read-only", LoopVariableAssigned = "loop-variable-assigned", InvalidExit = "invalid-exit",
        InvalidEntry = "invalid-entry", UnknownLabel = "unknown-label", MissingArgument = "missing-argument", UnknownArgument = "unknown-argument",
        DuplicateArgument = "duplicate-argument", TooManyArguments = "too-many-arguments", DynamicName = "dynamic-name", WithRequired = "with-required",
        HandlerSignature = "handler-signature", EventObservedTwice = "event-observed-twice", CharacterConflict = "character-conflict",
        BranchAssignment = "branch-assignment", InvalidInBranch = "invalid-in-branch", InvalidDoEvents = "invalid-doevents",
        ConstantRequired = "constant-required", ConstantError = "constant-error", LimitExceeded = "limit-exceeded",
        UnreachableCode = "unreachable-code", UnusedVariable = "unused-variable", UncheckedMember = "unchecked-member", StatePreempted = "state-preempted";

    public const string CharacterUnresolved = "character-unresolved", CharacterInvalid = "character-invalid", UnknownAnimation = "unknown-animation",
        UnavailableAnimation = "unavailable-animation", UnknownState = "unknown-state", StateUnusable = "state-unusable",
        ResourceUnresolved = "resource-unresolved", ResourceType = "resource-type", HostObjectMissing = "host-object-missing",
        InterfaceMismatch = "interface-mismatch", UnknownInterface = "unknown-interface", UncheckedName = "unchecked-name";

    public const string InterfaceInvalid = "interface-invalid", HostCallFailed = "host-call-failed";

    static readonly HashSet<string> Parse = [InvalidEncoding, InvalidCharacter, LineTooLong, UnterminatedString, InvalidNumber, TypeSuffix,
        UnexpectedToken, MissingVersion, UnsupportedVersion, ReservedWord, NotSupported, LabelNotAlone, CallParentheses, NestedSingleLineIf,
        BlockMismatch, DocumentTooLarge, NestingTooDeep, ExpressionTooComplex];
    static readonly HashSet<string> Resolve = [CharacterUnresolved, CharacterInvalid, UnknownAnimation, UnavailableAnimation, UnknownState,
        StateUnusable, ResourceUnresolved, ResourceType, HostObjectMissing, InterfaceMismatch, UnknownInterface, UncheckedName];
    static readonly HashSet<string> Host = [InterfaceInvalid, HostCallFailed];
    static readonly HashSet<string> Runtime = ["instance-busy", "instance-ended", "unknown-entry", "argument-missing", "argument-unknown", "argument-type"];

    public static ScriptDiagnosticCategory CategoryOf(string code) =>
        Parse.Contains(code) ? ScriptDiagnosticCategory.Parse
        : Resolve.Contains(code) ? ScriptDiagnosticCategory.Resolve
        : Host.Contains(code) ? ScriptDiagnosticCategory.Host
        : Runtime.Contains(code) || code.StartsWith("error-", StringComparison.Ordinal) ? ScriptDiagnosticCategory.Runtime
        : ScriptDiagnosticCategory.Static;

    /// <summary>The order of reported diagnostics: by line, column and code; identical (code, position) pairs are reported once; at
    /// most <paramref name="max"/> (CharacterScript.md §16.3: 100) are kept.</summary>
    public static IReadOnlyList<ScriptDiagnostic> Normalize(IEnumerable<ScriptDiagnostic> diagnostics, int max = 100)
    {
        var seen = new HashSet<(string, int)>();
        return [.. diagnostics.OrderBy(d => d.Span.StartLine).ThenBy(d => d.Span.StartColumn).ThenBy(d => d.Code, StringComparer.Ordinal)
            .Where(d => seen.Add((d.Code, d.Span.Start))).Take(max)];
    }
}
