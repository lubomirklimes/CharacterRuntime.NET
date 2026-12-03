
namespace CharacterRuntime.Script.Binding;

/// <summary>Kinds of object members.</summary>
internal enum MemberKind
{
    /// <summary>A method without a value (character request and control methods, host <c>sub</c> members).</summary>
    Method,
    /// <summary>A method with a value (host <c>function</c> members).</summary>
    Function,
    /// <summary>A property: readable, and writable when <see cref="ObjectMember.IsWritable"/>.</summary>
    Property,
}

/// <summary>The members of <c>Character</c> (§8.3).</summary>
internal enum CharacterMember
{
    Show, Hide, Play, PlayState, Speak, Think, MoveTo, GestureAt, Wait, Stop, StopAll, DismissBalloon,
    Name, Left, Top, Width, Height, Scale, Visible, IdleEnabled, SoundEffectsEnabled, SpeechEnabled, BalloonEnabled,
}

/// <summary>The members of <c>Resource</c> (§10.3).</summary>
internal enum ResourceMember { Name, MediaType }

/// <summary>A parameter of an object member: by value; <see cref="IsOptional"/> with an optional <see cref="Default"/> (an optional
/// parameter without a default is passed as absent: <c>Speak</c>'s <c>Audio</c> and <c>Balloon</c>, <c>MoveTo</c>'s <c>Speed</c>).</summary>
internal sealed record MemberParameter(string Name, BoundType Type, bool IsOptional, ScriptValue? Default = null);

/// <summary>
/// A member of an object type, by name and descriptor (no runtime types): character members (§8.3) with their classification,
/// resource properties (§10.3) and host interface members (§10.2).
/// </summary>
internal sealed record ObjectMember(ObjectKind Owner, string Name, MemberKind Kind, IReadOnlyList<MemberParameter> Parameters, BoundType? ValueType)
{
    public bool IsWritable { get; init; }
    /// <summary>A character request method: submits one runtime request and is a blocking point (§8.3, §9.2).</summary>
    public bool IsRequest { get; init; }
    /// <summary>A control method (<c>Stop</c>, <c>StopAll</c>): needs no lease inside <c>Parallel</c> (§9.4).</summary>
    public bool IsControl { get; init; }
    public CharacterMember? Character { get; init; }
    public ResourceMember? Resource { get; init; }
    /// <summary>The host member description (host members only).</summary>
    public ScriptInterfaceMember? Host { get; init; }
    /// <summary>The interface name (host members only).</summary>
    public string? Interface { get; init; }
    /// <summary>A host method call is a blocking point (§9.2) completed by the host.</summary>
    public bool IsHostCall => Owner == ObjectKind.Host && Kind != MemberKind.Property;
}

/// <summary>The fixed member tables of <c>Character</c> and <c>Resource</c>, and host members from interface descriptions.</summary>
internal static class MemberCatalog
{
    static MemberParameter P(string name, BoundType type) => new(name, type, false);
    static MemberParameter Opt(string name, BoundType type, ScriptValue? value = null) => new(name, type, true, value);
    static readonly ScriptValue False = ScriptValue.FromBoolean(false);

    static ObjectMember Request(CharacterMember m, params MemberParameter[] ps) =>
        new(ObjectKind.Character, m.ToString(), MemberKind.Method, ps, null) { IsRequest = true, Character = m };
    static ObjectMember Property(CharacterMember m, BoundType type, bool writable) =>
        new(ObjectKind.Character, m.ToString(), MemberKind.Property, [], type) { IsWritable = writable, Character = m };

    /// <summary>§8.3 in table order.</summary>
    public static readonly IReadOnlyList<ObjectMember> Character =
    [
        Request(CharacterMember.Show, Opt("Fast", ScalarType.Boolean, False)),
        Request(CharacterMember.Hide, Opt("Fast", ScalarType.Boolean, False)),
        Request(CharacterMember.Play, P("Animation", ScalarType.String), Opt("Interrupt", ScalarType.Boolean, False)),
        Request(CharacterMember.PlayState, P("State", ScalarType.String), Opt("Interrupt", ScalarType.Boolean, False)),
        Request(CharacterMember.Speak, P("Text", ScalarType.String), Opt("Audio", ObjectType.Resource), Opt("Balloon", ScalarType.Boolean), Opt("Interrupt", ScalarType.Boolean, False)),
        Request(CharacterMember.Think, P("Text", ScalarType.String), Opt("Interrupt", ScalarType.Boolean, False)),
        Request(CharacterMember.MoveTo, P("X", ScalarType.Double), P("Y", ScalarType.Double), Opt("Speed", ScalarType.Double)),
        Request(CharacterMember.GestureAt, P("X", ScalarType.Double), P("Y", ScalarType.Double)),
        Request(CharacterMember.Wait, P("Milliseconds", ScalarType.Long)),
        new(ObjectKind.Character, "Stop", MemberKind.Method, [], null) { IsControl = true, Character = CharacterMember.Stop },
        new(ObjectKind.Character, "StopAll", MemberKind.Method, [], null) { IsControl = true, Character = CharacterMember.StopAll },
        new(ObjectKind.Character, "DismissBalloon", MemberKind.Method, [], null) { Character = CharacterMember.DismissBalloon },
        Property(CharacterMember.Name, ScalarType.String, false),
        Property(CharacterMember.Left, ScalarType.Double, true),
        Property(CharacterMember.Top, ScalarType.Double, true),
        Property(CharacterMember.Width, ScalarType.Double, false),
        Property(CharacterMember.Height, ScalarType.Double, false),
        Property(CharacterMember.Scale, ScalarType.Double, true),
        Property(CharacterMember.Visible, ScalarType.Boolean, false),
        Property(CharacterMember.IdleEnabled, ScalarType.Boolean, true),
        Property(CharacterMember.SoundEffectsEnabled, ScalarType.Boolean, true),
        Property(CharacterMember.SpeechEnabled, ScalarType.Boolean, true),
        Property(CharacterMember.BalloonEnabled, ScalarType.Boolean, true),
    ];

    public static readonly IReadOnlyList<ObjectMember> Resource =
    [
        new(ObjectKind.Resource, "Name", MemberKind.Property, [], ScalarType.String) { Resource = ResourceMember.Name },
        new(ObjectKind.Resource, "MediaType", MemberKind.Property, [], ScalarType.String) { Resource = ResourceMember.MediaType },
    ];

    /// <summary>The character events (§8.3).</summary>
    public static readonly IReadOnlyList<string> CharacterEvents = ["Click", "DoubleClick"];

    public static ObjectMember? Find(ObjectType type, string name)
    {
        switch (type.Kind)
        {
            case ObjectKind.Character: return Character.FirstOrDefault(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            case ObjectKind.Resource: return Resource.FirstOrDefault(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            default:
                if (type.Interface?.Member(name) is not { } host) return null;
                var kind = host.Kind switch { ScriptInterfaceMemberKind.Sub => MemberKind.Method, ScriptInterfaceMemberKind.Function => MemberKind.Function, _ => MemberKind.Property };
                return new ObjectMember(ObjectKind.Host, host.Name, kind,
                    [.. host.Parameters.Select(p => new MemberParameter(p.Name, ScalarType.Of(p.Type), p.Default is not null, p.Default))],
                    host.Type is { } t ? ScalarType.Of(t) : null) { IsWritable = host.IsWritable, Host = host, Interface = type.Interface.Name };
        }
    }

    /// <summary>The events of an object type with their parameter types; null when unknown (unchecked host type).</summary>
    public static IReadOnlyList<(string Name, IReadOnlyList<ScalarType> Parameters)>? Events(ObjectType type) => type.Kind switch
    {
        ObjectKind.Character => [.. CharacterEvents.Select(e => (e, (IReadOnlyList<ScalarType>)[]))],
        ObjectKind.Resource => [],
        _ => type.Interface is null ? null : [.. type.Interface.Events.Select(e => (e.Name, (IReadOnlyList<ScalarType>)[.. e.Parameters.Select(p => ScalarType.Of(p.Type))]))],
    };
}
