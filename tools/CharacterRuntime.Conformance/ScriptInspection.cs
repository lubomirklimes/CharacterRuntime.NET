using CharacterRuntime.Core;
using CharacterRuntime.Script;
using static CharacterRuntime.Conformance.Canonical;
using Input = System.Collections.Generic.IReadOnlyDictionary<string, object?>;

namespace CharacterRuntime.Conformance;

/// <summary>
/// The <c>debugInspect</c> step of <c>script-run</c> (Conformance.md §13.5 <i>Inspection</i>): records the execution contexts, the
/// frames of the requested contexts, the module variables and pages of array elements through the public inspection operations of
/// CS §16.6, in canonical form. It only reads; the run continues exactly as without the step.
/// </summary>
static class ScriptInspection
{
    public static SortedDictionary<string, object?> Record(int index, ScriptHostInstance instance, Input step, Func<CharacterAgent, string> agentName)
    {
        foreach (string key in step.Keys)
            if (key is not ("op" or "instance" or "frames" or "module" or "elements")) throw new ConformanceException("fixture", "Unknown debugInspect member: " + key);
        var contexts = instance.GetExecutionContexts();
        var frames = new List<object?>();
        foreach (var request in In.ListOrEmpty(step, "frames").Cast<Input>())
        {
            var context = Find(contexts, request);
            frames.Add(Obj(("execution", In.Int(request, "execution")), ("branch", Path(request)),
                ("frames", context is null ? new List<object?>() : ListOf(instance.Frames(context).Select(f => Obj(
                    ("procedure", f.Procedure), ("statement", (long)f.Statement), ("variables", Variables(f.Variables, agentName))))))));
        }
        object? module = In.Flag(step, "module") ? Variables(instance.ModuleVariables(includeElements: false), agentName) : null;
        var elements = new List<object?>();
        foreach (var request in In.ListOrEmpty(step, "elements").Cast<Input>())
        {
            ScriptDebugVariable? variable;
            if (request.ContainsKey("execution"))
            {
                var context = Find(contexts, request) ?? throw new ConformanceException("fixture", "An element page names a context that does not exist.");
                var frame = instance.Frames(context)[(int)In.Int(request, "frame", 0)];
                variable = frame.Variables.FirstOrDefault(v => v.Name == In.Text(request, "variable"));
            }
            else variable = instance.ModuleVariables(includeElements: false).FirstOrDefault(v => v.Name == In.Text(request, "variable"));
            foreach (var field in In.ListOrEmpty(request, "fields").Cast<string>()) variable = variable?.Children?.FirstOrDefault(c => c.Name == field);
            if (variable?.Array is null) throw new ConformanceException("fixture", "An element page names a variable that is not an array.");
            elements.Add(Variables(instance.GetArrayElements(variable, In.Int(request, "start", 0), (int)In.Int(request, "count")), agentName));
        }
        return Obj(("step", (long)index), ("suspended", instance.IsSuspended), ("suspendPending", instance.IsSuspendPending),
            ("contexts", ListOf(contexts.Select(c => Context(c)))), ("frames", frames), ("module", module), ("elements", elements));
    }

    static List<object?> Path(Input request) => ListOf(In.ListOrEmpty(request, "branch").Select(b => (object?)(long)b!));

    static ScriptExecutionContext? Find(IReadOnlyList<ScriptExecutionContext> contexts, Input request)
    {
        long execution = In.Int(request, "execution");
        var branch = In.ListOrEmpty(request, "branch").Select(b => (int)(long)b!).ToList();
        return contexts.FirstOrDefault(c => c.Execution.Id == execution && c.Branch.SequenceEqual(branch));
    }

    static SortedDictionary<string, object?> Context(ScriptExecutionContext c) => Obj(
        ("execution", (long)c.Execution.Id), ("branch", ListOf(c.Branch.Select(b => (object?)(long)b))),
        ("kind", c.Kind switch { ScriptContextKind.Execution => "execution", ScriptContextKind.Handler => "handler", _ => "branch" }),
        ("parent", c.Parent is { } p ? ListOf(p.Select(b => (object?)(long)b)) : null),
        ("parallel", c.Parallel is { } par ? Obj(("statement", (long)par.Statement), ("any", par.IsAny), ("index", (long)par.Position)) : null),
        ("state", Kebab(c.State.ToString())),
        ("wait", c.Wait == ScriptContextWait.None ? null : Kebab(c.Wait.ToString())),
        ("until", c.WakeTimeMs is { } until ? Milli(until) : null),
        ("procedure", c.Procedure), ("statement", (long?)c.Statement), ("suspension", c.IsSuspension),
        ("callStack", ListOf(c.CallStack.Select(f => Obj(("procedure", f.Procedure), ("statement", (long?)f.Statement))))));

    internal static string Kebab(string pascal)
    {
        var b = new System.Text.StringBuilder();
        foreach (char ch in pascal)
        {
            if (char.IsUpper(ch) && b.Length > 0) b.Append('-');
            b.Append(char.ToLowerInvariant(ch));
        }
        return b.ToString();
    }

    static List<object?> Variables(IEnumerable<ScriptDebugVariable> variables, Func<CharacterAgent, string> agentName) =>
        ListOf(variables.Select(v => Variable(v, agentName)));

    static SortedDictionary<string, object?> Variable(ScriptDebugVariable v, Func<CharacterAgent, string> agentName) => Obj(
        ("name", v.Name), ("type", v.Type), ("category", Kebab(v.Category.ToString())),
        ("passing", v.Passing switch { ScriptParameterPassing.ByVal => "ByVal", ScriptParameterPassing.ByRef => "ByRef", ScriptParameterPassing.Array => "array", _ => null }),
        ("withEvents", v.IsWithEvents),
        ("line", v.Declaration is { } d ? (long)d.StartLine : null), ("column", v.Declaration is { } d2 ? (long)d2.StartColumn : null),
        ("value", Value(v, agentName)));

    static object? Value(ScriptDebugVariable v, Func<CharacterAgent, string> agentName)
    {
        if (v.Array is { } a)
            return Obj(("array", Obj(("elementType", a.ElementType), ("allocated", a.IsAllocated), ("fixed", a.IsFixed), ("rank", (long)a.Rank),
                ("bounds", a.IsAllocated ? ListOf(a.Bounds.Select(b => (object?)List((long)b.Lower, (long)b.Upper))) : null), ("count", a.Count))));
        if (v.Value is { } scalar) return TypedValues.ToTyped(scalar);
        if (v.Children is { } fields) return Obj(("fields", Variables(fields, agentName)));
        return v.ObjectKind switch
        {
            ScriptObjectKind.Character => Obj(("character", agentName(v.Agent!))),
            ScriptObjectKind.Resource => Obj(("resource", v.Object)),
            ScriptObjectKind.HostObject => Obj(("hostObject", v.Object)),
            _ => null,
        };
    }
}
