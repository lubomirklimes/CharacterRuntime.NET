using CharacterRuntime.Script.Binding;
using CharacterRuntime.Script.Values;

namespace CharacterRuntime.Script.Execution;

internal sealed partial class ScriptInstance
{
    const int MaxRank = 8;

    // ─────────────────────────────────────────── ReDim, Erase, array assignment (§5.2, §17.1) ───────────────────────────────────────────

    /// <summary>
    /// <c>ReDim [Preserve]</c>, item by item, with the order of checks of §5.2: (1) the bounds, left to right; (2) a locked array or a
    /// fixed-size array received as a parameter: 10; (3) rank outside 1 … 8 or an upper bound below its lower bound: 9; (4) for
    /// <c>Preserve</c>, a change other than the last upper bound: 9; (5) the per-array element limit: 7; (6) the storage limits: 7.
    /// A failing item leaves its array exactly as it was.
    /// </summary>
    async ScriptTask<Flow> ExecuteReDim(Activation act, BoundReDim r)
    {
        foreach (var item in r.Items)
        {
            var path = await PrepareReference(act, item.Target);
            var lower = new long[item.Bounds.Count];
            var upper = new long[item.Bounds.Count];
            for (int d = 0; d < lower.Length; d++)
            {
                var (lo, hi) = item.Bounds[d];
                lower[d] = lo is null ? 0 : (await Eval(act, lo)).Value.AsLong;
                upper[d] = (await Eval(act, hi)).Value.AsLong;
            }
            act.Statement = r.Id;
            var array = ResolvePath(act, item.Target, path, null).Location.Slot.Array;
            if (array.Locks > 0 || array.IsFixed) throw new ScriptErrorException(ScriptErrors.ArrayLocked);
            int rank = lower.Length;
            if (rank < 1 || rank > MaxRank) throw new ScriptErrorException(ScriptErrors.SubscriptOutOfRange);
            for (int d = 0; d < rank; d++) if (upper[d] < lower[d]) throw new ScriptErrorException(ScriptErrors.SubscriptOutOfRange);
            bool preserve = r.Preserve && array.HasStorage;
            if (preserve)
            {
                if (array.Rank != rank) throw new ScriptErrorException(ScriptErrors.SubscriptOutOfRange);
                for (int d = 0; d < rank; d++)
                    if (lower[d] != array.Lower![d] || d < rank - 1 && upper[d] != array.Upper(d)) throw new ScriptErrorException(ScriptErrors.SubscriptOutOfRange);
            }
            long count = 1;
            var length = new int[rank];
            for (int d = 0; d < rank; d++)
            {
                long n = upper[d] - lower[d] + 1;
                if (n > Limits.MaxArrayElements || count > Limits.MaxArrayElements / n) throw new ScriptErrorException(ScriptErrors.OutOfMemory);
                count *= n;
                length[d] = (int)n;
            }
            if (count > Limits.MaxArrayElements) throw new ScriptErrorException(ScriptErrors.OutOfMemory);
            long oldCells = StorageOps.Saturating(array.Elements?.Length ?? 0, array.Element.Cells);
            long newCells = StorageOps.Saturating(count, array.Element.Cells);
            Work(oldCells);   // the old storage is scanned (and copied by Preserve)
            long oldStrings = array.Elements is { } old ? StorageOps.Strings(old) : 0;
            long keptStrings = 0;
            int oldLast = 0, newLast = length[rank - 1], rows = 0;
            if (preserve)
            {
                oldLast = array.Length![rank - 1];
                rows = array.Elements!.Length / oldLast;
                int keep = Math.Min(oldLast, newLast);
                for (int row = 0; row < rows; row++)
                    for (int k = 0; k < keep; k++) keptStrings += StorageOps.Strings(array.Elements[row * oldLast + k]);
            }
            Account.Check(newCells - oldCells, keptStrings - oldStrings);
            Work(newCells);   // the new storage is allocated
            var elements = StorageOps.NewElements(array.Element, (int)count);
            if (preserve)
            {
                int keep = Math.Min(oldLast, newLast);
                for (int row = 0; row < rows; row++)
                    Array.Copy(array.Elements!, row * oldLast, elements, row * newLast, keep);
            }
            array.SetStorage([.. lower.Select(x => (int)x)], length, elements);
            Account.Apply(newCells - oldCells, keptStrings - oldStrings);
        }
        return Flow.Normal;
    }

    /// <summary><c>Erase</c> (§5.2): a locked array is error 10; a fixed-size array is reset in place (error 10 when it was received as
    /// a parameter); a dynamic array loses its storage.</summary>
    async ScriptTask<Flow> ExecuteErase(Activation act, BoundErase e)
    {
        foreach (var target in e.Targets)
        {
            var path = await PrepareReference(act, target);
            act.Statement = e.Id;
            var array = ResolvePath(act, target, path, null).Location.Slot.Array;
            if (array.Locks > 0 || array.IsFixed && IsArrayParameter(target)) throw new ScriptErrorException(ScriptErrors.ArrayLocked);
            if (array.Elements is not { } elements) continue;
            Work(StorageOps.Saturating(elements.Length, array.Element.Cells));
            long strings = StorageOps.Strings(elements);
            if (array.IsFixed)
            {
                StorageOps.Reset(elements, array.Element);
                Account.Apply(0, -strings);
            }
            else
            {
                Account.Release(StorageOps.Saturating(elements.Length, array.Element.Cells), strings);
                array.SetStorage(null, null, null);
            }
        }
        return Flow.Normal;
    }

    /// <summary>Array assignment <c>a = b</c> (§5.2): lock (10), then §17.1 (7); the target receives a copy of the source's bounds and
    /// elements (records by value, objects by reference); a source without storage leaves the target without storage.</summary>
    void AssignArray(ScriptArray target, ScriptArray source, bool targetIsParameter)
    {
        if (target.Locks > 0 || target.IsFixed) throw new ScriptErrorException(ScriptErrors.ArrayLocked);
        _ = targetIsParameter;
        if (ReferenceEquals(target, source)) return;
        long oldCells = StorageOps.Saturating(target.Elements?.Length ?? 0, target.Element.Cells);
        long newCells = StorageOps.Saturating(source.Elements?.Length ?? 0, source.Element.Cells);
        Work(oldCells);
        Work(newCells);
        long oldStrings = target.Elements is { } t ? StorageOps.Strings(t) : 0;
        long newStrings = source.Elements is { } s ? StorageOps.Strings(s) : 0;
        Account.Check(newCells - oldCells, newStrings - oldStrings);
        if (source.Elements is { } elements) target.SetStorage((int[])source.Lower!.Clone(), (int[])source.Length!.Clone(), StorageOps.CloneElements(elements));
        else target.SetStorage(null, null, null);
        Account.Apply(newCells - oldCells, newStrings - oldStrings);
    }
}
