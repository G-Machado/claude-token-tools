using System.Text;
using System.Text.RegularExpressions;

namespace TokenChat.Core.Analytics;

public sealed record TranscriptFile(string Path, string SessionId, string? Cwd, string? Title, DateTime LastWriteUtc, long Bytes)
{
    public string Project => Cwd is { } c && System.IO.Path.GetFileName(c.TrimEnd('\\', '/')) is { Length: > 0 } n ? n
        : System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(Path)) ?? "";
}

/// <summary>Session transcripts under ~/.claude/projects/&lt;project&gt;/&lt;sid&gt;.jsonl, terminal and TokenChat
/// alike. Subagent transcripts live a folder deeper and are left out.</summary>
public static partial class TranscriptIndex
{
    const int TailBytes = 64 * 1024;

    public static List<TranscriptFile> Recent(string root, int max = 40)
    {
        if (!Directory.Exists(root)) return [];
        return Directory.EnumerateDirectories(root)
            .SelectMany(d => new DirectoryInfo(d).EnumerateFiles("*.jsonl"))
            .OrderByDescending(f => f.LastWriteTimeUtc).Take(max)
            .Select(f => new TranscriptFile(f.FullName, System.IO.Path.GetFileNameWithoutExtension(f.Name),
                RecentProjects.Cwd(f.FullName), Title(f.FullName), f.LastWriteTimeUtc, f.Length))
            .ToList();
    }

    /// <summary>Every session transcript, without titles: the overview reads the whole corpus and titles only its top rows.</summary>
    public static List<TranscriptFile> All(string root) =>
        !Directory.Exists(root) ? [] : Directory.EnumerateDirectories(root)
            .SelectMany(d => new DirectoryInfo(d).EnumerateFiles("*.jsonl"))
            .Select(f => new TranscriptFile(f.FullName, System.IO.Path.GetFileNameWithoutExtension(f.Name),
                null, null, f.LastWriteTimeUtc, f.Length))
            .ToList();

    public static string? Find(string root, string sessionId) =>
        Directory.Exists(root)
            ? Directory.EnumerateDirectories(root).Select(d => System.IO.Path.Combine(d, sessionId + ".jsonl")).FirstOrDefault(File.Exists)
            : null;

    /// <summary>/rename's custom-title, else the CLI's ai-title (both re-appended near the tail), else the first prompt:
    /// the CLI writes no ai-title for TokenChat (sdk-cli) sessions, and 269 of 272 transcripts had neither (2026-12-10).</summary>
    public static string? Title(string path)
    {
        try
        {
            using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            s.Seek(Math.Max(0, s.Length - TailBytes), SeekOrigin.Begin);
            var buffer = new byte[s.Length - s.Position];
            s.ReadExactly(buffer);
            var tail = Encoding.UTF8.GetString(buffer);
            string? Last(Regex r) => r.Matches(tail) is { Count: > 0 } m ? Regex.Unescape(m[^1].Groups[1].Value) : null;
            if ((Last(CustomTitle()) ?? Last(AiTitle())) is { Length: > 0 } t) return t;
            s.Seek(0, SeekOrigin.Begin);
            using var reader = new StreamReader(s, Encoding.UTF8);
            return FirstPrompt(reader);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    const int HeadLines = 400;

    /// <summary>The first prompt the user typed, as a title: '/unpark tokenchat-polish --handoff' reads 'Tokenchat polish',
    /// other commands and wrapped text (system reminders, cross-session messages, command output) are skipped.</summary>
    public static string? FirstPrompt(TextReader reader)
    {
        for (var i = 0; i < HeadLines && reader.ReadLine() is { } line; i++)
        {
            if (!line.Contains("\"type\":\"user\"") || line.Contains("\"isMeta\":true")) continue;
            System.Text.Json.Nodes.JsonNode? content;
            try { content = System.Text.Json.Nodes.JsonNode.Parse(line)?["message"]?["content"]; }
            catch (System.Text.Json.JsonException) { continue; }
            var text = content switch
            {
                System.Text.Json.Nodes.JsonValue v => v.ToString(),
                System.Text.Json.Nodes.JsonArray a => a.FirstOrDefault(b => b?["type"]?.ToString() == "text")?["text"]?.ToString(),
                _ => null,
            };
            if (PromptTitle(text) is { } t) return t;
        }
        return null;
    }

    static string? PromptTitle(string? text)
    {
        if (text is not { Length: > 0 }) return null;
        text = text.Trim();
        if (CommandName().Match(text) is { Success: true } cmd)
        {
            var args = CommandArgs().Match(text) is { Success: true } a ? a.Groups[1].Value.Trim() : "";
            var first = args.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            return cmd.Groups[1].Value is "unpark" or "handoff" && first is { } topic && !topic.StartsWith('-')
                ? SessionTitle.Humanise(topic) : null;
        }
        if (text.StartsWith('<')) return null;
        var oneLine = string.Join(' ', text.Split((char[])['\r', '\n', '\t', ' '], StringSplitOptions.RemoveEmptyEntries));
        return oneLine.Length == 0 ? null
            : oneLine.Length > SessionTitle.MaxChars ? oneLine[..SessionTitle.MaxChars].TrimEnd() + "…" : oneLine;
    }

    [GeneratedRegex("<command-name>/?([^<]+)</command-name>")]
    private static partial Regex CommandName();

    [GeneratedRegex("<command-args>([^<]*)</command-args>")]
    private static partial Regex CommandArgs();

    [GeneratedRegex("""
        "customTitle":"((?:[^"\\]|\\.)*)"
        """)]
    private static partial Regex CustomTitle();

    [GeneratedRegex("""
        "aiTitle":"((?:[^"\\]|\\.)*)"
        """)]
    private static partial Regex AiTitle();
}
