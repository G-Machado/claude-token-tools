"""Microsoft To Do for the manager.

Stdlib only. Personal Microsoft account (consumers authority), device-code sign-in, no client
secret. Reads ask Graph for Tasks.Read; writes ask for Tasks.ReadWrite (granted by `login`).

WRITES ONLY ON AN EXPLICIT USER ASK, NEVER AUTONOMOUS. Every write takes --dry-run (resolves
ids with GETs, prints the request, sends nothing). List/task names match case-insensitively:
exact, else a unique substring; no match or several -> refused with the candidates.

  python -I tools/todo.py set-client <application-client-id>   once, after app registration
  python -I tools/todo.py login                                 device-code sign-in (read+write)
  python -I tools/todo.py [--json]                              open tasks per list, compact JSON
  python -I tools/todo.py --brief                               one line per list
  python -I tools/todo.py selftest                              offline: DPAPI, fixture, writes
  python -I tools/todo.py logout                                delete the cached token
  python -I tools/todo.py add <list> <title> [--due YYYY-MM-DD] [--importance low|normal|high]
  python -I tools/todo.py done <list> <task>                    mark an open task completed
  python -I tools/todo.py update <list> <task> [--title T] [--due D] [--importance I]
  python -I tools/todo.py note <list> <task> <text | ->         append to the task notes ('-' = stdin)
  python -I tools/todo.py delete <list> <exact title> [--yes]   for removing tasks this tool
                                                                created; exact title only; dry
                                                                run unless --yes

Secrets live in ~/.claude/secrets (outside every repo): todo-client.json (client id, not a
secret) and todo-token.bin (refresh token, Windows DPAPI-encrypted for this user). Tokens are
never printed or logged; errors show HTTP status and the OAuth error code only.
"""
import argparse
import ctypes
import ctypes.wintypes as wt
import html
import json
import os
import re
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path

AUTHORITY = "https://login.microsoftonline.com/consumers/oauth2/v2.0"
GRAPH = "https://graph.microsoft.com/v1.0"
SCOPE_READ = "Tasks.Read offline_access"
SCOPE_WRITE = "Tasks.ReadWrite offline_access"  # what login asks for; covers reads too
SECRETS = Path.home() / ".claude" / "secrets"
CLIENT_FILE = SECRETS / "todo-client.json"
TOKEN_FILE = SECRETS / "todo-token.bin"
GUID = re.compile(r"^[0-9a-fA-F]{8}-([0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}$")
ENTROPY = b"ManagerInstance-todo"


class Fail(Exception):
    pass


# --- DPAPI (CryptProtectData / CryptUnprotectData, current user) -------------------------

class _Blob(ctypes.Structure):
    _fields_ = [("cbData", wt.DWORD), ("pbData", ctypes.POINTER(ctypes.c_char))]


def _blob(data: bytes):
    buf = ctypes.create_string_buffer(data, len(data))
    return _Blob(len(data), ctypes.cast(buf, ctypes.POINTER(ctypes.c_char))), buf


def _dpapi(data: bytes, protect: bool) -> bytes:
    if os.name != "nt":
        raise Fail("DPAPI needs Windows")
    crypt32, kernel32 = ctypes.windll.crypt32, ctypes.windll.kernel32
    src, _keep = _blob(data)
    ent, _keep2 = _blob(ENTROPY)
    out = _Blob()
    fn = crypt32.CryptProtectData if protect else crypt32.CryptUnprotectData
    desc = ctypes.c_wchar_p("todo") if protect else None  # protect: description in; unprotect: out-ptr, unused
    if not fn(ctypes.byref(src), desc, ctypes.byref(ent), None, None, 0x1,  # 0x1 = UI_FORBIDDEN
              ctypes.byref(out)):
        raise Fail(f"DPAPI {'protect' if protect else 'unprotect'} failed "
                   f"(winerror {ctypes.GetLastError()})")
    try:
        return ctypes.string_at(out.pbData, out.cbData)
    finally:
        kernel32.LocalFree(out.pbData)


def _write_atomic(path: Path, data: bytes):
    SECRETS.mkdir(parents=True, exist_ok=True)
    tmp = path.with_suffix(path.suffix + ".tmp")
    tmp.write_bytes(data)
    os.replace(tmp, path)


def save_token(tok: dict):
    keep = {"refresh_token": tok["refresh_token"]}
    _write_atomic(TOKEN_FILE, _dpapi(json.dumps(keep).encode(), True))


def load_refresh() -> str:
    if not TOKEN_FILE.exists():
        raise Fail("not signed in: run `python -I tools/todo.py login`")
    return json.loads(_dpapi(TOKEN_FILE.read_bytes(), False))["refresh_token"]


def client_id() -> str:
    if not CLIENT_FILE.exists():
        raise Fail("no client id: run `python -I tools/todo.py set-client <id>` after app registration")
    cid = json.loads(CLIENT_FILE.read_text())["client_id"]
    if not GUID.match(cid):
        raise Fail("client id in todo-client.json is not a GUID")
    return cid


# --- HTTP (errors never echo bodies beyond the OAuth/Graph error code) -------------------

def _request(url, data=None, headers=None):
    body = urllib.parse.urlencode(data).encode() if data is not None else None
    req = urllib.request.Request(url, data=body, headers=headers or {},
                                 method="POST" if body is not None else "GET")
    return _open(req)


def _graph(method, url, at, body=None):
    """Graph call with a JSON body (POST/PATCH/DELETE). Returns {} for an empty reply (204)."""
    data = json.dumps(body).encode() if body is not None else None
    req = urllib.request.Request(url, data=data, method=method, headers={
        "Authorization": f"Bearer {at}", "Content-Type": "application/json"})
    return _open(req)


def _open(req):
    try:
        with urllib.request.urlopen(req, timeout=30) as r:
            raw = r.read()
            return json.loads(raw) if raw else {}
    except urllib.error.HTTPError as e:
        code = ""
        try:
            err = json.loads(e.read()).get("error")
            code = err.get("code", "") if isinstance(err, dict) else (err or "")
        except Exception:
            pass
        raise _HTTP(e.code, code)


class _HTTP(Fail):
    def __init__(self, status, code):
        super().__init__(f"HTTP {status} {code}".strip())
        self.status, self.code = status, code


def login():
    cid = client_id()
    dc = _request(f"{AUTHORITY}/devicecode", {"client_id": cid, "scope": SCOPE_WRITE})
    print(dc["message"], file=sys.stderr, flush=True)  # the user code + URL, no token
    interval, deadline = int(dc.get("interval", 5)), time.time() + int(dc.get("expires_in", 900))
    while time.time() < deadline:
        time.sleep(interval)
        try:
            tok = _request(f"{AUTHORITY}/token", {
                "grant_type": "urn:ietf:params:oauth:grant-type:device_code",
                "client_id": cid, "device_code": dc["device_code"]})
        except _HTTP as e:
            if e.code == "authorization_pending":
                continue
            if e.code == "slow_down":
                interval += 5
                continue
            raise
        if "refresh_token" not in tok:
            raise Fail("sign-in returned no refresh token (offline_access not granted?)")
        save_token(tok)
        print("signed in; token cached (DPAPI) in ~/.claude/secrets", file=sys.stderr)
        return
    raise Fail("device code expired before sign-in; run login again")


def access_token(scope=SCOPE_READ) -> str:
    try:
        tok = _request(f"{AUTHORITY}/token", {
            "grant_type": "refresh_token", "client_id": client_id(),
            "refresh_token": load_refresh(), "scope": scope})
    except _HTTP as e:
        if e.code in ("invalid_grant", "interaction_required", "invalid_scope", "consent_required"):
            need = " (write access needs one new sign-in)" if scope == SCOPE_WRITE else ""
            raise Fail(f"sign-in expired or too narrow ({e.code}){need}: "
                       "run `python -I tools/todo.py login`")
        raise
    if "refresh_token" in tok:
        save_token(tok)  # rotated refresh token
    return tok["access_token"]


def _get_all(url, at):
    items = []
    while url:
        page = _request(url, headers={"Authorization": f"Bearer {at}"})
        items += page.get("value", [])
        url = page.get("@odata.nextLink")
    return items


def fetch() -> dict:
    """Raw Graph shape: {"lists": [<todoTaskList> + {"tasks": [<todoTask>]}]}."""
    at = access_token()
    lists = _get_all(f"{GRAPH}/me/todo/lists", at)
    # no $select: Graph returns 400 invalidRequest for it on todoTask (live 12-08)
    q = urllib.parse.urlencode({"$filter": "status ne 'completed'"})
    for lst in lists:
        lid = urllib.parse.quote(lst["id"], safe="")
        lst["tasks"] = _get_all(f"{GRAPH}/me/todo/lists/{lid}/tasks?{q}", at)
    return {"lists": lists}


# --- writes (explicit user ask only; pure body builders are covered by selftest) ---------

DATE = re.compile(r"^\d{4}-\d{2}-\d{2}$")
IMPORTANCE = ("low", "normal", "high")


def match(items, query, key, exact_only=False, what="item"):
    """Case-insensitive exact match, else a unique substring; anything else is refused."""
    q = query.casefold().strip()
    name = lambda i: (i.get(key) or "").casefold().strip()
    hits = [i for i in items if name(i) == q]
    if not hits and not exact_only:
        hits = [i for i in items if q in name(i)]
    if len(hits) == 1:
        return hits[0]
    pool = hits or items
    shown = ", ".join(repr(i.get(key, "")) for i in pool[:12]) + (" ..." if len(pool) > 12 else "")
    how = "exactly " if exact_only else ""
    if hits:
        raise Fail(f"{len(hits)} {what}s match {query!r} {how}- be more specific: {shown}")
    raise Fail(f"no {what} matches {query!r} {how}- candidates: {shown or '(none)'}")


def due_field(d):
    if not DATE.match(d or ""):
        raise Fail(f"--due wants YYYY-MM-DD, got {d!r}")
    return {"dateTime": f"{d}T00:00:00", "timeZone": "UTC"}


def body_add(title, due=None, importance=None):
    if not title.strip():
        raise Fail("empty title")
    b = {"title": title}
    if due:
        b["dueDateTime"] = due_field(due)
    if importance:
        b["importance"] = importance
    return b


def body_update(title=None, due=None, importance=None):
    b = {}
    if title is not None:
        if not title.strip():
            raise Fail("empty title")
        b["title"] = title
    if due:
        b["dueDateTime"] = due_field(due)
    if importance:
        b["importance"] = importance
    if not b:
        raise Fail("update needs --title, --due or --importance")
    return b


def body_note(task, text):
    """Append text to the task's current body; never replaces what is there."""
    if not text.strip():
        raise Fail("empty note")
    cur = task.get("body") or {}
    content, ctype = cur.get("content") or "", (cur.get("contentType") or "text").lower()
    if ctype == "html":
        add = "<p>" + html.escape(text.strip()).replace("\n", "<br>") + "</p>"
        new = content + add
    else:
        ctype = "text"
        new = (content.rstrip() + "\n\n" if content.strip() else "") + text.strip()
    return {"body": {"content": new, "contentType": ctype}}


def _q(s):
    return urllib.parse.quote(s, safe="")


def _send(method, url, at, body, dry, what):
    if dry:
        print(f"DRY RUN - nothing sent. Would {what}:")
        print(f"{method} {url[len(GRAPH):]}")
        if body is not None:
            print(json.dumps(body, ensure_ascii=False, indent=1))
        return
    _graph(method, url, at, body)
    print(f"ok: {what}")


def write_cmd(argv):
    cmd = argv[0]
    p = argparse.ArgumentParser(prog=f"todo.py {cmd}")
    p.add_argument("list")
    p.add_argument("title" if cmd == "add" else "task")
    if cmd == "note":
        p.add_argument("text", help="text to append, or - for stdin")
    if cmd in ("add", "update"):
        p.add_argument("--due")
        p.add_argument("--importance", choices=IMPORTANCE)
    if cmd == "update":
        p.add_argument("--title")
    if cmd == "delete":
        p.add_argument("--yes", action="store_true", help="really delete (default: dry run)")
    else:
        p.add_argument("--dry-run", action="store_true")
    a = p.parse_args(argv[1:])
    dry = not a.yes if cmd == "delete" else a.dry_run

    # validate offline before any network call
    if cmd == "add":
        body = body_add(a.title, a.due, a.importance)
    elif cmd == "update":
        body = body_update(a.title, a.due, a.importance)
    elif cmd == "note":
        text = sys.stdin.buffer.read().decode("utf-8-sig") if a.text == "-" else a.text
        if not text.strip():
            raise Fail("empty note")

    at = access_token(SCOPE_READ if dry else SCOPE_WRITE)
    lst = match(_get_all(f"{GRAPH}/me/todo/lists", at), a.list, "displayName", what="list")
    base = f"{GRAPH}/me/todo/lists/{_q(lst['id'])}/tasks"
    lname = lst.get("displayName", "")
    if cmd == "add":
        return _send("POST", base, at, body, dry, f"add {a.title!r} to {lname!r}")

    if cmd == "delete":  # all tasks (a scratch task is usually completed), exact title only
        task = match(_get_all(base, at), a.task, "title", exact_only=True, what="task")
    else:
        q = urllib.parse.urlencode({"$filter": "status ne 'completed'"})
        task = match(_get_all(f"{base}?{q}", at), a.task, "title", what="open task")
    url = f"{base}/{_q(task['id'])}"
    title = task.get("title", "")
    if cmd == "done":
        return _send("PATCH", url, at, {"status": "completed"}, dry,
                     f"complete {title!r} in {lname!r}")
    if cmd == "update":
        return _send("PATCH", url, at, body, dry, f"update {title!r} in {lname!r}")
    if cmd == "note":
        fresh = _graph("GET", url, at)  # re-read right before the PATCH: append to the latest body
        return _send("PATCH", url, at, body_note(fresh, text), dry,
                     f"append a note to {title!r} in {lname!r} (final body below)")
    if cmd == "delete":
        status = task.get("status", "")
        return _send("DELETE", url, at, None, dry,
                     f"DELETE task {title!r} ({status}) from {lname!r}"
                     + (" - rerun with --yes to delete" if dry else ""))


# --- summary (one code path for live data and the fixture) -------------------------------

_IMP = {"high": 0, "normal": 1, "low": 2}


def summarise(raw: dict) -> dict:
    out = []
    for lst in raw["lists"]:
        tasks = []
        for t in lst.get("tasks", []):
            if t.get("status") == "completed":
                continue
            due = ((t.get("dueDateTime") or {}).get("dateTime") or "")[:10] or None
            tasks.append({"title": t.get("title", ""), "due": due,
                          "importance": t.get("importance", "normal")})
        tasks.sort(key=lambda t: (t["due"] is None, t["due"] or "", _IMP.get(t["importance"], 1)))
        out.append({"name": lst.get("displayName", ""), "open": len(tasks), "tasks": tasks})
    return {"fetched": time.strftime("%Y-%m-%d %H:%M"), "lists": out}


def brief(s: dict) -> str:
    lines = []
    for lst in s["lists"]:
        nxt = next((t for t in lst["tasks"] if t["due"]), None)
        tail = f" - next due {nxt['due']} {nxt['title']}" if nxt else ""
        lines.append(f"{lst['name']}: {lst['open']} open{tail}")
    total = sum(l["open"] for l in s["lists"])
    lines.append(f"total {total} open in {len(s['lists'])} lists ({s['fetched']})")
    return "\n".join(lines)


FIXTURE = {"lists": [
    {"id": "AQMk-1", "displayName": "Tasks", "wellknownListName": "defaultList", "tasks": [
        {"title": "Pay rent", "status": "notStarted", "importance": "high",
         "dueDateTime": {"dateTime": "2026-12-10T00:00:00.0000000", "timeZone": "UTC"}},
        {"title": "Call clinic", "status": "inProgress", "importance": "normal"},
        {"title": "Done thing", "status": "completed", "importance": "normal"}]},
    {"id": "AQMk-2", "displayName": "Groceries", "wellknownListName": "none", "tasks": []},
]}


def selftest():
    secret = b'{"refresh_token": "M.selftest-not-a-real-token"}'
    blob = _dpapi(secret, True)
    assert blob != secret and secret not in blob, "DPAPI output contains plaintext"
    assert _dpapi(blob, False) == secret, "DPAPI round-trip mismatch"
    s = summarise(FIXTURE)
    assert [l["open"] for l in s["lists"]] == [2, 0], s
    assert s["lists"][0]["tasks"][0] == {"title": "Pay rent", "due": "2026-12-10",
                                         "importance": "high"}, s
    assert not GUID.match("not-a-guid") and GUID.match("14d82eec-204b-4c2f-b7e8-296a70dab67e")
    _selftest_writes()
    print("selftest ok: DPAPI round-trip, fixture summary, GUID check, write matcher + bodies")
    print(brief(s))


def _refused(fn, *args, **kw):
    try:
        fn(*args, **kw)
    except Fail as e:
        return str(e)
    raise AssertionError(f"{fn.__name__}{args} was not refused")


def _selftest_writes():
    lists = [{"displayName": "🏢 Work"}, {"displayName": "Tasks"}, {"displayName": "Work archive"}]
    assert match(lists, "tasks", "displayName")["displayName"] == "Tasks"       # exact, any case
    assert match(lists, "🏢 work", "displayName")["displayName"] == "🏢 Work"     # exact beats substr
    assert "2 lists match" in _refused(match, lists, "work", "displayName", what="list")
    assert "no list matches" in _refused(match, lists, "groceries", "displayName", what="list")
    tasks = [{"title": "Release build workflow plans"}, {"title": "Release notes"}]
    assert match(tasks, "workflow", "title")["title"] == "Release build workflow plans"
    assert "no task matches" in _refused(match, tasks, "workflow", "title", exact_only=True,
                                         what="task")                          # delete: exact only
    assert match(tasks, "release NOTES", "title", exact_only=True)["title"] == "Release notes"
    assert body_add("x", "2026-12-10", "high") == {"title": "x", "importance": "high",
        "dueDateTime": {"dateTime": "2026-12-10T00:00:00", "timeZone": "UTC"}}
    assert "YYYY-MM-DD" in _refused(body_add, "x", "10/12/2026")
    assert "needs --title" in _refused(body_update)
    assert body_update(importance="low") == {"importance": "low"}
    assert body_note({}, "a\n") == {"body": {"content": "a", "contentType": "text"}}
    assert body_note({"body": {"content": "old\n", "contentType": "text"}}, "new")["body"][
        "content"] == "old\n\nnew"                                             # appended, kept
    h = body_note({"body": {"content": "<p>old</p>", "contentType": "html"}}, "a<b>\nc")["body"]
    assert h == {"content": "<p>old</p><p>a&lt;b&gt;<br>c</p>", "contentType": "html"}, h
    assert "empty note" in _refused(body_note, {}, "  ")


def main(argv):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")  # list titles carry emoji; cp1252 console
    cmd = argv[0] if argv else "--json"
    if cmd == "set-client":
        if len(argv) != 2 or not GUID.match(argv[1]):
            raise Fail("usage: set-client <application-client-id GUID>")
        _write_atomic(CLIENT_FILE, json.dumps({"client_id": argv[1]}).encode())
        print(f"client id saved to {CLIENT_FILE}")
    elif cmd == "login":
        login()
    elif cmd == "logout":
        TOKEN_FILE.unlink(missing_ok=True)
        print("token cache deleted")
    elif cmd == "selftest":
        selftest()
    elif cmd in ("add", "done", "update", "note", "delete"):
        write_cmd(argv)
    elif cmd in ("--json", "--brief"):
        s = summarise(fetch())
        print(brief(s) if cmd == "--brief" else json.dumps(s, ensure_ascii=False, separators=(",", ":")))
    else:
        raise Fail(__doc__)


if __name__ == "__main__":
    try:
        main(sys.argv[1:])
    except Fail as e:
        print(f"todo: {e}", file=sys.stderr)
        sys.exit(1)
