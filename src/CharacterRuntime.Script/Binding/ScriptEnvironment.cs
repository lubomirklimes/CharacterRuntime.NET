using System.Globalization;
using System.Text.Json;
using CharacterRuntime.Script.Syntax;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script;

/// <summary>
/// What validation resolves a script against (CharacterScript.md §10.1, §16.3): characters with their animation and state names,
/// resources, host interface descriptions, host character bindings and host object bindings. A member left null is <em>not checked</em>
/// (its names produce no resolution diagnostics); an empty list means "none exist".
/// </summary>
public sealed class ScriptEnvironment
{
    /// <summary>Characters a script may load with <c>LoadCharacter</c> (§8.1).</summary>
    public IReadOnlyList<ScriptCharacterDescription>? Characters { get; init; }
    /// <summary>Resources for <c>LoadResource</c> and <c>LoadResString</c> (§10.3); several entries may share an id (language variants).</summary>
    public IReadOnlyList<ScriptResourceDescription>? Resources { get; init; }
    /// <summary>Host interface descriptions (§10.2). When null, host members are reported as unchecked, never as valid.</summary>
    public IReadOnlyList<ScriptInterfaceDescription>? Interfaces { get; init; }
    /// <summary>Names the host binds for <c>HostCharacter</c> (§8.1).</summary>
    public IReadOnlyList<string>? HostCharacters { get; init; }
    /// <summary>Objects the host binds for <c>HostObject</c> (§10.2) with their interface names.</summary>
    public IReadOnlyList<ScriptHostObjectDescription>? HostObjects { get; init; }
}

/// <summary>A character known to the validator: its id and the names of its animations and states (matched ignoring case, §8.3).
/// <see cref="UnavailableAnimations"/> and <see cref="UnusableStates"/> name the ones the character lists but cannot play
/// (<c>unavailable-animation</c>, <c>state-unusable</c>). Ids are compared exactly; animation and state names ignoring case.</summary>
public sealed record ScriptCharacterDescription(string Id, IReadOnlyList<string> Animations, IReadOnlyList<string> States)
{
    public IReadOnlyList<string> UnavailableAnimations { get; init; } = [];
    public IReadOnlyList<string> UnusableStates { get; init; } = [];
    /// <summary>The character exists but cannot be read (<c>character-invalid</c>).</summary>
    public bool IsInvalid { get; init; }
}

/// <summary>A resource known to the validator (CharacterPack.md §5.5): id, media type, language (null: neutral) and declared duration.</summary>
public sealed record ScriptResourceDescription(string Id, string Type, string? Language = null, int? DurationMs = null);

/// <summary>A host object binding: the <c>HostObject</c> name and the interface name of the bound object.</summary>
public sealed record ScriptHostObjectDescription(string Name, string Interface);

/// <summary>The kinds of host interface members (§10.2).</summary>
public enum ScriptInterfaceMemberKind { Sub, Function, Property }

/// <summary>A parameter of a host member or event: by value always (§7.4 host boundary), scalar, optionally with a default.</summary>
public sealed record ScriptInterfaceParameter(string Name, ScriptScalarType Type, ScriptValue? Default = null);

/// <summary>A member of a host interface (§10.2): <c>Type</c> is the result type of a function or the type of a property;
/// <c>IsWritable</c> marks a <c>readwrite</c> property; <c>IsOptional</c>: the member may be absent from a host (error 438).</summary>
public sealed record ScriptInterfaceMember(string Name, ScriptInterfaceMemberKind Kind, IReadOnlyList<ScriptInterfaceParameter> Parameters,
    ScriptScalarType? Type = null, bool IsWritable = false, bool IsOptional = false);

/// <summary>An event of a host interface (§10.2).</summary>
public sealed record ScriptInterfaceEvent(string Name, IReadOnlyList<ScriptInterfaceParameter> Parameters);

/// <summary>
/// A host interface description (CharacterScript.md §10.2): the interface name (a type name in scripts), its members and events.
/// Created only through <see cref="FromJson"/> or <see cref="Create"/>, which refuse invalid descriptions with <c>interface-invalid</c>
/// diagnostics (a <c>ByRef</c> parameter, more than 16 parameters, a non-scalar type, duplicate names, …).
/// </summary>
public sealed class ScriptInterfaceDescription
{
    /// <summary>Parameters of one member or event (§17, host call arguments).</summary>
    public const int MaxParameters = 16;

    ScriptInterfaceDescription(string name, IReadOnlyList<ScriptInterfaceMember> members, IReadOnlyList<ScriptInterfaceEvent> events)
    { Name = name; Members = members; Events = events; }

    public string Name { get; }
    public IReadOnlyList<ScriptInterfaceMember> Members { get; }
    public IReadOnlyList<ScriptInterfaceEvent> Events { get; }

    public ScriptInterfaceMember? Member(string name) => Members.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));
    public ScriptInterfaceEvent? Event(string name) => Events.FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Validates a description built in code; returns null with <c>interface-invalid</c> diagnostics when it is not valid.</summary>
    public static ScriptInterfaceDescription? Create(string name, IReadOnlyList<ScriptInterfaceMember> members, IReadOnlyList<ScriptInterfaceEvent> events, out IReadOnlyList<ScriptDiagnostic> diagnostics)
    {
        var problems = new List<string>();
        CheckName(name, "interface", problems, isType: true);
        var memberNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in members)
        {
            CheckName(m.Name, $"member '{m.Name}'", problems, isType: false);
            if (!memberNames.Add(m.Name)) problems.Add($"member '{m.Name}' is declared twice");
            if (m.Kind == ScriptInterfaceMemberKind.Property)
            {
                if (m.Parameters.Count > 0) problems.Add($"property '{m.Name}' cannot have parameters");
                if (m.Type is null) problems.Add($"property '{m.Name}' needs a type");
            }
            else
            {
                if (m.Kind == ScriptInterfaceMemberKind.Function && m.Type is null) problems.Add($"function '{m.Name}' needs a result type");
                if (m.Kind == ScriptInterfaceMemberKind.Sub && m.Type is not null) problems.Add($"sub '{m.Name}' cannot return a value");
                if (m.IsWritable) problems.Add($"member '{m.Name}' is not a property");
                CheckParameters(m.Parameters, $"member '{m.Name}'", problems);
            }
        }
        var eventNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in events)
        {
            CheckName(e.Name, $"event '{e.Name}'", problems, isType: false);
            if (!eventNames.Add(e.Name)) problems.Add($"event '{e.Name}' is declared twice");
            CheckParameters(e.Parameters, $"event '{e.Name}'", problems);
            if (e.Parameters.Any(p => p.Default is not null)) problems.Add($"event '{e.Name}' parameters cannot have defaults");
        }
        diagnostics = [.. problems.Select(Invalid)];
        return problems.Count == 0 ? new ScriptInterfaceDescription(name, [.. members], [.. events]) : null;
    }

    static void CheckParameters(IReadOnlyList<ScriptInterfaceParameter> parameters, string owner, List<string> problems)
    {
        if (parameters.Count > MaxParameters) problems.Add($"{owner} has {parameters.Count} parameters; at most {MaxParameters} are allowed (CharacterScript.md §17)");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool optionalSeen = false;
        foreach (var p in parameters)
        {
            CheckName(p.Name, $"parameter '{p.Name}' of {owner}", problems, isType: false);
            if (!names.Add(p.Name)) problems.Add($"{owner} declares parameter '{p.Name}' twice");
            if (p.Default is { } d && d.Type != p.Type) problems.Add($"the default of parameter '{p.Name}' of {owner} is not a {p.Type}");
            if (optionalSeen && p.Default is null) problems.Add($"parameter '{p.Name}' of {owner} must have a default: it follows an optional parameter");
            optionalSeen |= p.Default is not null;
        }
    }

    static void CheckName(string? name, string what, List<string> problems, bool isType)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 255 || !char.IsAsciiLetter(name[0]) || !name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
        { problems.Add($"the name of the {what} is not an identifier"); return; }
        if (isType && (Keywords.Lookup(name) is not null || name.Equals("Character", StringComparison.OrdinalIgnoreCase) || name.Equals("Resource", StringComparison.OrdinalIgnoreCase)))
            problems.Add($"'{name}' cannot name an interface");
    }

    static ScriptDiagnostic Invalid(string problem) =>
        new(ScriptDiagnosticCodes.InterfaceInvalid, ScriptDiagnosticSeverity.Error, new SourceSpan(0, 0, 1, 1, 1, 1), $"Invalid interface description: {problem} (CharacterScript.md §10.2).");

    /// <summary>Reads the JSON shape of §10.2: <c>{"interface", "members": [{"name", "kind": "sub"|"function"|"property", "optional",
    /// "parameters": [{"name", "type", "default"}], "returns", "type", "access": "read"|"readwrite"}], "events": [{"name", "parameters"}]}</c>.
    /// A parameter marked <c>"byRef": true</c> or <c>"passing": "ByRef"</c> is refused; unknown members (other than
    /// <c>"description"</c>) are refused.</summary>
    public static ScriptInterfaceDescription? FromJson(string json, out IReadOnlyList<ScriptDiagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(json);
        var problems = new List<string>();
        try
        {
            // strict: a key repeated in one object is refused (interface-invalid), as by the pack's manifest reader (CP §5.1)
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false });
            var result = Read(document.RootElement, problems);
            if (problems.Count == 0 && result is not null) return Create(result.Value.Name, result.Value.Members, result.Value.Events, out diagnostics);
        }
        catch (JsonException failure) { problems.Add("the text is not JSON: " + failure.Message); }
        diagnostics = [.. problems.Select(Invalid)];
        return null;
    }

    static (string Name, List<ScriptInterfaceMember> Members, List<ScriptInterfaceEvent> Events)? Read(JsonElement root, List<string> problems)
    {
        if (root.ValueKind != JsonValueKind.Object) { problems.Add("the description is not an object"); return null; }
        Keys(root, "description", ["interface", "members", "events", "description"], problems);
        string? name = Text(root, "interface", "the description", problems, required: true);
        var members = new List<ScriptInterfaceMember>();
        foreach (var m in Array(root, "members", "the description", problems))
        {
            if (m.ValueKind != JsonValueKind.Object) { problems.Add("a member is not an object"); continue; }
            string memberName = Text(m, "name", "a member", problems, required: true) ?? "";
            string owner = $"member '{memberName}'";
            Keys(m, owner, ["name", "kind", "optional", "parameters", "returns", "type", "access", "description"], problems);
            string? kindText = Text(m, "kind", owner, problems, required: true);
            var kind = kindText switch { "sub" => ScriptInterfaceMemberKind.Sub, "function" => ScriptInterfaceMemberKind.Function, "property" => ScriptInterfaceMemberKind.Property, _ => (ScriptInterfaceMemberKind?)null };
            if (kind is null) { if (kindText is not null) problems.Add($"{owner} has kind '{kindText}'; expected sub, function or property"); continue; }
            bool optional = Flag(m, "optional", owner, problems);
            var parameters = Parameters(m, owner, problems, allowDefaults: true);
            ScriptScalarType? type = null;
            bool writable = false;
            if (kind == ScriptInterfaceMemberKind.Function) type = TypeOf(m, "returns", owner, problems, required: true);
            else if (m.TryGetProperty("returns", out _)) problems.Add($"{owner} is not a function and cannot have 'returns'");
            if (kind == ScriptInterfaceMemberKind.Property)
            {
                type = TypeOf(m, "type", owner, problems, required: true);
                string? access = Text(m, "access", owner, problems, required: false) ?? "read";
                if (access is not ("read" or "readwrite")) problems.Add($"{owner} has access '{access}'; expected read or readwrite");
                writable = access == "readwrite";
                if (m.TryGetProperty("parameters", out _)) problems.Add($"property '{memberName}' cannot have parameters");
            }
            else
            {
                if (m.TryGetProperty("type", out _)) problems.Add($"{owner} is not a property and cannot have 'type'");
                if (m.TryGetProperty("access", out _)) problems.Add($"{owner} is not a property and cannot have 'access'");
            }
            members.Add(new ScriptInterfaceMember(memberName, kind.Value, parameters, type, writable, optional));
        }
        var events = new List<ScriptInterfaceEvent>();
        foreach (var e in Array(root, "events", "the description", problems))
        {
            if (e.ValueKind != JsonValueKind.Object) { problems.Add("an event is not an object"); continue; }
            string eventName = Text(e, "name", "an event", problems, required: true) ?? "";
            Keys(e, $"event '{eventName}'", ["name", "parameters", "description"], problems);
            events.Add(new ScriptInterfaceEvent(eventName, Parameters(e, $"event '{eventName}'", problems, allowDefaults: false)));
        }
        return name is null ? null : (name, members, events);
    }

    static List<ScriptInterfaceParameter> Parameters(JsonElement owner, string what, List<string> problems, bool allowDefaults)
    {
        var result = new List<ScriptInterfaceParameter>();
        foreach (var p in Array(owner, "parameters", what, problems))
        {
            if (p.ValueKind != JsonValueKind.Object) { problems.Add($"a parameter of {what} is not an object"); continue; }
            string name = Text(p, "name", $"a parameter of {what}", problems, required: true) ?? "";
            string label = $"parameter '{name}' of {what}";
            Keys(p, label, ["name", "type", "default", "byRef", "passing", "description"], problems);
            if (p.TryGetProperty("byRef", out var byRef) && byRef.ValueKind == JsonValueKind.True)
                problems.Add($"{label} is ByRef; host members and events take values only (CharacterScript.md §7.4)");
            if (p.TryGetProperty("passing", out var passing) && !(passing.ValueKind == JsonValueKind.String && passing.GetString()!.Equals("ByVal", StringComparison.OrdinalIgnoreCase)))
                problems.Add($"{label} is not passed ByVal; host members and events take values only (CharacterScript.md §7.4)");
            var type = TypeOf(p, "type", label, problems, required: true);
            ScriptValue? defaultValue = null;
            if (p.TryGetProperty("default", out var d))
            {
                if (!allowDefaults) problems.Add($"{label} cannot have a default");
                else if (type is { } t) defaultValue = DefaultValue(d, t, label, problems);
            }
            if (type is { } pt) result.Add(new ScriptInterfaceParameter(name, pt, defaultValue));
        }
        return result;
    }

    static ScriptValue? DefaultValue(JsonElement value, ScriptScalarType type, string label, List<string> problems)
    {
        try
        {
            switch (type)
            {
                case ScriptScalarType.String when value.ValueKind == JsonValueKind.String: return ScriptValue.FromString(value.GetString()!);
                case ScriptScalarType.Boolean when value.ValueKind is JsonValueKind.True or JsonValueKind.False: return ScriptValue.FromBoolean(value.GetBoolean());
                case <= ScriptScalarType.Double when value.ValueKind == JsonValueKind.Number:
                    var source = value.TryGetInt32(out int i) ? ScriptValue.FromLong(i) : ScriptValue.FromDouble(double.Parse(value.GetRawText(), NumberStyles.Float, CultureInfo.InvariantCulture));
                    return ScriptConversions.ToNumeric(source, type);
            }
        }
        catch (Exception failure) when (failure is ScriptErrorException or ArgumentException or OverflowException) { }
        problems.Add($"the default of {label} is not a valid {type} value");
        return null;
    }

    static void Keys(JsonElement element, string what, string[] allowed, List<string> problems)
    {
        foreach (var property in element.EnumerateObject())
            if (!allowed.Contains(property.Name, StringComparer.Ordinal)) problems.Add($"{what} has the unknown member '{property.Name}'");
    }

    static string? Text(JsonElement element, string key, string what, List<string> problems, bool required)
    {
        if (!element.TryGetProperty(key, out var value)) { if (required) problems.Add($"{what} has no '{key}'"); return null; }
        if (value.ValueKind != JsonValueKind.String) { problems.Add($"'{key}' of {what} is not a string"); return null; }
        return value.GetString();
    }

    static bool Flag(JsonElement element, string key, string what, List<string> problems)
    {
        if (!element.TryGetProperty(key, out var value)) return false;
        if (value.ValueKind is JsonValueKind.True or JsonValueKind.False) return value.GetBoolean();
        problems.Add($"'{key}' of {what} is not a boolean");
        return false;
    }

    static IEnumerable<JsonElement> Array(JsonElement element, string key, string what, List<string> problems)
    {
        if (!element.TryGetProperty(key, out var value)) return [];
        if (value.ValueKind != JsonValueKind.Array) { problems.Add($"'{key}' of {what} is not a list"); return []; }
        return value.EnumerateArray().ToList();
    }

    static ScriptScalarType? TypeOf(JsonElement element, string key, string what, List<string> problems, bool required)
    {
        string? name = Text(element, key, what, problems, required);
        if (name is null) return null;
        if (Binding.TypeFacts.ScalarFromName(name) is { } scalar) return scalar.Scalar;
        problems.Add($"'{key}' of {what} is '{name}'; host members use the scalar types Byte, Integer, Long, Single, Double, Boolean and String (CharacterScript.md §10.2)");
        return null;
    }
}
