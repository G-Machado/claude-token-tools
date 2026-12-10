using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TokenChat.Core;

/// <summary>One row of the manager's tabs.json: the manager owns the wording, TokenChat only reads it.</summary>
public sealed record ManagerTabRow(string Name, string Project, string Task, string Sid, string Topic, string Doing, string NeedsUser);

/// <summary>The whole file: when the manager last wrote it and its rows.</summary>
public sealed record ManagerTabsFile(DateTime? Updated, IReadOnlyList<ManagerTabRow> Rows);

/// <summary>What TokenChat knows of an open tab: matched to a row by sid (prefix, 8+ chars) or topic.</summary>
public sealed record LiveTab(string? Sid, string? Topic, bool Busy, string Ctx);

/// <summary>A row ready to draw: the manager's words plus live state from the open tab and the board.</summary>
public sealed record WorkerView(ManagerTabRow Row, LiveTab? Live, string? BoardStatus, string State);

/// <summary>The manager tab's worker strip: ManagerInstance/manager/tabs.json, written by the manager on every relay
/// (.tmp then replace), merged with the tabs TokenChat has open and the board's task status.</summary>
public static class ManagerTabs
{
    public static string PathIn(string managerCwd) => System.IO.Path.Combine(managerCwd, "manager", "tabs.json");

    /// <summary>The file's rows; null when it is not the contract's shape (a half-written file keeps the last good rows).</summary>
    public static ManagerTabsFile? Parse(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject j || j["rows"] is not JsonArray rows) return null;
            DateTime? updated = DateTime.TryParse(Str(j, "updated"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var u)
                ? u : null;
            var list = new List<ManagerTabRow>();
            foreach (var n in rows)
            {
                if (n is not JsonObject r) continue;
                var row = new ManagerTabRow(Str(r, "name"), Str(r, "project"), Str(r, "task"), Str(r, "sid"), Str(r, "topic"),
                    Str(r, "doing"), Str(r, "needs_user"));
                if (row.Name.Length + row.Task.Length + row.Topic.Length + row.Sid.Length > 0) list.Add(row);
            }
            return new ManagerTabsFile(updated, list);
        }
        catch (JsonException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    static string Str(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : "";

    /// <summary>The open tab a row speaks of: its sid when it has one (either is a prefix of the other, 8+ chars), else its topic.</summary>
    public static LiveTab? Match(ManagerTabRow row, IEnumerable<LiveTab> open)
    {
        var tabs = open.ToList();
        if (row.Sid.Length >= 8)
            foreach (var t in tabs)
                if (t.Sid is { Length: >= 8 } s && (s.StartsWith(row.Sid, StringComparison.OrdinalIgnoreCase)
                    || row.Sid.StartsWith(s, StringComparison.OrdinalIgnoreCase))) return t;
        if (row.Topic.Length > 0)
            foreach (var t in tabs)
                if (string.Equals(t.Topic, row.Topic, StringComparison.OrdinalIgnoreCase)) return t;
        return null;
    }

    /// <summary>topic → board status, from a task's '@topic:x' title tag or its 'topic:x' owner. A later file wins over
    /// an earlier one only when the earlier is completed (board.py; done or cancelled kept as aliases), so the open task for a topic shows.</summary>
    public static Dictionary<string, string> BoardStatus(string dir)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!Directory.Exists(dir)) return map;
            foreach (var f in Directory.EnumerateFiles(dir, "*.json"))
            {
                try
                {
                    if (JsonNode.Parse(File.ReadAllText(f)) is not JsonObject j) continue;
                    var status = Str(j, "status");
                    if (status.Length == 0) continue;
                    // by task id too: a task claimed under a session id ('@sid' owner) has no topic, so the topic key
                    // would show the topic's older task instead (seen 12-10: -29 in progress shown as -27 completed)
                    if (Str(j, "id") is { Length: > 0 } id) map["#" + id] = status;
                    foreach (var topic in Topics(Str(j, "title"), Str(j, "owner")))
                        if (!map.TryGetValue(topic, out var had) || had is "completed" or "done" or "cancelled") map[topic] = status;
                }
                catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return map;
    }

    static IEnumerable<string> Topics(string title, string owner)
    {
        const string tag = "@topic:";
        var i = title.IndexOf(tag, StringComparison.OrdinalIgnoreCase);
        if (i >= 0)
        {
            var rest = title[(i + tag.Length)..];
            var end = rest.IndexOfAny([' ', '\t', ',', ')']);
            var t = end < 0 ? rest : rest[..end];
            if (t.Length > 0) yield return t;
        }
        if (owner.StartsWith("topic:", StringComparison.OrdinalIgnoreCase) && owner.Length > 6) yield return owner[6..];
    }

    /// <summary>Each row with its open tab and board status: "working" / "idle" from the tab, "no tab" when none is open.</summary>
    public static IReadOnlyList<WorkerView> Merge(ManagerTabsFile file, IEnumerable<LiveTab> open, IReadOnlyDictionary<string, string> board)
    {
        var tabs = open.ToList();
        return file.Rows.Select(r =>
        {
            var live = Match(r, tabs);
            string? status = r.Task.Length > 0 && board.TryGetValue("#" + r.Task, out var byId) ? byId
                : r.Topic.Length > 0 && board.TryGetValue(r.Topic, out var s) ? s : null;
            return new WorkerView(r, live, status, live is null ? "no tab" : live.Busy ? "working" : "idle");
        }).ToList();
    }

    /// <summary>"updated 4m ago" for the strip's header; "" when the file has no time.</summary>
    public static string Age(DateTime? updated, DateTime now)
    {
        if (updated is not { } u) return "";
        var m = (int)Math.Max(0, (now - u).TotalMinutes);
        return m < 1 ? "updated just now" : m < 60 ? $"updated {m}m ago" : $"updated {m / 60}h {m % 60}m ago";
    }
}
