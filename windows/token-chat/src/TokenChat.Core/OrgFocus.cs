namespace TokenChat.Core;

/// <summary>A click on an organogram card focuses the docked manager chat on it: a context line at the top of the
/// manager's composer, never sent by the click. The user writes after it; a later click swaps the line, keeping the text.</summary>
public static class OrgFocus
{
    public const string Prefix = "about: ";
    const string Tail = " — ";

    /// <summary>The line for a card; null for cards the manager is not asked about (itself, "+n parked", comments).</summary>
    public static string? Line(OrgNode n) => n.Kind switch
    {
        OrgKind.Project => Prefix + n.Title + (n.Cwd.Length > 0 ? $" ({n.Cwd})" : "") + Tail,
        OrgKind.Session when n.Session is { } s =>
            Prefix + ProjectOf(s.Cwd) + $" · \"{s.Title}\"" + (s.Sid.Length >= 8 ? $" (sid {s.Sid[..8]})" : "") + Tail,
        OrgKind.Parked when n.Parked is { } p => Prefix + p.Project + $" · parked \"{p.Topic}\"" + Tail,
        _ => null,
    };

    /// <summary>The composer text with <paramref name="line"/> as its first line, and the caret at the line's end. An
    /// earlier focus line in that place is replaced; anything else the user typed stays under it.</summary>
    public static (string Text, int Caret) Apply(string draft, string line)
    {
        var rest = draft;
        if (rest.StartsWith(Prefix, StringComparison.Ordinal))
        {
            var nl = rest.IndexOf('\n');
            rest = nl < 0 ? "" : rest[(nl + 1)..];
        }
        return (rest.Length == 0 ? line : line + "\n" + rest, line.Length);
    }

    static string ProjectOf(string cwd) => Path.GetFileName(Path.TrimEndingDirectorySeparator(cwd));
}
