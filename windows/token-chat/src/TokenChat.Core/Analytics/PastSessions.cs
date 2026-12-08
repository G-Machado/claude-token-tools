namespace TokenChat.Core.Analytics;

/// <summary>One History row: a session transcript on disk, terminal or TokenChat, with what the analytics already
/// read of it (cycles, weighted tokens, cost) and its /rename or ai title.</summary>
public sealed record PastSession(string Path, string SessionId, string? Cwd, string Project, string? Title,
    DateTime LastWriteUtc, long Bytes, int Cycles, double Weighted, double CostUsd, bool TokenChat)
{
    public string Heading => Title ?? $"untitled · {SessionId[..Math.Min(8, SessionId.Length)]}";

    public bool Matches(string filter) => filter.Length == 0
        || Heading.Contains(filter, StringComparison.OrdinalIgnoreCase)
        || Project.Contains(filter, StringComparison.OrdinalIgnoreCase)
        || SessionId.StartsWith(filter, StringComparison.OrdinalIgnoreCase);
}

public static class PastSessions
{
    /// <summary>Every transcript under root, newest first. Reads the whole corpus (cached by <see cref="UsageOverview"/>
    /// per path, size and time), so call it off the UI thread.</summary>
    public static List<PastSession> Load(string root) =>
        TranscriptIndex.All(root).AsParallel().Select(From).OrderByDescending(s => s.LastWriteUtc).ToList();

    static PastSession From(TranscriptFile f)
    {
        var s = UsageOverview.Load(f);
        var cwd = s?.Cwd is { Length: > 0 } c ? c : RecentProjects.Cwd(f.Path);
        var file = f with { Cwd = cwd };
        return new PastSession(f.Path, f.SessionId, cwd, file.Project, TranscriptIndex.Title(f.Path), f.LastWriteUtc, f.Bytes,
            s?.Rows.Count ?? 0, s?.Rows.Sum(r => UsageOverview.Weigh(r.Usage)) ?? 0, s?.Rows.Sum(r => r.CostUsd ?? 0) ?? 0,
            s?.TokenChat == true);
    }
}
