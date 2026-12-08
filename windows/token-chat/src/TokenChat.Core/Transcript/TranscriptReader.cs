using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using TokenChat.Core.Protocol;

namespace TokenChat.Core.Transcript;

/// <summary>A past session's transcript (~/.claude/projects/&lt;project&gt;/&lt;sid&gt;.jsonl) drawn as a live tab draws it:
/// each record is turned into the events the projector already takes. Only the main chain's user and assistant
/// records and compact boundaries count; every other record type (api-request*, attachment, session-owner, ...) and
/// anything unparseable is skipped, so a CLI schema change loses rows, never the read.</summary>
public static partial class TranscriptReader
{
    /// <summary>The file's lines in its first <paramref name="upTo"/> bytes, read while the CLI may still be appending
    /// to it. A line cut short by the limit fails to parse and is skipped.</summary>
    public static IEnumerable<string> Lines(string path, long upTo = long.MaxValue)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var bytes = new byte[Math.Min(upTo, stream.Length)];
        stream.ReadExactly(bytes);
        using var reader = new StringReader(Encoding.UTF8.GetString(bytes));
        while (reader.ReadLine() is { } line)
            if (line.Length > 0) yield return line;
    }

    /// <summary>A fresh projector holding the transcript's turns. Safe off the UI thread: nothing is bound to it yet.</summary>
    public static TranscriptProjector Read(IEnumerable<string> lines, string? cwd = null)
    {
        var p = new TranscriptProjector { Cwd = cwd };
        Replay(lines, p);
        return p;
    }

    /// <summary>Feeds the records into <paramref name="p"/>; returns the number of user prompts.</summary>
    public static int Replay(IEnumerable<string> lines, TranscriptProjector p)
    {
        var prompts = 0;
        string? message = null; // the assistant message the last block belonged to
        var index = 0;
        foreach (var line in lines)
        {
            JsonObject? o;
            try { o = JsonNode.Parse(line) as JsonObject; }
            catch (JsonException) { continue; }
            if (o is null || !MainChain(o)) continue;
            switch (Json.Str(o["type"]))
            {
                case "assistant":
                {
                    var m = o["message"];
                    if (m?["content"] is not JsonArray blocks) break;
                    var id = Json.Str(m["id"]) ?? "";
                    if (Json.Str(m["model"]) == "<synthetic>") break;
                    if (id != message)
                    {
                        message = id;
                        index = 0;
                        p.Apply(new MessageStartEvent(id, Json.Str(m["model"]), TokenUsage.From(m["usage"]), null));
                    }
                    foreach (var b in blocks.OfType<JsonObject>()) Block(p, b, index++);
                    break;
                }
                case "user":
                    if (User(p, o)) prompts++;
                    break;
                case "system" when Json.Str(o["subtype"]) == "compact_boundary":
                {
                    var meta = o["compactMetadata"] ?? o["compact_metadata"];
                    p.Apply(new CompactBoundaryEvent(Json.Str(meta?["trigger"]), Json.Long(meta?["preTokens"] ?? meta?["pre_tokens"]),
                        Json.Long(meta?["postTokens"] ?? meta?["post_tokens"])));
                    break;
                }
            }
        }
        p.EndReplayedTurn();
        return prompts;
    }

    static void Block(TranscriptProjector p, JsonObject b, int index)
    {
        var type = Json.Str(b["type"]) ?? "";
        var (kind, text) = type switch
        {
            "text" => (DeltaKind.Text, Json.Str(b["text"])),
            "thinking" => (DeltaKind.Thinking, Json.Str(b["thinking"])),
            "tool_use" => (DeltaKind.InputJson, (b["input"] ?? new JsonObject()).ToJsonString()),
            _ => (DeltaKind.Other, null),
        };
        if (kind == DeltaKind.Other) return;
        p.Apply(new BlockStartEvent(index, type, Json.Str(b["name"]), Json.Str(b["id"]), null));
        if (!string.IsNullOrEmpty(text)) p.Apply(new DeltaEvent(index, kind, text, null));
        p.Apply(new BlockStopEvent(index, null));
    }

    /// <summary>True when the record is a prompt the user sent (typed or a slash command), which opens a turn.</summary>
    static bool User(TranscriptProjector p, JsonObject o)
    {
        var (kind, text) = ClassifyUser(o);
        switch (kind)
        {
            case UserRecord.CompactSummary:
                p.AddNote(NoteKind.Compact, "Compact summary", text);
                return false;
            case UserRecord.ToolResult:
                p.Apply(new UserEvent(o["message"]?["content"], null));
                return false;
            case UserRecord.Meta:
                // a skill's expansion is the CLI talking to the model; a peer's message is worth a line
                if (o["origin"] is not null) p.AddNote(NoteKind.Info, OneLine(text!), text);
                return false;
            case UserRecord.Local:
                p.Apply(new UserEvent(JsonValue.Create(text), null));
                return false;
            case UserRecord.Prompt:
                p.EndReplayedTurn();
                p.AddUser(text!);
                return true;
            default:
                return false;
        }
    }

    internal enum UserRecord { None, CompactSummary, ToolResult, Meta, Local, Prompt }

    /// <summary>What a main-chain user record is, and its text as a row shows it (a slash command as typed). The one
    /// place that decides what opens a turn: <see cref="Analytics.TranscriptSearch"/> numbers turns by it too.</summary>
    internal static (UserRecord Kind, string? Text) ClassifyUser(JsonObject o)
    {
        var content = o["message"]?["content"];
        if (Json.Bool(o["isCompactSummary"])) return (UserRecord.CompactSummary, Text(content));
        if (content is JsonArray arr && arr.OfType<JsonObject>().Any(b => Json.Str(b["type"]) == "tool_result"))
            return (UserRecord.ToolResult, null);
        var text = Text(content);
        if (text is null) return (UserRecord.None, null);
        if (Json.Bool(o["isMeta"])) return (UserRecord.Meta, text);
        if (Command().Match(text) is { Success: true } c)
        {
            var args = CommandArgs().Match(text) is { Success: true } a ? a.Groups[1].Value.Trim() : "";
            return (UserRecord.Prompt, args.Length > 0 ? $"{c.Groups[1].Value} {args}" : c.Groups[1].Value);
        }
        if (text.StartsWith("<local-command-", StringComparison.Ordinal) || text.StartsWith("[Request interrupted", StringComparison.Ordinal))
            return (UserRecord.Local, text);
        return (UserRecord.Prompt, text);
    }

    /// <summary>Whether a record is on the main chain, the only one a tab draws.</summary>
    internal static bool MainChain(JsonObject o) => !Json.Bool(o["isSidechain"]) && Json.Str(o["parent_tool_use_id"]) is null;

    static string? Text(JsonNode? content) => content switch
    {
        JsonValue v when v.TryGetValue<string>(out var s) => s,
        JsonArray a => string.Join("\n", a.OfType<JsonObject>().Where(b => Json.Str(b["type"]) == "text")
            .Select(b => Json.Str(b["text"])).OfType<string>()) is { Length: > 0 } joined ? joined : null,
        _ => null,
    };

    static string OneLine(string text)
    {
        var line = text.ReplaceLineEndings(" ").Trim();
        return line.Length <= 120 ? line : line[..120] + "…";
    }

    [GeneratedRegex("<command-name>(.*?)</command-name>", RegexOptions.Singleline)]
    private static partial Regex Command();

    [GeneratedRegex("<command-args>(.*?)</command-args>", RegexOptions.Singleline)]
    private static partial Regex CommandArgs();
}
