using System.Text.Json;
using System.Text.Json.Nodes;

namespace TokenChat.Core;

/// <summary>One board task waiting to be done: its plain title (no '@topic:' tag) and its state as board.py state() gives it.</summary>
public sealed record QueuedTask(string Id, string Project, string Title, string State, string Created);

/// <summary>One row of the organogram page's task table (BoardQueue.All): Owner is 'topic:x' shown as x, Updated the board's
/// 'yyyy-MM-dd HH:mm' stamp, BlockedBy the blockers not yet completed, NeedsUser what the user has to do ("" for nothing).</summary>
public sealed record BoardTask(string Id, string Project, string Title, string State, string Owner, string Updated,
    string[] BlockedBy, string NeedsUser, string Brief = "", string Plan = "", string Summary = "");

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

    /// <summary>Raised (on a pool thread, 300 ms after the last write) when a board/tasks/*.json file changes once
    /// Watch has started; the caches are already dropped, so the next Board/For reads the new state.</summary>
    public static event Action? Changed;

    static FileSystemWatcher? _watcher;
    static Timer? _debounce;

    /// <summary>Watch the board folder (default SessionTitle.BoardDir): any create/change/rename/delete of a *.json
    /// drops both caches and raises Changed, debounced 300 ms (board.py writes via a temp file + rename). Idempotent
    /// per folder; a missing folder is not watched and returns false.</summary>
    public static bool Watch(string? dir = null)
    {
        dir ??= SessionTitle.BoardDir;
        lock (Gate)
        {
            if (_watcher is not null && string.Equals(_watcher.Path, dir, StringComparison.OrdinalIgnoreCase)) return true;
            _watcher?.Dispose();
            _watcher = null;
            if (!Directory.Exists(dir)) return false;
            _debounce ??= new Timer(_ => Fire());
            var w = new FileSystemWatcher(dir, "*.json")
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            FileSystemEventHandler h = (_, _) => Poke();
            w.Changed += h; w.Created += h; w.Deleted += h;
            w.Renamed += (_, _) => Poke();
            w.Error += (_, _) => Poke();
            w.EnableRaisingEvents = true;
            _watcher = w;
            return true;
        }
    }

    static void Poke() { lock (Gate) _debounce?.Change(300, Timeout.Infinite); }

    static void Fire()
    {
        Invalidate();
        Changed?.Invoke();
    }

    /// <summary>Drop both 30 s caches: the next Board/For reads the folder.</summary>
    public static void Invalidate()
    {
        lock (Gate) { _readAt = DateTime.MinValue; _boardAt = DateTime.MinValue; }
    }

    static List<BoardTask> _board = [];
    static DateTime _boardAt = DateTime.MinValue;

    /// <summary>The organogram page's task table: every project's open tasks and today's finished ones. Read at most
    /// every 30 s, as For is.</summary>
    public static IReadOnlyList<BoardTask> Board(string? dir = null)
    {
        lock (Gate)
        {
            if (dir is not null || DateTime.UtcNow - _boardAt > TimeSpan.FromSeconds(30))
            {
                _board = All(dir ?? SessionTitle.BoardDir, DateTime.Now);
                _boardAt = dir is null ? DateTime.UtcNow : DateTime.MinValue;
            }
            return _board;
        }
    }

    /// <summary>Every task worth a row: plan_review, in_progress, ready, blocked, then completed when its 'updated' is
    /// <paramref name="now"/>'s day (finished tasks: today only, decided 12-09). Most recently updated first in each.</summary>
    public static List<BoardTask> All(string dir, DateTime now)
    {
        var all = Load(dir);
        var today = now.ToString("yyyy-MM-dd");
        var list = new List<BoardTask>();
        foreach (var (id, (j, status)) in all)
        {
            var state = State(status, j, all);
            var updated = Str(j, "updated") is { Length: > 0 } u ? u : Str(j, "created");
            if (state == "completed" ? !updated.StartsWith(today, StringComparison.Ordinal)
                : state is not ("ready" or "blocked" or "plan_review" or "in_progress")) continue;
            var deps = j["blocked_by"] is JsonArray a
                ? a.OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var s) ? s : null)
                    .Where(s => s is { Length: > 0 } && (!all.TryGetValue(s, out var t) || t.Status != "completed")).Select(s => s!).ToArray()
                : [];
            list.Add(new BoardTask(id, Str(j, "project"), Plain(Str(j, "title")), state, Owner(Str(j, "owner")), updated, deps,
                state == "plan_review" ? "approve plan" : "", Str(j, "brief"), Str(j, "plan"), Str(j, "summary")));
        }
        return list.OrderBy(t => BoardRank(t.State)).ThenByDescending(t => t.Updated, StringComparer.Ordinal)
            .ThenBy(t => t.Id, StringComparer.Ordinal).ToList();
    }

    static int BoardRank(string state) => state switch
    {
        "plan_review" => 0, "in_progress" => 1, "ready" => 2, "blocked" => 3, _ => 4,
    };

    /// <summary>'topic:x' is shown as x; a session id or a name stays as it is.</summary>
    public static string Owner(string owner) =>
        owner.StartsWith("topic:", StringComparison.OrdinalIgnoreCase) ? owner[6..] : owner;

    /// <summary>"12m", "3h", "2d" since a board 'yyyy-MM-dd HH:mm' stamp; "" when it does not parse.</summary>
    public static string Age(string stamp, DateTime now)
    {
        if (!DateTime.TryParseExact(stamp, ["yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd"],
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var at)) return "";
        var d = now - at;
        return d.TotalMinutes < 1 ? "now" : d.TotalHours < 1 ? $"{(int)d.TotalMinutes}m" : d.TotalDays < 1 ? $"{(int)d.TotalHours}h" : $"{(int)d.TotalDays}d";
    }

    public static List<QueuedTask> Read(string dir)
    {
        var all = Load(dir);
        var list = new List<QueuedTask>();
        foreach (var (id, (j, status)) in all)
        {
            var state = State(status, j, all);
            if (state is not ("ready" or "blocked" or "plan_review")) continue;
            list.Add(new QueuedTask(id, Str(j, "project"), Plain(Str(j, "title")), state, Str(j, "created")));
        }
        return list.OrderBy(t => Rank(t.State)).ThenBy(t => t.Created, StringComparer.Ordinal).ThenBy(t => t.Id, StringComparer.Ordinal).ToList();
    }

    static Dictionary<string, (JsonObject J, string Status)> Load(string dir)
    {
        var all = new Dictionary<string, (JsonObject J, string Status)>(StringComparer.Ordinal);
        try
        {
            if (!Directory.Exists(dir)) return all;
            foreach (var f in Directory.EnumerateFiles(dir, "*.json"))
                try
                {
                    if (JsonNode.Parse(File.ReadAllText(f)) is JsonObject j && Str(j, "id") is { Length: > 0 } id)
                        all[id] = (j, Str(j, "status"));
                }
                catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return all;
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
