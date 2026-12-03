using CharacterRuntime.Script.Syntax;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script.Binding;

/// <summary>
/// A static type (CharacterScript.md §6.1): a scalar, an object type (<c>Character</c>, <c>Resource</c>, a host interface), a record,
/// an array, the type of <c>Nothing</c>, or one of the binder's internal types (<see cref="ErrorType"/> after a reported error,
/// <see cref="UncheckedType"/> for unchecked host members, <see cref="VoidType"/> for calls without a value).
/// </summary>
internal abstract class BoundType
{
    public abstract string Name { get; }
    public virtual bool IsScalar => false;
    public virtual bool IsObject => false;
    /// <summary>True for <see cref="ErrorType"/> and <see cref="UncheckedType"/>: no further diagnostics are reported for them.</summary>
    public virtual bool IsLenient => false;
    /// <summary>Storage cells of one value of this type (decision B.6): 1 for scalars and objects, the field cells of a record, the
    /// element count times the element cells of a fixed-size array, 0 for a dynamic array.</summary>
    public abstract long Cells { get; }
    public override string ToString() => Name;
}

internal sealed class ScalarType : BoundType
{
    ScalarType(ScriptScalarType type) => Scalar = type;
    public static readonly ScalarType Byte = new(ScriptScalarType.Byte), Integer = new(ScriptScalarType.Integer), Long = new(ScriptScalarType.Long),
        Single = new(ScriptScalarType.Single), Double = new(ScriptScalarType.Double), Boolean = new(ScriptScalarType.Boolean), String = new(ScriptScalarType.String);
    public static ScalarType Of(ScriptScalarType type) => type switch
    {
        ScriptScalarType.Byte => Byte, ScriptScalarType.Integer => Integer, ScriptScalarType.Long => Long, ScriptScalarType.Single => Single,
        ScriptScalarType.Double => Double, ScriptScalarType.Boolean => Boolean, _ => String,
    };
    public ScriptScalarType Scalar { get; }
    public bool IsNumeric => Scalar <= ScriptScalarType.Double;
    public bool IsIntegral => Scalar <= ScriptScalarType.Long;
    public override string Name => Scalar.ToString();
    public override bool IsScalar => true;
    public override long Cells => 1;
}

/// <summary>The three kinds of object types.</summary>
internal enum ObjectKind { Character, Resource, Host }

/// <summary><c>Character</c>, <c>Resource</c> or a host interface type (§10.2). A host interface type without a description (validation
/// without an environment) is unchecked: its members are reported as <c>unchecked-member</c>.</summary>
internal sealed class ObjectType : BoundType
{
    ObjectType(ObjectKind kind, string name, ScriptInterfaceDescription? description) { Kind = kind; Name = name; Interface = description; }
    public static readonly ObjectType Character = new(ObjectKind.Character, "Character", null), Resource = new(ObjectKind.Resource, "Resource", null);
    public static ObjectType Host(string name, ScriptInterfaceDescription? description) => new(ObjectKind.Host, description?.Name ?? name, description);
    public ObjectKind Kind { get; }
    public override string Name { get; }
    /// <summary>The interface description of a host type; null when unchecked.</summary>
    public ScriptInterfaceDescription? Interface { get; }
    public override bool IsObject => true;
    public override long Cells => 1;
    public bool SameAs(ObjectType other) => Kind == other.Kind && (Kind != ObjectKind.Host || string.Equals(Name, other.Name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>The type of the literal <c>Nothing</c>: assignable to every object type.</summary>
internal sealed class NothingType : BoundType
{
    public static readonly NothingType Instance = new();
    public override string Name => "Nothing";
    public override bool IsObject => true;
    public override long Cells => 1;
}

/// <summary>A record type (§5.3): fields in declaration order with their cells.</summary>
internal sealed class RecordType : BoundType
{
    readonly List<RecordField> fields = [];
    public RecordType(string name, TypeDeclaration declaration, int index) { Name = name; Declaration = declaration; Index = index; }
    public override string Name { get; }
    public TypeDeclaration Declaration { get; }
    /// <summary>Position in <see cref="BoundProgram.Records"/>.</summary>
    public int Index { get; }
    public IReadOnlyList<RecordField> Fields => fields;
    internal void Add(RecordField field) => fields.Add(field);
    /// <summary>Computed after all fields are resolved (and recursion has been excluded).</summary>
    internal long CellCount { get; set; }
    public override long Cells => CellCount;
    public RecordField? Field(string name) => fields.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A field of a record: its index (the position in the record's storage) and type (a non-array type or a fixed-size array).</summary>
internal sealed record RecordField(string Name, int Index, BoundType Type, FieldDeclarator Declaration);

/// <summary>
/// An array type (§5.2): element type (never an array), rank and bounds. Fixed-size arrays have <see cref="IsFixed"/> true and their
/// constant bounds; dynamic arrays have no bounds and an unknown rank; an array parameter (<c>Name() As T</c>) has unknown fixedness
/// (<see cref="IsFixed"/> null) because it refers to the caller's array.
/// </summary>
internal sealed class ArrayType : BoundType
{
    public ArrayType(BoundType element, bool? isFixed, IReadOnlyList<(int Lower, int Upper)>? bounds)
    { Element = element; IsFixed = isFixed; Bounds = bounds; }
    public BoundType Element { get; }
    public bool? IsFixed { get; }
    public IReadOnlyList<(int Lower, int Upper)>? Bounds { get; }
    /// <summary>The rank of a fixed-size array; null when it is decided at run time.</summary>
    public int? Rank => Bounds?.Count;
    /// <summary>Elements of a fixed-size array (exact).</summary>
    public long ElementCount => Bounds is null ? 0 : Bounds.Aggregate(1L, (n, b) => checked(n * ((long)b.Upper - b.Lower + 1)));
    public override string Name => Element.Name + "()";
    public override long Cells => IsFixed == true ? ElementCount * Element.Cells : 0;
}

internal sealed class ErrorType : BoundType
{
    public static readonly ErrorType Instance = new();
    public override string Name => "?";
    public override bool IsLenient => true;
    public override long Cells => 0;
}

/// <summary>The type of an unchecked host member access (no interface description): any use is accepted, nothing is executable.</summary>
internal sealed class UncheckedType : BoundType
{
    public static readonly UncheckedType Instance = new();
    public override string Name => "unchecked";
    public override bool IsLenient => true;
    public override long Cells => 1;
}

/// <summary>The "type" of a call that returns no value.</summary>
internal sealed class VoidType : BoundType
{
    public static readonly VoidType Instance = new();
    public override string Name => "no value";
    public override long Cells => 0;
}

internal static class TypeFacts
{
    public static bool IsNumeric(this BoundType type) => type is ScalarType { IsNumeric: true };
    public static bool Is(this BoundType type, ScriptScalarType scalar) => type is ScalarType s && s.Scalar == scalar;
    public static ScriptScalarType? ScalarOf(this BoundType type) => type is ScalarType s ? s.Scalar : null;

    /// <summary>Exact type identity (§7.4 <c>ByRef</c>: "exactly the parameter's type").</summary>
    public static bool SameType(BoundType a, BoundType b) => (a, b) switch
    {
        (ScalarType x, ScalarType y) => x.Scalar == y.Scalar,
        (ObjectType x, ObjectType y) => x.SameAs(y),
        (RecordType x, RecordType y) => ReferenceEquals(x, y),
        (ArrayType x, ArrayType y) => SameType(x.Element, y.Element),
        _ => a.IsLenient || b.IsLenient,
    };

    /// <summary>The scalar type named by a type keyword.</summary>
    public static ScalarType? ScalarFromKeyword(ScriptTokenKind kind) => kind switch
    {
        ScriptTokenKind.Byte => ScalarType.Byte, ScriptTokenKind.Integer => ScalarType.Integer, ScriptTokenKind.Long => ScalarType.Long,
        ScriptTokenKind.Single => ScalarType.Single, ScriptTokenKind.Double => ScalarType.Double, ScriptTokenKind.Boolean => ScalarType.Boolean,
        ScriptTokenKind.String => ScalarType.String, _ => null,
    };

    /// <summary>A scalar type by name (interface descriptions, §10.2), ignoring ASCII case.</summary>
    public static ScalarType? ScalarFromName(string? name) => name is null ? null : Keywords.Lookup(name) is { } k ? ScalarFromKeyword(k) : null;
}
