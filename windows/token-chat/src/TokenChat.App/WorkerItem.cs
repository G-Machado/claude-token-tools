using TokenChat.Core;

namespace TokenChat.App;

/// <summary>A row of the manager tab's worker strip: the manager's words (name, task, doing, needs) and the live state of
/// the tab it speaks of, which "open" focuses. Equal rows compare equal, so an unchanged refresh redraws nothing.</summary>
public sealed record WorkerItem(string Name, string Project, string Task, string Doing, string NeedsUser, string State,
    string Status, string Ctx, SessionTab? Tab, TabHealth? Health = null)
{
    public bool HasNeeds => NeedsUser.Length > 0;
    public bool CanOpen => Tab is not null;

    /// <summary>"working · in_progress": the tab's state, then the board's.</summary>
    public string Meta => Status.Length > 0 ? $"{State} · {Status}" : State;

    public static WorkerItem From(WorkerView v, SessionTab? tab)
    {
        var r = v.Row;
        var name = r.Name.Length > 0 ? r.Name : tab?.DisplayTitle is { Length: > 0 } t ? t : SessionTitle.Humanise(r.Topic) ?? "(unnamed)";
        return new WorkerItem(name, r.Project, r.Task, r.Doing, r.NeedsUser, v.State, v.BoardStatus ?? "", v.Live?.Ctx ?? "", tab, v.Health);
    }
}
