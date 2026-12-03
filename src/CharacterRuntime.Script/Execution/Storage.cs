using CharacterRuntime.Script.Binding;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script.Execution;

// Interpreter-managed storage (CharacterScript.md §7.4 "Representation", §5.2, §5.3, §17.1). Every storage cell is one Slot: a scalar
// value, or an object handle, or — for the locations that own compound storage — the record or the array variable it holds. Slots live
// in containers (module storage, static storage, frames, array storage, record fields); a location is a container and an index. There
// are no native addresses: a reference is a Location plus the storage unit it belongs to and the arrays it locks.

/// <summary>One value or storage cell: <see cref="Value"/> for scalars; <see cref="Ref"/> holds a <see cref="ScriptObject"/> (or null
/// for <c>Nothing</c>), a <see cref="ScriptRecord"/>, a <see cref="ScriptArray"/>, or in a reference parameter's frame slot the
/// <see cref="Reference"/> it follows.</summary>
internal struct Slot
{
    public ScriptValue Value;
    public object? Ref;
    public static Slot Of(ScriptValue value) => new() { Value = value };
    public static Slot OfObject(ScriptObject? value) => new() { Ref = value };
    public readonly ScriptObject? Object => (ScriptObject?)Ref;
    public readonly ScriptRecord Record => (ScriptRecord)Ref!;
    public readonly ScriptArray Array => (ScriptArray)Ref!;
}

/// <summary>A location: a slot of a container (§7.4 "Representation").</summary>
internal readonly struct Location(Slot[] container, int index)
{
    public Slot[] Container { get; } = container;
    public int Index { get; } = index;
    public ref Slot Slot => ref Container[Index];
}

/// <summary>A storage unit of §9.4 (a root variable's location: a module or static slot, or a frame slot), compared by identity.</summary>
internal readonly record struct StorageUnit(Slot[] Container, int Index)
{
    public bool Equals(StorageUnit other) => ReferenceEquals(Container, other.Container) && Index == other.Index;
    public override int GetHashCode() => HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Container), Index);
}

/// <summary>A record value (§5.3): its fields in declaration order. A record belongs to exactly one location; assignment copies field
/// by field into the target's own record, so references to its fields stay valid.</summary>
internal sealed class ScriptRecord(RecordType type, Slot[] fields)
{
    public RecordType Type { get; } = type;
    public Slot[] Fields { get; } = fields;
}

/// <summary>An array variable (§5.2): fixed-size (storage from the start) or dynamic (storage after <c>ReDim</c>). Element indexes are
/// flattened; the layout is not observable. <see cref="Locks"/> counts the live references into its elements.</summary>
internal sealed class ScriptArray(BoundType element, bool isFixed)
{
    public BoundType Element { get; } = element;
    public bool IsFixed { get; } = isFixed;
    public int[]? Lower { get; private set; }
    public int[]? Length { get; private set; }
    public Slot[]? Elements { get; private set; }
    public int Locks { get; set; }
    public bool HasStorage => Elements is not null;
    public int Rank => Lower?.Length ?? 0;
    public int Upper(int dimension) => (int)((long)Lower![dimension] + Length![dimension] - 1);

    public void SetStorage(int[]? lower, int[]? length, Slot[]? elements) { Lower = lower; Length = length; Elements = elements; }
}

/// <summary>
/// A reference (§7.4): the location a <c>ByRef</c> or array parameter (or a record <c>With</c>) refers to, the storage unit it belongs to
/// (for the <c>Parallel</c> write sets, §9.4) and the arrays it locks while alive (§5.2: an element or a field of an element). Locks are
/// taken when the reference is created and released exactly once by <see cref="Release"/>.
/// </summary>
internal sealed class Reference
{
    readonly ScriptArray[] locks;
    bool released;

    public Reference(Location location, StorageUnit unit, ScriptArray[] locks)
    {
        Location = location; Unit = unit; this.locks = locks;
        foreach (var a in locks) a.Locks++;
    }

    public Location Location { get; }
    public StorageUnit Unit { get; }

    /// <summary>A new reference to the same location (passing a reference parameter on, §7.4), with its own locks.</summary>
    public Reference Clone() => new(Location, Unit, locks);

    public void Release()
    {
        if (released) return;
        released = true;
        foreach (var a in locks) a.Locks--;
    }
}

/// <summary>Default values, copies and the accounting walks of §17.1.</summary>
internal static class StorageOps
{
    /// <summary>The default-initialized storage of a type (§5.1): 0, False, "", Nothing; records and fixed-size arrays recursively; a
    /// dynamic array without storage.</summary>
    public static Slot Default(BoundType type) => type switch
    {
        ScalarType s => Slot.Of(ScriptValue.Default(s.Scalar)),
        RecordType r => new Slot { Ref = NewRecord(r) },
        ArrayType a => new Slot { Ref = NewArray(a) },
        _ => default,
    };

    public static ScriptRecord NewRecord(RecordType type)
    {
        var fields = new Slot[type.Fields.Count];
        for (int i = 0; i < fields.Length; i++) fields[i] = Default(type.Fields[i].Type);
        return new ScriptRecord(type, fields);
    }

    static ScriptArray NewArray(ArrayType type)
    {
        var array = new ScriptArray(type.Element, type.IsFixed == true);
        if (type.IsFixed == true && type.Bounds is { } bounds)
        {
            var lower = bounds.Select(b => b.Lower).ToArray();
            var length = bounds.Select(b => (int)((long)b.Upper - b.Lower + 1)).ToArray();
            array.SetStorage(lower, length, NewElements(type.Element, checked((int)type.ElementCount)));
        }
        return array;
    }

    public static Slot[] NewElements(BoundType element, int count)
    {
        var elements = new Slot[count];
        if (element is ScalarType s)
        {
            var value = ScriptValue.Default(s.Scalar);
            for (int i = 0; i < count; i++) elements[i].Value = value;
        }
        else if (element is not ObjectType) for (int i = 0; i < count; i++) elements[i] = Default(element);
        return elements;
    }

    /// <summary>The string data (§17.1) held by a slot, recursively: the scalar values of its strings.</summary>
    public static long Strings(in Slot slot)
    {
        switch (slot.Ref)
        {
            case ScriptRecord r: return Strings(r.Fields);
            case ScriptArray a: return a.Elements is null ? 0 : Strings(a.Elements);
            case null: return slot.Value.Type == ScriptScalarType.String ? ScalarText.Length(slot.Value.AsString) : 0;
            default: return 0;
        }
    }

    public static long Strings(Slot[] slots)
    {
        long total = 0;
        foreach (ref readonly var s in slots.AsSpan()) total += Strings(s);
        return total;
    }

    /// <summary>The storage cells (§17.1) of the current contents of a slot of the given type (a dynamic array: its current storage).</summary>
    public static long Cells(BoundType type, in Slot slot) => type switch
    {
        ArrayType a => slot.Ref is ScriptArray { Elements: { } e } ? Saturating(e.Length, a.Element.Cells) : 0,
        _ => type.Cells,
    };

    public static long Saturating(long a, long b) => a == 0 || b == 0 ? 0 : a > long.MaxValue / b ? long.MaxValue : a * b;

    /// <summary>Copies a record value into an existing record of the same type (§5.3: by value, recursively; object fields copy the
    /// reference; fixed-size array fields copy their elements). The caller has accounted for the string data.</summary>
    public static void CopyInto(ScriptRecord target, ScriptRecord source)
    {
        if (ReferenceEquals(target, source)) return;
        for (int i = 0; i < target.Fields.Length; i++) CopySlotInto(ref target.Fields[i], source.Fields[i]);
    }

    static void CopySlotInto(ref Slot target, in Slot source)
    {
        switch (target.Ref)
        {
            case ScriptRecord r: CopyInto(r, source.Record); break;
            case ScriptArray a:
                {
                    var from = source.Array.Elements!;
                    var to = a.Elements!;
                    for (int i = 0; i < to.Length; i++) CopySlotInto(ref to[i], from[i]);
                    break;
                }
            default: target = source; break;
        }
    }

    /// <summary>A detached deep copy of a slot's contents (array assignment, temporaries, function results).</summary>
    public static Slot Clone(in Slot source) => source.Ref switch
    {
        ScriptRecord r => new Slot { Ref = CloneRecord(r) },
        ScriptArray a => new Slot { Ref = CloneArray(a) },
        _ => source,
    };

    public static ScriptRecord CloneRecord(ScriptRecord r)
    {
        var fields = new Slot[r.Fields.Length];
        for (int i = 0; i < fields.Length; i++) fields[i] = Clone(r.Fields[i]);
        return new ScriptRecord(r.Type, fields);
    }

    static ScriptArray CloneArray(ScriptArray a)
    {
        var copy = new ScriptArray(a.Element, a.IsFixed);
        if (a.Elements is { } e) copy.SetStorage((int[])a.Lower!.Clone(), (int[])a.Length!.Clone(), CloneElements(e));
        return copy;
    }

    public static Slot[] CloneElements(Slot[] elements)
    {
        var copy = new Slot[elements.Length];
        for (int i = 0; i < copy.Length; i++) copy[i] = Clone(elements[i]);
        return copy;
    }

    /// <summary>Resets every element of an array storage to its default, in place (fixed-size <c>Erase</c>, §5.2).</summary>
    public static void Reset(Slot[] elements, BoundType element)
    {
        for (int i = 0; i < elements.Length; i++) ResetSlot(ref elements[i], element);
    }

    static void ResetSlot(ref Slot slot, BoundType type)
    {
        switch (slot.Ref)
        {
            case ScriptRecord r:
                for (int i = 0; i < r.Fields.Length; i++) ResetSlot(ref r.Fields[i], r.Type.Fields[i].Type);
                break;
            case ScriptArray a when a.Elements is { } e: Reset(e, a.Element); break;
            default: slot = Default(type); break;
        }
    }

    /// <summary>Replaces every reference to <paramref name="target"/> in the slots by <c>Nothing</c> (§8.2 <c>Unload</c>), recursively.</summary>
    public static void ClearObject(Slot[] slots, ScriptObject target, Action<Slot[], int>? cleared = null)
    {
        for (int i = 0; i < slots.Length; i++)
        {
            switch (slots[i].Ref)
            {
                case ScriptObject o when ReferenceEquals(o, target): slots[i].Ref = null; cleared?.Invoke(slots, i); break;
                case ScriptRecord r: ClearObject(r.Fields, target); break;
                case ScriptArray { Elements: { } e }: ClearObject(e, target); break;
            }
        }
    }
}

/// <summary>The two exact counts of §17.1 (storage cells and string data) of one instance, checked against its limits. Every failing
/// allocation or write is error 7 and changes nothing (the caller checks before it writes).</summary>
internal sealed class StorageAccount(ScriptLimits limits)
{
    public long Cells { get; private set; }
    public long StringData { get; private set; }
    public ScriptLimits Limits { get; } = limits;

    /// <summary>Allocates cells and the string data of their initial values, or raises error 7.</summary>
    public void Allocate(long cells, long strings)
    {
        if (cells > Limits.MaxStorageCells - Cells || strings > Limits.MaxStringData - StringData) throw new ScriptErrorException(ScriptErrors.OutOfMemory);
        Cells += cells; StringData += strings;
    }

    /// <summary>Checks that the counts can change by the deltas (after a release of the old storage), or raises error 7.</summary>
    public void Check(long cellDelta, long stringDelta)
    {
        if (cellDelta > Limits.MaxStorageCells - Cells || stringDelta > Limits.MaxStringData - StringData) throw new ScriptErrorException(ScriptErrors.OutOfMemory);
    }

    public void Apply(long cellDelta, long stringDelta) { if (closed) return; Cells += cellDelta; StringData += stringDelta; }

    public void Release(long cells, long strings) { if (closed) return; Cells -= cells; StringData -= strings; }

    bool closed;

    /// <summary>Disposal (§17.1 "End, disposal: release everything"): the counts are zero from now on.</summary>
    public void Close() { closed = true; Cells = 0; StringData = 0; }
}
