using CharacterRuntime.Acs;
namespace CharacterRuntime.Core;

public enum StateSelectionPolicy { FirstUsable, SeededChoice }
public sealed record StateSelection(string StateName, string? AnimationName, IReadOnlyList<string> Candidates, string Diagnostic);

/// <summary>Explicit state preview, not a native idle/show/hide/speech host scheduler.</summary>
public sealed class StateCatalog
{
    readonly KeyValuePair<string,string[]>[] states;
    readonly string[] animations;
    readonly Func<int,int> choose;
    public IReadOnlyList<string> Names => Array.AsReadOnly(states.Select(s=>s.Key).ToArray());
    public StateCatalog(IEnumerable<KeyValuePair<string,string[]>> source, IEnumerable<string> animationNames, Func<int,int>? choose = null)
    {
        states=source.Select(s=>new KeyValuePair<string,string[]>(s.Key,s.Value.ToArray())).ToArray();
        animations=animationNames.ToArray(); var rng=new AgentRandom(0); this.choose=choose??rng.NextInt;
    }
    public StateSelection Select(string name, StateSelectionPolicy policy = StateSelectionPolicy.FirstUsable)
    {
        var matches=states.Where(s=>s.Key.Equals(name,StringComparison.OrdinalIgnoreCase)).ToArray();
        if(matches.Length!=1)return new(name,null,[],matches.Length==0?"Unknown state.":"Ambiguous state name.");
        var state=matches[0]; var valid=new List<string>();var invalid=new List<string>();
        foreach(string candidate in state.Value)
        {
            var found=animations.Where(a=>a.Equals(candidate,StringComparison.OrdinalIgnoreCase)).ToArray();
            if(found.Length==1)valid.Add(found[0]);else invalid.Add(candidate);
        }
        if(valid.Count==0)return new(state.Key,null,[],"State has no usable animation references.");
        int index=policy==StateSelectionPolicy.FirstUsable?0:choose(valid.Count);
        if(index<0||index>=valid.Count)throw new ArgumentOutOfRangeException(nameof(choose));
        return new(state.Key,valid[index],valid.AsReadOnly(),invalid.Count==0?"": "Ignored invalid references: "+string.Join(", ",invalid));
    }
    public static long Dispatch(AnimationScheduler scheduler, StateSelection selection, double now)
    {
        if(selection.AnimationName==null)throw new ArgumentException(selection.Diagnostic,nameof(selection));
        return scheduler.Request(selection.AnimationName,now,interrupt:true,stateName:selection.StateName);
    }
}
