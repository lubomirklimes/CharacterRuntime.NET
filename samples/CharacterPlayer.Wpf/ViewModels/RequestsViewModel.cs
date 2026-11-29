using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CharacterPlayer.Wpf.Models;
using CharacterRuntime.Core;

namespace CharacterPlayer.Wpf.ViewModels;

/// <summary>
/// The request list of every loaded character (a view of the runtime's requests, not a queue of the player's own): rows are created for
/// requests the player submits (with their handles) and for requests the runtime submits itself (idle), and refreshed from the handles and
/// request events. Bounded: terminal rows are dropped first.
/// </summary>
public sealed class RequestsViewModel : ObservableObject
{
    readonly Dictionary<(int Agent, long Id), RequestRow> index = [];
    readonly ICollectionView view;
    RequestRow? selected;
    bool selectedOnly;
    CharacterAgent? filterAgent;

    public RequestsViewModel(int kept = 300)
    {
        Kept = kept;
        view = new ListCollectionView(Rows);   // owned directly (a discarded CollectionViewSource made Refresh fail intermittently)
        view.Filter = o => !selectedOnly || o is RequestRow r && ReferenceEquals(r.Agent, filterAgent);
    }
    public int Kept { get; }
    public ObservableCollection<RequestRow> Rows { get; } = [];
    public ICollectionView View => view;
    public RequestRow? Selected { get => selected; set { if (Set(ref selected, value)) RelayCommand.Refresh(); } }
    /// <summary>Show only the selected character's requests.</summary>
    public bool SelectedOnly { get => selectedOnly; set { if (Set(ref selectedOnly, value)) view.Refresh(); } }
    public void SetCharacter(CharacterAgent? agent) { filterAgent = agent; if (selectedOnly) view.Refresh(); }

    public RequestRow? Find(CharacterAgent agent, long id) => index.GetValueOrDefault((agent.Id, id));

    /// <summary>Tracks a request the player submitted.</summary>
    public RequestRow Track(AgentRequest request, string character, double now)
    {
        if (!index.TryGetValue((request.Agent.Id, request.Id), out var row))
        {
            row = new(request.Agent, character, request.Id, request.Kind, request.Name, request);
            Add(row);   // the queued time comes from RequestQueuedEvent (the scheduler's logical time)
        }
        row.Attach(request); row.Refresh();
        return row;
    }
    /// <summary>Applies a request event; creates the row for a request the runtime submitted itself. Returns whether a row changed.</summary>
    public bool Apply(CharacterAgent agent, string character, AgentEvent e)
    {
        long id = e switch
        {
            RequestQueuedEvent q => q.RequestId, RequestStartedEvent s => s.RequestId, RequestCompletedEvent c => c.RequestId,
            RequestCancelledEvent x => x.RequestId, RequestFailedEvent f => f.RequestId, _ => 0,
        };
        if (id == 0) return false;
        if (!index.TryGetValue((agent.Id, id), out var row))
        {
            if (e is not RequestQueuedEvent q) return false;
            var handle = agent.QueuedRequests.Concat(agent.ActiveRequest is { } act ? [act] : []).FirstOrDefault(r => r.Id == id);
            row = new(agent, character, id, q.Kind, q.Name, handle); Add(row);
        }
        row.Apply(e);
        return true;
    }
    public void RefreshRunning() { foreach (var row in Rows) if (!row.IsTerminal) row.Refresh(); }

    void Add(RequestRow row)
    {
        index[(row.Agent.Id, row.Id)] = row; Rows.Add(row);
        while (Rows.Count > Kept) Remove(Rows.FirstOrDefault(r => r.IsTerminal) ?? Rows[0]);
    }
    void Remove(RequestRow row) { Rows.Remove(row); index.Remove((row.Agent.Id, row.Id)); if (ReferenceEquals(selected, row)) Selected = null; }
    public void ClearFinished() { foreach (var row in Rows.Where(r => r.IsTerminal).ToArray()) Remove(row); }
    public void RemoveCharacter(CharacterAgent agent) { foreach (var row in Rows.Where(r => ReferenceEquals(r.Agent, agent)).ToArray()) Remove(row); }
}
