using System.Text;
using System.Text.Json.Nodes;

namespace TokenChat.Core;

/// <summary>One human title per session, the same on the tab row, the organogram, the phone and for the agents
/// (written to <see cref="SharedPath"/>, read by token-sessions --json and bin/token-title.js). Best source first:
/// the user's own name, the manager board task the session works on, Haiku's title, the checkpoint topic, the project.
/// ListAgents names (cwd slug + sid prefix) belong to the CLI and change on every handoff, so they are never shown.</summary>
public static class SessionTitle
{
    public const int MaxChars = 48;

    public static string SharedPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "session-titles.tsv");

    /// <summary>The manager board's task folder: BOARD_DIR, else the ManagerInstance project's board/tasks.</summary>
    public static string BoardDir =>
        Environment.GetEnvironmentVariable("BOARD_DIR") is { Length: > 0 } d ? d
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents", "ClaudeProjects",
                "ManagerInstance", "board", "tasks");

    public static string Pick(string? userName, string? boardTitle, string? autoTitle, string? topic, string project)
    {
        foreach (var t in (string?[])[userName, boardTitle, autoTitle, Humanise(topic)])
            if (t is { } s && s.Trim().Length > 0) return Clip(s.Trim());
        return project;
    }

    /// <summary>'tokenchat-polish' reads 'Tokenchat polish', 'release-2.0.22' reads 'Release 2.0.22'.</summary>
    public static string? Humanise(string? topic)
    {
        if (topic is not { Length: > 0 }) return null;
        var s = topic.Replace('-', ' ').Replace('_', ' ').Trim();
        while (s.Contains("  ")) s = s.Replace("  ", " ");
        return s.Length == 0 ? null : char.ToUpperInvariant(s[0]) + s[1..];
    }

    /// <summary>A board title is a sentence ('TokenChat names: one human title per tab, …'): the part before the colon names it.</summary>
    public static string ShortBoardTitle(string title)
    {
        var t = title.Trim();
        var colon = t.IndexOf(':');
        if (colon >= 8) t = t[..colon].Trim();
        return Clip(t);
    }

    static string Clip(string s) => s.Length > MaxChars ? s[..MaxChars].TrimEnd() + "…" : s;

    static readonly object Gate = new();
    static DateTime _readAt = DateTime.MinValue;
    static List<(string Owner, string Title)> _tasks = [];

    /// <summary>The short title of the open board task this session owns (owner topic:&lt;topic&gt; from a dispatch, or the
    /// sid from a claim), else null. Read at most every 30 s; a missing board is simply no title.</summary>
    public static string? Board(string? topic, string? sid, string? dir = null)
    {
        List<(string Owner, string Title)> tasks;
        lock (Gate)
        {
            if (dir is not null || DateTime.UtcNow - _readAt > TimeSpan.FromSeconds(30))
            {
                _tasks = ReadBoard(dir ?? BoardDir);
                _readAt = dir is null ? DateTime.UtcNow : DateTime.MinValue;
            }
            tasks = _tasks;
        }
        foreach (var (owner, title) in tasks)
        {
            if (topic is { Length: > 0 } && string.Equals(owner, "topic:" + topic, StringComparison.OrdinalIgnoreCase)) return title;
            if (sid is { Length: >= 8 } && owner.Length >= 8
                && (sid.StartsWith(owner, StringComparison.OrdinalIgnoreCase) || owner.StartsWith(sid, StringComparison.OrdinalIgnoreCase)))
                return title;
        }
        return null;
    }

    static List<(string, string)> ReadBoard(string dir)
    {
        var list = new List<(string, string)>();
        try
        {
            if (!Directory.Exists(dir)) return list;
            foreach (var f in Directory.EnumerateFiles(dir, "*.json"))
            {
                try
                {
                    if (JsonNode.Parse(File.ReadAllText(f)) is not JsonObject j) continue;
                    var status = j["status"]?.ToString() ?? "";
                    if (status is "done" or "cancelled" or "pending") continue;
                    if (j["owner"]?.ToString() is { Length: > 0 } owner && j["title"]?.ToString() is { Length: > 0 } title)
                        list.Add((owner, ShortBoardTitle(title)));
                }
                catch (Exception e) when (e is IOException or System.Text.Json.JsonException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return list;
    }

    public sealed record Row(string Sid, string Name, string Project, string Title);

    /// <summary>sid, ListAgents name, project, title; tab-separated, one row per open tab, replaced whole.</summary>
    public static string Format(IEnumerable<Row> rows)
    {
        var sb = new StringBuilder("# sid\tname\tproject\ttitle  (written by TokenChat; bin/token-title.js reads it)\n");
        foreach (var r in rows) sb.Append(Clean(r.Sid)).Append('\t').Append(Clean(r.Name)).Append('\t').Append(Clean(r.Project))
            .Append('\t').Append(Clean(r.Title)).Append('\n');
        return sb.ToString();
        static string Clean(string s) => s.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');
    }

    public static void Write(IEnumerable<Row> rows, string? path = null)
    {
        path ??= SharedPath;
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, Format(rows), new UTF8Encoding(false));
        File.Move(tmp, path, overwrite: true);
    }
}
