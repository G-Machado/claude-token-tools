using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using TokenChat.Core.Protocol;
using TokenChat.Core.Transcript;

namespace TokenChat.Core.Analytics;

/// <summary>One searchable piece of a transcript: a prompt the user sent, or a reply's text. Turn is the 0-based prompt
/// it belongs to as <see cref="TranscriptReader"/> counts them (-1: before the first prompt).</summary>
public sealed record SearchEntry(int Turn, bool Assistant, string Text);

public sealed record SearchHit(string Path, string SessionId, DateTime LastWriteUtc, int Turn, bool Assistant, string Snippet, string Query);

/// <summary>Full-text search over every transcript's prompts and reply text. Each file's text is extracted once and
/// kept per path, size and write time, so a rebuild re-reads only what changed. Not persisted: the cold build is under
/// the 2 s bar (2026-12-08: 243 files, 419 MB, 1.2 s cold, 1 ms warm, 9 ms a query; TC_CORPUS_TIMING=1 re-measures
/// in TranscriptSearchTests.ColdBuildOverTheRealCorpus).</summary>
public sealed class TranscriptSearch
{
    sealed record Doc(long Bytes, DateTime LastWriteUtc, string SessionId, SearchEntry[] Entries);

    readonly ConcurrentDictionary<string, Doc> _docs = new(StringComparer.OrdinalIgnoreCase);

    public static TranscriptSearch Shared { get; } = new();

    public int Count => _docs.Count;

    /// <summary>Brings the index up to the files given; returns how many were (re)read. Call it off the UI thread.</summary>
    public int Build(IEnumerable<TranscriptFile> files)
    {
        var list = files.ToList();
        var keep = list.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var gone in _docs.Keys.Where(k => !keep.Contains(k)).ToList()) _docs.TryRemove(gone, out _);
        var stale = list.Where(f => !_docs.TryGetValue(f.Path, out var d) || d.Bytes != f.Bytes || d.LastWriteUtc != f.LastWriteUtc).ToList();
        stale.AsParallel().ForAll(f =>
        {
            try { _docs[f.Path] = new Doc(f.Bytes, f.LastWriteUtc, f.SessionId, Extract(TranscriptReader.Lines(f.Path, f.Bytes))); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        });
        return stale.Count;
    }

    /// <summary>Every case-insensitive occurrence's entry (one hit per entry), newest session first, then by turn.</summary>
    public List<SearchHit> Find(string query, int max = 200)
    {
        query = query.Trim();
        if (query.Length == 0) return [];
        var hits = new List<SearchHit>();
        foreach (var (path, doc) in _docs.OrderByDescending(kv => kv.Value.LastWriteUtc))
            foreach (var e in doc.Entries)
            {
                var at = e.Text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
                if (at < 0) continue;
                hits.Add(new SearchHit(path, doc.SessionId, doc.LastWriteUtc, e.Turn, e.Assistant, Snippet(e.Text, at, query.Length), query));
                if (hits.Count >= max) return hits;
            }
        return hits;
    }

    /// <summary>The prompts and reply text of a transcript's main chain, numbered by turn the way the reader numbers
    /// them. Tool calls, tool results, thinking and meta records are not searched.</summary>
    public static SearchEntry[] Extract(IEnumerable<string> lines)
    {
        var entries = new List<SearchEntry>();
        var turn = -1;
        foreach (var line in lines)
        {
            // cheap skips before a parse: only user and assistant records count, and a tool result never opens a turn
            var user = line.Contains("\"type\":\"user\"", StringComparison.Ordinal);
            if (!user && !line.Contains("\"type\":\"assistant\"", StringComparison.Ordinal)) continue;
            if (user && line.Contains("\"type\":\"tool_result\"", StringComparison.Ordinal)) continue;
            JsonObject? o;
            try { o = JsonNode.Parse(line) as JsonObject; }
            catch (JsonException) { continue; }
            if (o is null || !TranscriptReader.MainChain(o)) continue;
            switch (Json.Str(o["type"]))
            {
                case "user":
                    if (TranscriptReader.ClassifyUser(o) is (TranscriptReader.UserRecord.Prompt, { } prompt))
                        entries.Add(new SearchEntry(++turn, false, prompt));
                    break;
                case "assistant":
                {
                    var m = o["message"];
                    if (m?["content"] is not JsonArray blocks || Json.Str(m["model"]) == "<synthetic>") break;
                    foreach (var b in blocks.OfType<JsonObject>())
                        if (Json.Str(b["type"]) == "text" && Json.Str(b["text"]) is { Length: > 0 } text)
                            entries.Add(new SearchEntry(turn, true, text));
                    break;
                }
            }
        }
        return [.. entries];
    }

    /// <summary>The match with up to ~60 characters either side, on one line.</summary>
    public static string Snippet(string text, int at, int length, int around = 60)
    {
        var from = Math.Max(0, at - around);
        var to = Math.Min(text.Length, at + length + around);
        var s = text[from..to].ReplaceLineEndings(" ").Trim();
        return (from > 0 ? "…" : "") + s + (to < text.Length ? "…" : "");
    }
}
