// Probe TokenChat's remote server the way the Android app talks to it: run with `dotnet run remote-probe.cs [-- args]`.
//   --host 127.0.0.1:8765   server (default)
//   --code 123456           pair with the code first (POST /pair, Accept: application/json) instead of reusing a saved token
//   --seconds 4             how long to listen on the socket
//   --allow <aid>           answer that pending permission from the attention feed (Allowed); otherwise read-only
// Exits 1 when a check fails, listing every check.
using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;

string Arg(string name, string fallback) => args.SkipWhile(a => a != name).Skip(1).FirstOrDefault() ?? fallback;
var host = Arg("--host", "127.0.0.1:8765");
var seconds = int.Parse(Arg("--seconds", "4"));
var code = Arg("--code", "");
var allow = Arg("--allow", "");
var fails = 0;
void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}"); if (!ok) fails++; }

using var http = new HttpClient { BaseAddress = new Uri($"http://{host}/") };

var theme = JsonNode.Parse(await http.GetStringAsync("theme.json"));
var colors = theme?["colors"]?.AsObject();
Check(colors is { Count: > 0 } && ((string?)colors["Card"])?.Length == 9, $"/theme.json: {colors?.Count ?? 0} colors, Card={colors?["Card"]}");

string token;
if (code.Length > 0)
{
    var req = new HttpRequestMessage(HttpMethod.Post, "pair") { Content = new FormUrlEncodedContent([new("code", code)]) };
    req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    var res = await http.SendAsync(req);
    var body = await res.Content.ReadAsStringAsync();
    var pair = res.IsSuccessStatusCode ? JsonNode.Parse(body) : null;
    token = (string?)pair?["token"] ?? "";
    Check(token.Length == 48, $"/pair: {(int)res.StatusCode}, name={pair?["name"]}, token {(token.Length > 0 ? "received" : "missing")}");
}
else
{
    var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "tokenchat-remote-tokens");
    token = File.ReadAllLines(file).LastOrDefault(l => l.Length > 0) ?? "";
    Console.WriteLine($"info using the newest saved token ({token.Length} chars)");
}

// a wrong token is refused at the upgrade
using (var bad = new ClientWebSocket())
{
    bad.Options.SetRequestHeader("Authorization", "Bearer nope");
    var refused = false;
    try { await bad.ConnectAsync(new Uri($"ws://{host}/ws"), CancellationToken.None); }
    catch (WebSocketException) { refused = true; }
    Check(refused, "/ws refuses a wrong Bearer token");
}

using var ws = new ClientWebSocket();
ws.Options.SetRequestHeader("Authorization", $"Bearer {token}");
await ws.ConnectAsync(new Uri($"ws://{host}/ws"), CancellationToken.None);
Check(ws.State == WebSocketState.Open, "/ws accepts the Bearer token");

var seen = new List<string>();
JsonObject? hello = null, attention = null;
var deadline = DateTime.UtcNow.AddSeconds(seconds);
var buf = new byte[1 << 16];
var sentAllow = false;
while (DateTime.UtcNow < deadline)
{
    using var cts = new CancellationTokenSource(deadline - DateTime.UtcNow);
    using var msg = new MemoryStream();
    WebSocketReceiveResult r;
    try
    {
        do { r = await ws.ReceiveAsync(buf, cts.Token); msg.Write(buf, 0, r.Count); } while (!r.EndOfMessage);
    }
    catch (OperationCanceledException) { break; }
    var m = JsonNode.Parse(msg.ToArray())?.AsObject();
    var type = (string?)m?["type"] ?? "?";
    seen.Add(type);
    if (type == "hello") hello = m;
    if (type == "attention") attention = m;
    if (type == "turn") Console.WriteLine($"info turn: tab {m!["tab"]} \"{m["title"]}\" snippet {((string?)m["snippet"])?.Length ?? 0} chars");
    if (type == "error") Console.WriteLine($"info error: {m!["text"]}");
    if (type == "attention" && allow.Length > 0 && !sentAllow)
    {
        var op = new JsonObject { ["op"] = "permission", ["aid"] = int.Parse(allow), ["decision"] = "Allowed" };
        await ws.SendAsync(Encoding.UTF8.GetBytes(op.ToJsonString()), WebSocketMessageType.Text, true, CancellationToken.None);
        sentAllow = true;
        Console.WriteLine($"info sent {op.ToJsonString()}");
    }
}
Console.WriteLine($"info messages: {string.Join(", ", seen.GroupBy(s => s).Select(g => $"{g.Key}×{g.Count()}"))}");
Check(seen.Take(3).SequenceEqual(["hello", "tabs", "attention"]), "first three messages are hello, tabs, attention");
Check(hello?["name"] is not null && hello["hosts"] is JsonArray { Count: > 0 }, $"hello: name={hello?["name"]}, hosts={hello?["hosts"]?.ToJsonString()}");
var pending = attention?["pending"] as JsonArray;
Check(pending is not null, $"attention: {pending?.Count ?? 0} pending");
foreach (var p in pending ?? [])
    Console.WriteLine($"info   aid {p!["aid"]} · tab {p["tab"]} · {p["k"]} · {p["title"]} · {p["tool"] ?? p["questions"]?[0]?["text"]}");

if (ws.State == WebSocketState.Open)
    await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None);
Console.WriteLine(fails == 0 ? "PASS" : $"{fails} FAILED");
return fails == 0 ? 0 : 1;
