using System.Text.Json;
using System.Text.Json.Nodes;

namespace TokenChat.Core;

/// <summary>~/.claude/tokenchat-manager.json: the manager session TokenChat keeps open in a pinned tab. Live keeps its cache
/// warm (token-master.js on --live); Wrap and Ingest let the app submit /wrap and /ingest into it when its inbox asks.</summary>
public sealed record ManagerConfig(string Cwd, string Prompt = "/manager", bool Live = true, bool Wrap = true, bool Ingest = true,
    int IngestAt = 10)
{
    public static readonly string DefaultPath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "tokenchat-manager.json");

    /// <summary>Null when there is no file, it will not parse, or it names no cwd: no manager tab then.</summary>
    public static ManagerConfig? Load(string path)
    {
        try { return File.Exists(path) ? Parse(File.ReadAllText(path)) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Absent keys take their defaults (all on); a wrong type counts as absent.</summary>
    public static ManagerConfig? Parse(string json)
    {
        JsonObject? o;
        try { o = JsonNode.Parse(json) as JsonObject; }
        catch (JsonException) { return null; }
        if (o?["cwd"] is not JsonValue cv || !cv.TryGetValue(out string? cwd) || string.IsNullOrWhiteSpace(cwd)) return null;
        static bool B(JsonNode? n, bool d) => n is JsonValue v && v.TryGetValue(out bool b) ? b : d;
        var prompt = o["prompt"] is JsonValue pv && pv.TryGetValue(out string? p) && !string.IsNullOrWhiteSpace(p) ? p : "/manager";
        var at = o["ingestAt"] is JsonValue iv && iv.TryGetValue(out int i) && i > 0 ? i : 10;
        // C:/x and C:\x\ open the same folder; tabs, groups and restore compare the full form
        try { cwd = Path.TrimEndingDirectorySeparator(Path.GetFullPath(cwd)); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
        return new ManagerConfig(cwd, prompt, B(o["live"], true), B(o["wrap"], true), B(o["ingest"], true), at);
    }

    /// <summary>The cwd's folder name: the project part of its checkpoint name (&lt;project&gt;.manager.md).</summary>
    public string Project => Path.GetFileName(Path.TrimEndingDirectorySeparator(Cwd));
    public string Checkpoint => Project + ".manager.md";
    public string Inbox => Path.Combine(Cwd, "inbox");
    public string WrapRequest => Path.Combine(Inbox, "WRAP-REQUEST.md");
}

/// <summary>The manager tab's decisions, kept out of the WPF layer so they can be tested.</summary>
public static class ManagerTab
{
    public static readonly TimeSpan Backoff = TimeSpan.FromMinutes(5);

    /// <summary>Resume the manager's parked strand when it has one, else start it fresh.</summary>
    public static string FirstPrompt(ManagerConfig cfg, string checkpointsDir) =>
        File.Exists(Path.Combine(checkpointsDir, cfg.Checkpoint)) ? "/unpark manager --handoff" : cfg.Prompt;

    /// <summary>Same folder whatever the case, slash direction or trailing separator.</summary>
    /// <summary>The MANAGER pill's numbers: "84k · 42m" (context, cache minutes left; '?' unknown); "" with neither.</summary>
    public static string Badge(double ctxK, int cacheMin) =>
        ctxK <= 0 && cacheMin < 0 ? "" : $"{(ctxK > 0 ? $"{ctxK:0}k" : "?")} · {(cacheMin >= 0 ? $"{cacheMin}m" : "?")}";

    public static bool IsManager(ManagerConfig cfg, string? cwd) => cwd is { Length: > 0 } && Norm(cwd) == Norm(cfg.Cwd);

    /// <summary>A tab that can be the manager: in its folder, and not a worker unparked there under its own topic (board
    /// dispatch opens docs workers in the manager's folder). No topic = a fresh /manager, restored or user-opened tab.</summary>
    public static bool IsCandidate(ManagerConfig cfg, string? cwd, string? topic) =>
        IsManager(cfg, cwd) && (topic is null || string.Equals(topic, "manager", StringComparison.OrdinalIgnoreCase));

    static string Norm(string p) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p.Replace('/', '\\'))).ToLowerInvariant();

    /// <summary>Open one when no tab is in its folder, unless the user closed it this run. Callers pass only
    /// <see cref="IsCandidate"/> tabs' folders, so a worker there does not stand in for the manager.</summary>
    public static bool NeedsOpen(ManagerConfig cfg, IEnumerable<string?> openCwds, bool closedByUser) =>
        !closedByUser && !openCwds.Any(c => IsManager(cfg, c));

    /// <summary>At most one reopen per <see cref="Backoff"/>: a manager that dies on start does not loop.</summary>
    public static bool ShouldReopen(DateTime? lastReopen, DateTime now) => lastReopen is not { } last || now - last >= Backoff;

    /// <summary>An /ingest that left the inbox full (failed, or notes it would not take) is not resent every tick.</summary>
    public static readonly TimeSpan IngestCooldown = TimeSpan.FromMinutes(30);
    public static bool CanIngest(DateTime? lastIngest, DateTime now) => lastIngest is not { } last || now - last >= IngestCooldown;

    /// <summary>An organogram comment is read at the next idle turn, not at the threshold; a shorter cooldown, so an /ingest
    /// that left it waiting is not resent every tick either.</summary>
    public static readonly TimeSpan CommentCooldown = TimeSpan.FromMinutes(5);
    public static bool CanIngestComments(DateTime? lastIngest, DateTime now) => lastIngest is not { } last || now - last >= CommentCooldown;

    /// <summary>The organogram's comment notes waiting in inbox/ (OrgComment names them).</summary>
    public static int CommentCount(IEnumerable<string> files) =>
        files.Count(f => Path.GetFileName(f).Contains(OrgComment.Marker, StringComparison.Ordinal)
            && f.EndsWith(".md", StringComparison.OrdinalIgnoreCase));

    /// <summary>Where a wrap request goes once /wrap is sent: inbox/done/, stamped, never deleted (ingest's rule).</summary>
    public static string DoneWrapRequest(ManagerConfig cfg, DateTime now) =>
        Path.Combine(cfg.Inbox, "done", $"WRAP-REQUEST.{now:yyyyMMdd-HHmmss}.md");

    /// <summary>The inbox notes that count towards /ingest: *.md directly in inbox/, not the wrap request.</summary>
    public static int InboxCount(IEnumerable<string> files) =>
        files.Count(f => f.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(Path.GetFileName(f), "WRAP-REQUEST.md", StringComparison.OrdinalIgnoreCase));

    /// <summary>What the app submits now: /wrap when a wrap request waits, else /ingest past the threshold; null when the
    /// tab is busy or nothing is due. Wrap goes first: it parks, and ingest can follow on the next idle tick. A waiting
    /// organogram comment is due at once.</summary>
    public static string? Trigger(ManagerConfig cfg, int inboxCount, bool wrapRequested, bool idle, int comments = 0)
    {
        if (!idle) return null;
        if (cfg.Wrap && wrapRequested) return "/wrap";
        if (cfg.Ingest && (inboxCount > cfg.IngestAt || comments > 0)) return "/ingest";
        return null;
    }
}

/// <summary>~/.claude/tokenchat-manager.log: one raw line per open, reopen, live call and trigger.</summary>
public static class ManagerLog
{
    public static readonly string DefaultPath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "tokenchat-manager.log");

    public static void Append(string text, string? path = null)
    {
        try { File.AppendAllText(path ?? DefaultPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\t{text}\n"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
