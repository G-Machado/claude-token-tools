using System.Text.Json;
using System.Text.Json.Nodes;

namespace TokenChat.Core;

/// <summary>One board task waiting to be done: its plain title (no '@topic:' tag) and its state as board.py state() gives it.</summary>
public sealed record QueuedTask(string Id, string Project, string Title, string State, string Created);

/// <summary>The board's queued tasks (board/tasks/*.json in ManagerInstance): pending (shown as ready or blocked, as
/// board.py:149 state() computes it) and plan_review. In-progress and completed tasks are not queued.</summary>
public static class BoardQueue
{
    static readonly object Gate = new();
    static List<QueuedTask> _tasks = [];
    static DateTime _readAt = DateTime.MinValue;

    /// <summary>Queued tasks of a project (folder name, any case): plan_review first, then ready, then blocked, oldest
    /// first within each. Read at most every 30 s; a missing board is no tasks.</summary>
    public static IReadOnlyList<QueuedTask> For(string project, string? dir = null)
    {
        List<QueuedTask> tasks;
        lock (Gate)
        {
            if (dir is not null || DateTime.UtcNow - _readAt > TimeSpan.FromSeconds(30))
            {
                _tasks = Read(dir ?? SessionTitle.BoardDir);
                _readAt = dir is null ? DateTime.UtcNow : DateTime.MinValue;
            }
            tasks = _tasks;
        }
        return tasks.Where(t => string.Equals(t.Project, project, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public static List<QueuedTask> Read(string dir)
    {
        var all = new Dictionary<string, (JsonObject J, string Status)>(StringComparer.Ordinal);
        try
        {
            if (!Directory.Exists(dir)) return [];
            foreach (var f in Directory.EnumerateFiles(dir, "*.json"))
                try
                {
                    if (JsonNode.Parse(File.ReadAllText(f)) is JsonObject j && Str(j, "id") is { Length: > 0 } id)
                        all[id] = (j, Str(j, "status"));
                }
                catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }

        var list = new List<QueuedTask>();
        foreach (var (id, (j, status)) in all)
        {
            var state = State(status, j, all);
            if (state is not ("ready" or "blocked" or "plan_review")) continue;
            list.Add(new QueuedTask(id, Str(j, "project"), Plain(Str(j, "title")), state, Str(j, "created")));
        }
        return list.OrderBy(t => Rank(t.State)).ThenBy(t => t.Created, StringComparer.Ordinal).ThenBy(t => t.Id, StringComparer.Ordinal).ToList();
    }

    /// <summary>board.py state(): pending with a blocker that is not completed is blocked; plain pending is ready.</summary>
    static string State(string status, JsonObject j, Dictionary<string, (JsonObject J, string Status)> all)
    {
        if (status != "pending") return status;
        if (j["blocked_by"] is JsonArray deps)
            foreach (var d in deps)
                if (d is JsonValue v && v.TryGetValue<string>(out var b) && (!all.TryGetValue(b, out var t) || t.Status != "completed"))
                    return "blocked";
        return "ready";
    }

    static int Rank(string state) => state switch { "plan_review" => 0, "ready" => 1, _ => 2 };

    /// <summary>The title without its '@topic:x' tag.</summary>
    public static string Plain(string title)
    {
        var i = title.IndexOf("@topic:", StringComparison.OrdinalIgnoreCase);
        if (i < 0) return title.Trim();
        var end = title.IndexOfAny([' ', '\t', ',', ')'], i);
        return (title[..i] + (end < 0 ? "" : title[end..])).Replace("  ", " ").Trim();
    }

    static string Str(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "";
}
