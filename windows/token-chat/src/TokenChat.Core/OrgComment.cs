using System.Globalization;
using System.Text;

namespace TokenChat.Core;

/// <summary>A comment left on an organogram card: an inbox note for the manager (<c>inbox/&lt;proj&gt;.comment-&lt;slug&gt;.&lt;stamp&gt;.md</c>,
/// the name /ingest expects). Read once /ingest has moved it to inbox/done/.</summary>
public sealed record OrgComment(string File, string Project, string Target, string About, string Cwd, string Text, DateTime At, bool Read)
{
    public const string Marker = ".comment-";
    /// <summary>How long a read comment stays on its card.</summary>
    public static readonly TimeSpan Keep = TimeSpan.FromDays(7);

    /// <summary>The note's file name: project, a slug of the text, the minute.</summary>
    public static string FileName(string project, string text, DateTime at)
    {
        var slug = new StringBuilder();
        foreach (var ch in text.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(ch)) slug.Append(ch);
            else if (slug.Length > 0 && slug[^1] != '-') slug.Append('-');
            if (slug.Length >= 24) break;
        }
        var s = slug.ToString().Trim('-');
        var proj = new string(project.Select(c => c is '.' or '/' or '\\' or ':' || char.IsWhiteSpace(c) ? '-' : c).ToArray());
        return $"{(proj.Length > 0 ? proj : "unknown")}{Marker}{(s.Length > 0 ? s : "note")}.{at:yyyyMMdd-HHmm}.md";
    }

    /// <summary>A header /ingest can read (≤ 20 lines), then the comment.</summary>
    public static string Format(string target, string about, string cwd, string text, DateTime at)
    {
        var lines = text.Trim().ReplaceLineEndings("\n").Split('\n').Take(14);
        return $"kind: comment\nsource: organogram (TokenChat)\ntarget: {target}\nabout: {about}\ncwd: {cwd}\n"
            + $"at: {at.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}\ncomment: {string.Join("\n", lines)}\n";
    }

    /// <summary>Null for a note that is not a comment.</summary>
    public static OrgComment? Parse(string file, string text, bool read)
    {
        var head = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var body = new List<string>();
        var inBody = false;
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            if (inBody) { body.Add(line); continue; }
            var i = line.IndexOf(':');
            if (i <= 0) continue;
            var k = line[..i].Trim();
            var v = line[(i + 1)..].Trim();
            if (k.Equals("comment", StringComparison.OrdinalIgnoreCase)) { body.Add(v); inBody = true; }
            else head.TryAdd(k, v);
        }
        if (head.GetValueOrDefault("kind") != "comment") return null;
        var at = DateTime.TryParseExact(head.GetValueOrDefault("at"), "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var t) ? t : DateTime.MinValue;
        var name = Path.GetFileName(file);
        var cut = name.IndexOf(Marker, StringComparison.Ordinal);
        return new OrgComment(file, cut > 0 ? name[..cut] : "", head.GetValueOrDefault("target") ?? "", head.GetValueOrDefault("about") ?? "",
            head.GetValueOrDefault("cwd") ?? "", string.Join("\n", body).Trim(), at, read);
    }

    /// <summary>Waiting comments in the inbox, read ones from inbox/done/ younger than <see cref="Keep"/>; oldest first.</summary>
    public static IReadOnlyList<OrgComment> Load(string inbox, DateTime now)
    {
        var list = new List<OrgComment>();
        void From(string dir, bool read)
        {
            try
            {
                if (!Directory.Exists(dir)) return;
                foreach (var f in Directory.EnumerateFiles(dir, "*" + Marker + "*.md"))
                    if (Parse(f, System.IO.File.ReadAllText(f), read) is { } c && (!read || now - c.At <= Keep)) list.Add(c);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        From(inbox, false);
        From(Path.Combine(inbox, "done"), true);
        return list.OrderBy(c => c.At).ThenBy(c => c.File, StringComparer.Ordinal).ToList();
    }

    /// <summary>Writes the note, never over another: a second comment in the same minute with the same slug gets -2, -3, ...</summary>
    public static string Write(string inbox, string project, string target, string about, string cwd, string text, DateTime at)
    {
        Directory.CreateDirectory(inbox);
        var name = FileName(project, text, at);
        var path = Path.Combine(inbox, name);
        for (var n = 2; System.IO.File.Exists(path) || System.IO.File.Exists(Path.Combine(inbox, "done", Path.GetFileName(path))); n++)
            path = Path.Combine(inbox, name.Replace($".{at:yyyyMMdd-HHmm}.md", $"-{n}.{at:yyyyMMdd-HHmm}.md"));
        System.IO.File.WriteAllText(path, Format(target, about, cwd, text, at));
        return path;
    }
}
