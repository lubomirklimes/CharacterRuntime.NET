using CharacterRuntime.Script.Binding;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script.Execution;

/// <summary>A designator resolved to its location and the storage unit it belongs to (§9.4).</summary>
internal readonly record struct Resolved(Location Location, StorageUnit Unit);

internal sealed partial class ScriptInstance
{
    static readonly IReadOnlyList<Slot> NoPath = [];
    VariableSymbol?[]? moduleBySlot;

    // ─────────────────────────────────────────── designators (§6.8, §7.4) ───────────────────────────────────────────

    /// <summary>
    /// Evaluates the parts of a designator that are expressions, left to right: array indexes (each completely, in source order) and a
    /// record value that is not itself a designator (a function result). Nothing is checked yet: the bounds are checked by
    /// <see cref="ResolvePath"/>, after the right-hand side of an assignment (§6.8).
    /// </summary>
    ScriptTask<IReadOnlyList<Slot>> PrepareReference(Activation act, BoundReference reference)
    {
        if (reference is BoundVariableReference or BoundWithReference) return ScriptTask<IReadOnlyList<Slot>>.FromResult(NoPath);
        return PrepareList(act, reference);
    }

    async ScriptTask<IReadOnlyList<Slot>> PrepareList(Activation act, BoundReference reference)
    {
        var path = new List<Slot>();
        await PrepareInto(act, reference, path);
        return path;
    }

    async ScriptTask PrepareInto(Activation act, BoundExpression e, List<Slot> path)
    {
        switch (e)
        {
            case BoundElementReference element:
                await PrepareInto(act, element.Array, path);
                foreach (var index in element.Indexes) path.Add(await Eval(act, index));
                break;
            case BoundFieldReference field:
                if (field.Record is BoundReference inner) await PrepareInto(act, inner, path);
                else path.Add(await Eval(act, field.Record));
                break;
        }
    }

    /// <summary>Resolves a prepared designator: error 9 for an index outside the bounds, a wrong number of indexes or an array without
    /// storage (§5.2). <paramref name="locks"/> collects the arrays whose elements the designator passes through (§5.2 locking).</summary>
    Resolved ResolvePath(Activation act, BoundReference reference, IReadOnlyList<Slot> path, List<ScriptArray>? locks)
    {
        int cursor = 0;
        return Resolve(act, reference, path, ref cursor, locks);
    }

    Resolved Resolve(Activation act, BoundExpression e, IReadOnlyList<Slot> path, ref int cursor, List<ScriptArray>? locks)
    {
        switch (e)
        {
            case BoundVariableReference v: return Variable(act.Frame, v.Variable);
            case BoundWithReference w:
                {
                    var holder = act.Frame.Withs;
                    if (holder[w.Slot].Ref is Reference r) return new Resolved(r.Location, r.Unit);
                    var location = new Location(holder, w.Slot);
                    return new Resolved(location, new StorageUnit(holder, w.Slot));
                }
            case BoundElementReference element:
                {
                    var array = Resolve(act, element.Array, path, ref cursor, locks);
                    var storage = array.Location.Slot.Array;
                    int flat = FlatIndex(storage, path, cursor, element.Indexes.Count);
                    cursor += element.Indexes.Count;
                    locks?.Add(storage);
                    return new Resolved(new Location(storage.Elements!, flat), array.Unit);
                }
            case BoundFieldReference field:
                {
                    if (field.Record is BoundReference inner)
                    {
                        var record = Resolve(act, inner, path, ref cursor, locks);
                        return new Resolved(new Location(record.Location.Slot.Record.Fields, field.Field.Index), record.Unit);
                    }
                    var value = path[cursor++].Record;
                    return new Resolved(new Location(value.Fields, field.Field.Index), new StorageUnit(value.Fields, -1));
                }
            default:
                throw new InvalidOperationException($"Not a designator: {e.GetType().Name}.");
        }
    }

    /// <summary>The location of a variable (§7.4): module and static storage, the frame, or the location a reference parameter refers to.</summary>
    Resolved Variable(Frame frame, VariableSymbol v)
    {
        switch (v.Kind)
        {
            case VariableKind.Module: return new Resolved(new Location(ModuleSlots, v.Slot), new StorageUnit(ModuleSlots, v.Slot));
            case VariableKind.Static: return new Resolved(new Location(StaticSlots, v.Slot), new StorageUnit(StaticSlots, v.Slot));
            default:
                if (v.IsReference)
                {
                    var r = (Reference)frame.Slots[v.Slot].Ref!;
                    return new Resolved(r.Location, r.Unit);
                }
                return new Resolved(new Location(frame.Slots, v.Slot), new StorageUnit(frame.Slots, v.Slot));
        }
    }

    static int FlatIndex(ScriptArray array, IReadOnlyList<Slot> path, int start, int count)
    {
        if (!array.HasStorage || array.Rank != count) throw new ScriptErrorException(ScriptErrors.SubscriptOutOfRange);
        long flat = 0;
        for (int d = 0; d < count; d++)
        {
            long index = (long)path[start + d].Value.NumericValue;
            long offset = index - array.Lower![d];
            if (offset < 0 || offset >= array.Length![d]) throw new ScriptErrorException(ScriptErrors.SubscriptOutOfRange);
            flat = flat * array.Length[d] + offset;
        }
        return (int)flat;
    }

    /// <summary>A reference to a designator for a <c>ByRef</c> or array argument or a record <c>With</c> (§7.4): evaluated once; locks
    /// the arrays it passes through until it is released.</summary>
    async ScriptTask<Reference> MakeReference(Activation act, BoundReference reference)
    {
        var path = await PrepareReference(act, reference);
        var locks = new List<ScriptArray>();
        var resolved = ResolvePath(act, reference, path, locks);
        return new Reference(resolved.Location, resolved.Unit, [.. locks]);
    }

    /// <summary>The storage unit of a variable for the write sets of §9.4 (a reference parameter: the unit it refers to).</summary>
    StorageUnit UnitOf(Frame frame, VariableSymbol v) => Variable(frame, v).Unit;

    static bool IsArrayParameter(BoundReference target) => target is BoundVariableReference { Variable: { Kind: VariableKind.Parameter } };

    // ─────────────────────────────────────────── writes with string accounting (§17.1) ───────────────────────────────────────────

    /// <summary>Writes a scalar or record value into a location, with the string data check of §17.1 (error 7 changes nothing).</summary>
    void Write(Location location, BoundType type, Slot value)
    {
        ref var slot = ref location.Slot;
        if (type is RecordType)
        {
            var target = slot.Record;
            var source = value.Record;
            if (ReferenceEquals(target, source)) return;
            Work(target.Type.Cells);
            long delta = StorageOps.Strings(source.Fields) - StorageOps.Strings(target.Fields);
            Account.Check(0, delta);
            StorageOps.CopyInto(target, source);
            Account.Apply(0, delta);
            return;
        }
        if (type.IsObject) { WriteObject(location, value.Object, isSet: true); return; }
        WriteScalar(ref slot, value.Value);
    }

    void WriteScalar(ref Slot slot, ScriptValue value)
    {
        long delta = 0;
        if (value.Type == ScriptScalarType.String) delta += ScalarText.Length(value.AsString);
        if (slot.Ref is null && slot.Value.Type == ScriptScalarType.String && slot.Value.AsString is { } old) delta -= ScalarText.Length(old);
        if (delta != 0) Account.Check(0, delta);
        slot.Value = value;
        if (delta != 0) Account.Apply(0, delta);
    }

    /// <summary>An object write (<c>Set</c>, §7.1). A <c>Set</c> of a module <c>WithEvents</c> variable — directly or through a
    /// <c>ByRef</c> parameter — rebinds its subscription (§9.5).</summary>
    void WriteObject(Location location, ScriptObject? value, bool isSet)
    {
        location.Slot.Ref = value;
        if (!isSet || !ReferenceEquals(location.Container, ModuleSlots)) return;
        moduleBySlot ??= BuildModuleIndex();
        if (moduleBySlot[location.Index] is { IsWithEvents: true } variable) Rebind(variable, value);
    }

    VariableSymbol?[] BuildModuleIndex()
    {
        var index = new VariableSymbol?[ModuleSlots.Length];
        foreach (var v in Program.ModuleVariables) index[v.Slot] = v;
        return index;
    }
}
