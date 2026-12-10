namespace TokenChat.Core;

/// <summary>TokenChat.App [--lite] [--model name] [--effort level] [--resume sid] [--prompt text] [--replace sid] [--preview fixture.jsonl]...
/// [--standalone] [--restore manifest.json] [directory]. Parsed in whichever instance was launched; a second instance hands it to the running one as JSON over the
/// pipe, so Directory is already absolute. Prompt is the new tab's first message, sent once claude is up (the Parked tab's
/// /unpark). Replace is a /handoff's old session: the new tab takes the slot of the tab holding it and carries its transcript
/// folded above the new one. Preview is a dev mode: a tab per fixture replaying recorded stdout, no claude process, in a window of its own.
/// Standalone is the other dev mode: a real window beside a running TokenChat, neither claiming the instance nor
/// forwarding to it, so a fresh build can be tried without closing the live one. Restore is a <see cref="RestoreManifest"/>
/// to reopen every tab from (update.ps1's relaunch after an update or restart).</summary>
public sealed record LaunchRequest(string? Directory, bool Lite = false, string? Model = null, string? ResumeSessionId = null,
    string? Effort = null, string? Prompt = null, IReadOnlyList<string>? Preview = null, PokeRequest? Poke = null, string? Replace = null,
    bool Standalone = false, string? Restore = null, CloseRequest? Close = null)
{
    /// <summary>Why the request cannot be carried out, or null. A resume needs the session's directory: claude looks the
    /// transcript up under the project folder of its working directory.</summary>
    public string? Error => ResumeSessionId is not null && Directory is null
        ? $"--resume {ResumeSessionId} needs the session's directory"
        : Prompt is not null && Directory is null ? "--prompt needs a directory to open the tab in"
        : Restore is not null && !File.Exists(Restore) ? $"--restore: no file {Restore}"
        : Preview?.FirstOrDefault(f => !File.Exists(f)) is { } missing ? $"--preview: no file {missing}" : null;

    public static LaunchRequest Parse(IReadOnlyList<string> args)
    {
        string? directory = null, model = null, resume = null, effort = null, prompt = null, replace = null, restore = null;
        List<string>? preview = null;
        bool lite = false, standalone = false;
        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--lite": lite = true; break;
                case "--standalone": standalone = true; break;
                case "--model" when i + 1 < args.Count: model = args[++i]; break;
                case "--effort" when i + 1 < args.Count: effort = args[++i]; break;
                case "--resume" when i + 1 < args.Count: resume = args[++i]; break;
                case "--prompt" when i + 1 < args.Count: prompt = args[++i]; break;
                case "--restore" when i + 1 < args.Count: restore = Path.GetFullPath(args[++i]); break;
                case "--replace" when i + 1 < args.Count: replace = args[++i]; break;
                case "--preview" when i + 1 < args.Count: (preview ??= []).Add(Path.GetFullPath(args[++i])); break;
                default: directory = Path.GetFullPath(args[i]); break;
            }
        }
        return new LaunchRequest(directory, lite, model, resume, effort, prompt, preview, Replace: replace, Standalone: standalone, Restore: restore);
    }
}

/// <summary>An extension-mark poke from token-poke.ps1, over the pipe only (no command line): Text goes to the open tab
/// holding SessionId as a user message, without raising the window. The pipe answers ok, busy or no-tab.</summary>
public sealed record PokeRequest(string SessionId, string Text);

/// <summary>Close the tab holding a session, over the pipe only (the manager's close_session.py): its process ends and
/// its row goes, so a restart does not bring it back. SessionId is the full id or a prefix of 8+ characters.
/// The pipe answers closed, no-tab or ambiguous.</summary>
public sealed record CloseRequest(string SessionId)
{
    /// <summary>The one id that SessionId names among the open ones: exact, else the only one it is an 8+ prefix of.</summary>
    public string? Match(IEnumerable<string?> open, out bool ambiguous)
    {
        ambiguous = false;
        var ids = open.OfType<string>().ToList();
        if (ids.FirstOrDefault(s => string.Equals(s, SessionId, StringComparison.OrdinalIgnoreCase)) is { } exact) return exact;
        if (SessionId.Length < 8) return null;
        var hits = ids.Where(s => s.StartsWith(SessionId, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        ambiguous = hits.Count > 1;
        return hits.Count == 1 ? hits[0] : null;
    }
}
