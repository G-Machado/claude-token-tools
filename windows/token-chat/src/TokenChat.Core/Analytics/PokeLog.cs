using System.Globalization;

namespace TokenChat.Core.Analytics;

public enum PokeKind { Renew, Park }

/// <summary>~/.claude/token-poke.log: one tab-separated row per message this machine typed into a session on its
/// own: <c>local-ts  sid8  context  kind  ...</c>, kind renew (a cache keep-alive), park (an auto-/park) or nudge.
/// token-poke.ps1 writes the row the moment it types, seconds before that cycle's prompt line, so the cycle a row
/// belongs to is the session's first cycle starting just after it: the join token-cycles.sh (~:767) makes, done
/// here against transcripts instead of the Stop hook. Fail-open: no file, or a bad row, means no pokes.</summary>
public sealed class PokeLog
{
    public static readonly PokeLog Empty = new([]);

    /// <summary>Row timestamp to the prompt it typed: a poke lands in seconds; the slack covers a busy machine.</summary>
    static readonly TimeSpan After = TimeSpan.FromMinutes(3), Before = TimeSpan.FromSeconds(5);

    readonly Dictionary<string, List<(DateTimeOffset At, PokeKind Kind)>> _bySession;

    PokeLog(Dictionary<string, List<(DateTimeOffset, PokeKind)>> bySession) => _bySession = bySession;

    public int Count => _bySession.Values.Sum(l => l.Count);

    public static PokeLog Load(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            var lines = new List<string>();
            while (reader.ReadLine() is { } line) lines.Add(line);
            return Parse(lines);
        }
        catch (IOException) { return Empty; }
        catch (UnauthorizedAccessException) { return Empty; }
    }

    /// <param name="zone">the zone the timestamps were written in; null = this machine's, which wrote them</param>
    public static PokeLog Parse(IEnumerable<string> lines, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        var by = new Dictionary<string, List<(DateTimeOffset, PokeKind)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            var f = line.Split('\t');
            if (f.Length < 4) continue;
            PokeKind? kind = f[3] switch { "renew" => PokeKind.Renew, "park" => PokeKind.Park, _ => null };
            if (kind is null || f[1].Length < 8) continue;
            if (!DateTime.TryParseExact(f[0], "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var local)) continue;
            var at = new DateTimeOffset(local, zone.GetUtcOffset(local));
            var sid = f[1][..8];
            if (!by.TryGetValue(sid, out var list)) by[sid] = list = [];
            list.Add((at, kind.Value));
        }
        foreach (var list in by.Values) list.Sort((a, b) => a.Item1.CompareTo(b.Item1));
        return new PokeLog(by);
    }

    /// <summary>What typed the cycle that started at <paramref name="started"/> in this session: the latest poke row
    /// shortly before it, or null for a cycle a person asked for.</summary>
    public PokeKind? KindOf(string sessionId, DateTimeOffset? started)
    {
        if (started is not { } at || sessionId.Length < 8 || !_bySession.TryGetValue(sessionId[..8], out var rows)) return null;
        PokeKind? kind = null;
        foreach (var (t, k) in rows)
        {
            if (t > at + Before) break;
            if (t >= at - After) kind = k;
        }
        return kind;
    }
}
