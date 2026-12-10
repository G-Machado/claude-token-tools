using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace TokenChat.Core.Transcript;

public enum BlockKind { Neutral, YouDo, Ticker, Done, Basis, Warn }

/// <summary>A reply cut into coloured sections. A section starts at a heading: a "#".."####" line, or a bold line alone
/// ("**You do**", "**Basis:**") of at most 40 characters not ending in . ! ? (those are verdicts, not headings). Text
/// before the first heading is an untitled neutral block. Headings inside code fences do not count. The Kotlin twin in
/// the phone app (ui/components/ReplyBlocks.kt) follows the same rules and keys, so ticks match across both.</summary>
public static partial class ReplyBlocks
{
    public static IReadOnlyList<ReplyBlock> Parse(string markdown)
    {
        var blocks = new List<(string Title, List<string> Lines)>();
        var cur = (Title: "", Lines: new List<string>());
        var fenced = false;
        foreach (var raw in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            var fence = raw.TrimStart().StartsWith("```", StringComparison.Ordinal);
            if (!fenced && !fence && HeadingOf(raw) is { } title)
            {
                if (cur.Title.Length > 0 || cur.Lines.Any(l => l.Trim().Length > 0)) blocks.Add(cur);
                cur = (title, []);
                continue;
            }
            if (fence) fenced = !fenced;
            cur.Lines.Add(raw);
        }
        if (cur.Title.Length > 0 || cur.Lines.Any(l => l.Trim().Length > 0)) blocks.Add(cur);
        return blocks.Select(b => Block(b.Title, b.Lines)).ToList();
    }

    /// <summary>The heading text of a line, or null when the line is not a heading.</summary>
    public static string? HeadingOf(string line)
    {
        var t = line.Trim();
        if (Hash().Match(t) is { Success: true } h) return Clean(h.Groups["t"].Value);
        if (Bold().Match(t) is not { Success: true } b) return null;
        var title = b.Groups["t"].Value.Trim();
        if (title.Length == 0 || title.Length > 40 || title.Contains("**", StringComparison.Ordinal)) return null;
        if (title[^1] is '.' or '!' or '?') return null;
        return Clean(title);
    }

    static string Clean(string s) => s.Replace("**", "").Trim().TrimEnd(':').Trim();

    public static BlockKind KindOf(string title)
    {
        var t = title.ToLowerInvariant();
        if (t.Length == 0) return BlockKind.Neutral;
        if (t.StartsWith("you do", StringComparison.Ordinal)) return BlockKind.YouDo;
        if (t.StartsWith("ticker", StringComparison.Ordinal)) return BlockKind.Ticker;
        if (t.StartsWith("basis", StringComparison.Ordinal)) return BlockKind.Basis;
        if (t.StartsWith("done", StringComparison.Ordinal) || Word(t, "logged")) return BlockKind.Done;
        if (WarnWord().IsMatch(t)) return BlockKind.Warn;
        return BlockKind.Neutral;
    }

    static bool Word(string t, string w) => Regex.IsMatch(t, $@"\b{w}\b");

    static ReplyBlock Block(string title, List<string> lines)
    {
        var raw = string.Join('\n', lines).Trim();
        var kind = KindOf(title);
        var key = Key(raw);
        var items = new List<ReplyItem>();
        if (kind is BlockKind.YouDo or BlockKind.Done)
            foreach (var line in lines)
            {
                if (line.Trim().Length == 0) continue;
                if (TopItem().Match(line) is { Success: true } m)
                    items.Add(new ReplyItem($"{key}/{items.Count}", m.Groups["t"].Value.Trim(), m.Groups["c"].Value is "x" or "X"));
                else if (items.Count > 0) items[^1] = items[^1] with { Text = items[^1].Text + " " + line.Trim().TrimStart('-', '*', '+').Trim() };
            }
        return new ReplyBlock(kind, title, raw, key, items);
    }

    /// <summary>The first 12 hex digits of the SHA-1 of the section's trimmed text: ReplySections' key, so a Done tick
    /// made before sections were coloured still shows.</summary>
    public static string Key(string raw) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(raw)))[..12];

    /// <summary>The one-tap replies an item offers: commit, handoff, restart, reboot, as whole words, in order, once each.</summary>
    public static IReadOnlyList<string> Actions(string text) =>
        Action().Matches(text).Select(m => m.Value.ToLowerInvariant()).Distinct().ToList();

    [GeneratedRegex(@"^#{1,4}\s+(?<t>.+?)\s*#*$")]
    private static partial Regex Hash();

    [GeneratedRegex(@"^\*\*(?<t>[^*].*?)\*\*\s*:?$")]
    private static partial Regex Bold();

    [GeneratedRegex(@"\b(blocked|warning|warnings|risk|risks|failed|failing|error|errors|broken)\b")]
    private static partial Regex WarnWord();

    [GeneratedRegex(@"^(?:[-*+]|\d+[.)])\s+(?:\[(?<c>[ xX])\]\s+)?(?<t>.*)$")]
    private static partial Regex TopItem();

    [GeneratedRegex(@"\b(commit|handoff|restart|reboot)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Action();
}

/// <summary>One section: its kind (colour), heading, markdown under the heading, key, and its items when it is a
/// to-do (You do) or a checklist (Done).</summary>
public sealed record ReplyBlock(BlockKind Kind, string Title, string Markdown, string Key, IReadOnlyList<ReplyItem> Items);

/// <summary>A tickable item; Key is "&lt;section key&gt;/&lt;index&gt;", the TickStore key.</summary>
public sealed record ReplyItem(string Key, string Text, bool Checked)
{
    public IReadOnlyList<string> Actions => ReplyBlocks.Actions(Text);
}

/// <summary>File paths in reply text (~/..., C:/..., C:\..., /c/...), shown as a short chip: the file name and line.</summary>
public static partial class PathChips
{
    public sealed record Hit(int Start, int Length, string Path, string Label);

    public static IReadOnlyList<Hit> Find(string text)
    {
        var hits = new List<Hit>();
        foreach (Match m in PathRx().Matches(text))
        {
            var v = m.Value.TrimEnd('.', ',', ';', ')', ']', '\'', '"', '`');
            if (v.Length < 4) continue;
            var line = LineRx().Match(v);
            var path = line.Success ? v[..line.Index] : v;
            var name = path.TrimEnd('/', '\\');
            var cut = name.LastIndexOfAny(['/', '\\']);
            name = cut >= 0 ? name[(cut + 1)..] : name;
            if (name.Length == 0) continue;
            hits.Add(new Hit(m.Index, v.Length, v, line.Success ? name + line.Value : name));
        }
        return hits;
    }

    [GeneratedRegex(@"(?<![\w/~])(?:~/|[A-Za-z]:[\\/]|/[a-z]/)[^\s`'""<>|*?]+")]
    private static partial Regex PathRx();

    [GeneratedRegex(@":\d+(?:-\d+)?$")]
    private static partial Regex LineRx();
}

/// <summary>A body section as the desktop shows it: its colour, heading, tidied markdown and, for You do and a
/// Done-like section the folds did not take, one tick per item (kept by the projector's TickStore).</summary>
public sealed class BodyBlock
{
    BodyBlock(BlockKind kind, string title, string markdown, IReadOnlyList<CheckItem> items) =>
        (Kind, Title, Markdown, Items) = (kind, title, markdown, items);

    public BlockKind Kind { get; }
    public string Title { get; }
    public string Markdown { get; }
    public IReadOnlyList<CheckItem> Items { get; }
    public bool HasItems => Items.Count > 0;
    public bool HasTitle => Title.Length > 0;
    public bool IsYouDo => Kind == BlockKind.YouDo;

    /// <summary>The cards for a body, or null when every section is neutral: such a reply keeps the plain view.</summary>
    public static IReadOnlyList<BodyBlock>? From(string body)
    {
        var parsed = ReplyBlocks.Parse(body);
        if (parsed.All(b => b.Kind == BlockKind.Neutral)) return null;
        return parsed.Select(b => new BodyBlock(b.Kind, b.Title, ReplyText.Tidy(b.Markdown),
            b.Kind is BlockKind.YouDo or BlockKind.Done ? b.Items.Select(i => new CheckItem(i.Key, i.Text, i.Checked)).ToList() : [])).ToList();
    }
}
