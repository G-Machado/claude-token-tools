#!/usr/bin/env python3
"""board.py - cross-project task board, modelled on Claude Code agent teams' shared task list
(code.claude.com/docs/en/agent-teams, read 2026-12-03), but persistent across sessions and
projects instead of one team per session.

Borrowed concepts:
  - states pending -> in_progress -> completed; a task with unfinished blocked_by is "blocked"
    and cannot be self-claimed; completing a task unblocks its dependents (computed, not stored)
  - claiming under a board-wide file lock (O_EXCL lock file), state re-read inside it
  - claim --next: a worker takes the next ready task of its project when it finishes one
  - plan approval: plan_required tasks go in_progress -> plan_review (worker posts a plan)
    and only `approve` (manager/user) lets implementation start
  - TaskCompleted-style quality gate: `done` refuses (exit 2) without a summary, and without
    evidence (file:line, commit, or command) unless --no-evidence; only an in_progress task
  - file ownership: `files` per task; claiming a task whose files overlap another active
    task is refused (exit 2) - the docs' "each teammate owns a different set of files"
  - team size: at most MAX_ACTIVE active tasks with a LIVE owner (the user's "at most three
    sessions at once" rule). Live = matches a live session in token-sessions.sh --json by
    short sid, full sid, name, or topic (owner "topic:<t>"), or claimed < 30 min ago. If the
    session check fails, every owner counts as live (never looser on error).

One JSON file per task in board/tasks/<id>.json (diffable in git, no shared-file merge).
Usage:
  board.py add <project> "<title>" [--brief "..."] [--after ID,ID] [--files a,b] [--plan]
  board.py list [--project P] [--ready] [--all]
  board.py claim <id>|--next --project P --owner NAME
  board.py plan <id> "<plan text>"        (worker; status -> plan_review)
  board.py approve <id> [--note "..."]    (manager/user; plan_review -> in_progress)
  board.py done <id> --summary "..." [--no-evidence]
  board.py release <id>|--stale [--yes]   (give an active task back: -> pending; --stale: gone owners, --yes to act)
  board.py note <id> "text"               (append a dated UPDATE line to the brief)
  board.py edit <id> [--title T] [--brief B] [--files a,b] [--after A,B]
  board.py reopen <id> [--note "why"]     (completed -> pending)
  board.py dispatch <id> --cwd <path> [--topic t] [--manager NAME] [--old-sid sid8] [--dry-run] [--force]
                                          (write the worker checkpoint, claim for topic:<t>, open the tab)
  board.py show <id>
Env (tests): BOARD_DIR, BOARD_SESSIONS_JSON (file instead of token-sessions.sh), BOARD_CHECKPOINTS,
BOARD_UNPARK (script path), BOARD_MANAGER, BOARD_MAX_ACTIVE.
"""
import json, os, re, subprocess, sys, tempfile, time
from pathlib import Path

sys.stdout.reconfigure(encoding="utf-8")
ROOT = Path(__file__).resolve().parent.parent
TASKS = Path(os.environ["BOARD_DIR"]) if os.environ.get("BOARD_DIR") else ROOT / "board" / "tasks"
CLH = Path.home() / ".claude"
CHECKPOINTS = Path(os.environ.get("BOARD_CHECKPOINTS") or CLH / "checkpoints")
UNPARK = Path(os.environ.get("BOARD_UNPARK") or CLH / "token-unpark-new.ps1")
MAX_ACTIVE = int(os.environ.get("BOARD_MAX_ACTIVE", "3"))
ACTIVE = ("in_progress", "plan_review")
GRACE = 30 * 60
# file:line, a commit-like hex run containing at least one letter, or a `command`
EVIDENCE = re.compile(r"[\w./-]+\.\w+:\d+|\b(?=[0-9a-f]*[a-f])(?=[0-9a-f]*\d)[0-9a-f]{7,40}\b|`[^`]+`")


def die(msg, code=2):
    print(f"board: {msg}", file=sys.stderr); sys.exit(code)


def opt(k, d=None):
    return sys.argv[sys.argv.index(k) + 1] if k in sys.argv else d


def csv(s):
    return [x for x in (s or "").split(",") if x]


def stamp():
    return time.strftime("%m-%d %H:%M")


def load_all():
    TASKS.mkdir(parents=True, exist_ok=True)
    return {p.stem: json.loads(p.read_text(encoding="utf-8")) for p in TASKS.glob("*.json")}


def save(t):
    t["updated"] = time.strftime("%Y-%m-%d %H:%M")
    tmp = TASKS / f"{t['id']}.json.tmp"
    tmp.write_text(json.dumps(t, indent=1, ensure_ascii=False), encoding="utf-8", newline="\n")
    os.replace(tmp, TASKS / f"{t['id']}.json")


class Lock:
    """One lock for the whole board: global checks (cap, file clash) need a consistent view."""
    def __init__(self): self.p = TASKS / "board.lock"
    def __enter__(self):
        TASKS.mkdir(parents=True, exist_ok=True)
        for _ in range(50):
            try:
                os.close(os.open(self.p, os.O_CREAT | os.O_EXCL)); return self
            except FileExistsError:
                try:
                    if time.time() - self.p.stat().st_mtime > 60: self.p.unlink(missing_ok=True)   # stale
                except FileNotFoundError:
                    pass
                time.sleep(0.1)
        die(f"{self.p.name} is held")
    def __exit__(self, *a): self.p.unlink(missing_ok=True)


_SESS = None


def sessions():
    """Live sessions, or False when the check failed (caller then treats every owner as live)."""
    global _SESS
    if _SESS is None:
        try:
            src = os.environ.get("BOARD_SESSIONS_JSON")
            cache = Path(tempfile.gettempdir()) / "board-sessions-cache.json"   # token-sessions.sh ~10 s: reuse 60 s
            if src:
                raw = Path(src).read_text(encoding="utf-8")
            elif cache.exists() and time.time() - cache.stat().st_mtime < 60:
                raw = cache.read_text(encoding="utf-8")
            else:
                raw = subprocess.run(["bash", str(CLH / "token-sessions.sh"), "--json"], capture_output=True,
                                     text=True, encoding="utf-8", timeout=20).stdout
                d = json.loads(raw)   # validate before caching
                cache.write_text(raw, encoding="utf-8")
            d = json.loads(raw)
            d = d if isinstance(d, list) else d.get("sessions", [])
            _SESS = [s for s in d if s.get("alive")]
        except Exception as e:
            print(f"board: warning: session check failed ({type(e).__name__}: {e}); counting every owner as live",
                  file=sys.stderr)
            _SESS = False
    return _SESS


def live(t):
    o = t.get("owner")
    if not o or time.time() - t.get("claimed_at", 0) < GRACE:
        return True
    S = sessions()
    if S is False:
        return True
    if o.startswith("topic:"):
        return any(s.get("topic") == o[6:] for s in S)
    return any(o in (s.get("short"), s.get("name"), s.get("sid")) or (len(o) >= 8 and str(s.get("sid", "")).startswith(o))
               for s in S)


def n_active(all_):
    act = [x for x in all_.values() if x["status"] in ACTIVE]
    return sum(live(x) for x in act) if len(act) >= MAX_ACTIVE else len(act)   # session check only when it matters


def state(t, all_):
    if t["status"] == "pending" and any(all_.get(b, {}).get("status") != "completed" for b in t["blocked_by"]):
        return "blocked"
    return t["status"]


def overlap(a, b):
    return [f for f in a if any(f == g or f.startswith(g.rstrip("*")) or g.startswith(f.rstrip("*")) for g in b)]


def line(t, all_, mark_gone=False):
    s = state(t, all_)
    gone = " (gone)" if mark_gone and t["status"] in ACTIVE and not live(t) else ""
    extra = f" ← {','.join(t['blocked_by'])}" if s == "blocked" else (f" @{t['owner']}{gone}" if t.get("owner") else "")
    return f"{t['id']:<28} {s:<12} {t['title'][:70]}{extra}{' [plan]' if t['plan_required'] else ''}"


def claim_checks(t, all_, tid):
    s = state(t, all_)
    if s != "pending": die(f"{tid} is {s}")
    if n_active(all_) >= MAX_ACTIVE:
        die(f"{MAX_ACTIVE} tasks already active with live owners - finish or release one (BOARD_MAX_ACTIVE)")
    clash = [(x["id"], overlap(t["files"], x["files"])) for x in all_.values()
             if x["status"] in ACTIVE and x["id"] != tid and overlap(t["files"], x["files"])]
    if clash: die(f"file ownership clash with {clash}")


def set_claimed(t, owner):
    t["status"], t["owner"], t["claimed_at"] = "in_progress", owner, int(time.time())
    if t["plan_required"]: t["history"].append("claimed: post a plan with `board.py plan` before editing")


def checkpoint_text(t, topic, cwd, mgr):
    B = f"python -I {(ROOT / 'tools' / 'board.py').as_posix()}"
    tid = t["id"]
    if t["plan_required"]:
        work = (f"3. Investigate read-only, then `$B plan {tid} \"<numbered plan, files, risks>\"`, SendMessage "
                f"`{mgr}` \"plan posted\", and wait for its approve. After approve: do the work.")
        stop = "plan posted (then, after approve, done + message sent)"
    else:
        work = "3. Do the work. Edit only the task's files (Facts)."
        stop = "done + message sent"
    return "\n".join([
        f"<!-- park: session=dispatch topic={topic} cwd={cwd} -->",
        f"# {Path(cwd).name} — {topic} — {time.strftime('%Y-%m-%d %H:%M')} (dispatched by {mgr}, board task {tid})",
        "", "## Next", f"B=`{B}`",
        f"1. You are a WORKER on board task {tid}: follow {(ROOT / 'docs' / 'WORKER.md').as_posix()}. "
        f"The task is already claimed for this tab (owner `topic:{topic}`): do not claim it again.",
        f"2. `$B show {tid}` for the full brief.",
        work,
        f"4. `$B done {tid} --summary \"<file:line · verified by `command` · assumed ...>\"`, SendMessage `{mgr}` "
        "(the manager) the summary, then /arc.",
        "Commits need the user's go in this tab; never push.",
        f"Stop after: {stop}.",
        "", "## Facts",
        f"- Task: {t['title']}",
        f"- Files: {', '.join(t['files']) or '(none given: read-only unless the brief says otherwise)'}",
        f"- Brief: {t['brief']}",
        "", "## Waiting on the user", ""])


def caller_name():
    sid = os.environ.get("CLAUDE_CODE_SESSION_ID", "")
    S = sessions() or []
    return next((s.get("name") for s in S if sid and s.get("sid") == sid), None)


cmd = sys.argv[1] if len(sys.argv) > 1 else "list"
all_ = load_all()

if cmd == "add":
    proj, title = sys.argv[2], sys.argv[3]
    with Lock():
        all_ = load_all()
        n = 1 + max([int(k.rsplit("-", 1)[1]) for k in all_ if k.startswith(proj + "-") and k.rsplit("-", 1)[1].isdigit()] or [0])
        after = csv(opt("--after"))
        missing = [x for x in after if x not in all_]
        if missing: die(f"unknown blocked_by {missing}")
        t = {"id": f"{proj}-{n}", "project": proj, "title": title, "brief": opt("--brief", ""),
             "status": "pending", "owner": None, "blocked_by": after,
             "files": csv(opt("--files")), "plan_required": "--plan" in sys.argv,
             "plan": None, "summary": None, "created": time.strftime("%Y-%m-%d %H:%M"), "history": []}
        save(t)
    print(t["id"])

elif cmd == "list":
    p = opt("--project")
    rows = [t for t in all_.values() if (not p or t["project"] == p)
            and ("--all" in sys.argv or t["status"] != "completed")]
    if "--ready" in sys.argv: rows = [t for t in rows if state(t, all_) == "pending"]
    for t in sorted(rows, key=lambda t: (t["project"], t["created"])): print(line(t, all_, mark_gone=True))
    act = [t for t in all_.values() if t["status"] in ACTIVE]
    nlive = sum(live(t) for t in act)
    print(f"-- {len(rows)} shown · active {nlive}/{MAX_ACTIVE}" + (f" (+{len(act) - nlive} gone: release --stale)" if nlive < len(act) else ""))

elif cmd == "release" and len(sys.argv) > 2 and sys.argv[2] == "--stale":
    # owner names are not unique and topics stay empty until a tab parks, so "gone" can be wrong
    # for custom --owner names: list first, act only with --yes
    with Lock():
        all_ = load_all()
        gone = [t for t in all_.values() if t["status"] in ACTIVE and not live(t)]
        if gone and "--yes" not in sys.argv:
            for t in gone: print(line(t, all_))
            print("-- these owners match no live session (by sid, name or topic); check ListAgents, then release --stale --yes")
            sys.exit(0)
        for t in gone:
            t["history"].append(f"{stamp()} release --stale (owner {t['owner']} gone)")
            t["status"], t["owner"] = "pending", None
            save(t); print(line(t, all_))
    if not gone: print("-- no gone owners")

elif cmd in ("claim", "plan", "approve", "done", "release", "show", "note", "edit", "reopen", "dispatch"):
    tid = sys.argv[2]
    owner = opt("--owner", os.environ.get("CLAUDE_CODE_SESSION_ID", "user")[:8])
    if tid == "--next":
        p = opt("--project") or die("claim --next needs --project")
        ready = sorted((t for t in all_.values() if t["project"] == p and state(t, all_) == "pending"),
                       key=lambda t: t["created"])
        if not ready: die(f"no ready task for {p}", 1)
        tid = ready[0]["id"]
    if tid not in all_: die(f"no task {tid}")
    if cmd == "show":
        print(json.dumps(all_[tid], indent=1, ensure_ascii=False)); sys.exit(0)
    launch = None
    with Lock():
        all_ = load_all()   # re-read under the lock
        t = all_[tid]
        s = state(t, all_)
        if cmd == "claim":
            claim_checks(t, all_, tid)
            set_claimed(t, owner)
        elif cmd == "plan":
            if s != "in_progress" or not t["plan_required"]: die(f"{tid} is {s}, plan_required={t['plan_required']}")
            t["plan"], t["status"] = sys.argv[3], "plan_review"
        elif cmd == "approve":
            if s != "plan_review": die(f"{tid} is {s}, nothing to approve")
            t["status"] = "in_progress"; t["plan_required"] = False
            t["history"].append(f"plan approved{': ' + opt('--note') if opt('--note') else ''}")
        elif cmd == "done":
            summ = opt("--summary") or die("done needs --summary (what changed, verified vs assumed)")
            if t["plan_required"]: die(f"{tid} needs an approved plan first (`plan`, then `approve`)")
            if s != "in_progress": die(f"{tid} is {s}; only an in_progress task can be done (claim it, or reopen)")
            if "--no-evidence" not in sys.argv and not EVIDENCE.search(summ):
                die("summary has no evidence (file:line, commit hash, or `command`); add it or pass --no-evidence")
            t["status"], t["summary"] = "completed", summ
            freed = [x["id"] for x in all_.values() if tid in x["blocked_by"]
                     and all(all_.get(b, {}).get("status") == "completed" or b == tid for b in x["blocked_by"])]
            if freed: print("unblocked: " + ", ".join(freed))
        elif cmd == "release":
            if s not in ACTIVE: die(f"{tid} is {s}; release only gives back an active task (use reopen for completed)")
            t["status"], t["owner"] = "pending", None
        elif cmd == "note":
            text = sys.argv[3] if len(sys.argv) > 3 else die('note needs "text"')
            t["brief"] = (t["brief"] + " " if t["brief"] else "") + f"UPDATE {stamp()}: {text}"
        elif cmd == "edit":
            ch = []
            if opt("--title"): t["title"] = opt("--title"); ch.append("title")
            if opt("--brief") is not None and "--brief" in sys.argv: t["brief"] = opt("--brief"); ch.append("brief")
            if "--files" in sys.argv: t["files"] = csv(opt("--files")); ch.append("files")
            if "--after" in sys.argv:
                after = csv(opt("--after"))
                bad = [x for x in after if x not in all_ or x == tid]
                if bad: die(f"bad --after {bad} (unknown or self)")
                t["blocked_by"] = after; ch.append("after")
            if not ch: die("edit needs --title, --brief, --files or --after")
            cmd = "edit " + ",".join(ch)
        elif cmd == "reopen":
            if s != "completed": die(f"{tid} is {s}, only completed tasks reopen")
            t["history"].append(f"reopened{': ' + opt('--note') if opt('--note') else ''} (summary was: {t['summary']})")
            t["status"], t["owner"], t["summary"] = "pending", None, None
        elif cmd == "dispatch":
            cwd = opt("--cwd") or die("dispatch needs --cwd <project path>")
            if not os.path.isdir(cwd): die(f"--cwd {cwd} is not a directory")
            topic = opt("--topic") or tid.lower()
            if not re.fullmatch(r"[\w.-]+", topic): die(f"bad topic {topic!r}")
            mgr = opt("--manager") or os.environ.get("BOARD_MANAGER") or caller_name() \
                or die("cannot tell the manager's session name: pass --manager <name from ListAgents>")
            cp = CHECKPOINTS / f"{Path(cwd).resolve().name}.{topic}.md"
            if cp.exists() and "--force" not in sys.argv: die(f"{cp} exists (another arc on that topic?) - pick --topic or --force")
            claim_checks(t, all_, tid)
            text = checkpoint_text(t, topic, cwd, mgr)
            argv = ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", str(UNPARK), "-Topic", topic, "-Cwd", cwd] \
                + (["-OldSid", opt("--old-sid")] if opt("--old-sid") else [])
            if "--dry-run" in sys.argv:
                print(f"[dry-run] would write {cp}:\n{text}\n[dry-run] would claim {tid} as topic:{topic} and run: {' '.join(argv)}")
                sys.exit(0)
            CHECKPOINTS.mkdir(parents=True, exist_ok=True)
            cp.write_text(text, encoding="utf-8", newline="\n")
            set_claimed(t, f"topic:{topic}")
            t["history"].append(f"dispatched to topic {topic} in {cwd} (manager {mgr})")
            launch = (argv, cp)
        t["history"].append(f"{stamp()} {cmd} by {owner}")
        save(t)
    if launch:
        argv, cp = launch
        try:
            r = subprocess.run(argv, capture_output=True, text=True, timeout=120)
            ok, err = r.returncode == 0, (r.stderr or r.stdout).strip()[-400:]
        except Exception as e:
            ok, err = False, f"{type(e).__name__}: {e}"
        if not ok:
            with Lock():
                t = load_all()[tid]
                t["status"], t["owner"] = "pending", None
                t["history"].append(f"{stamp()} dispatch failed, released: {err[:200]}")
                save(t)
            cp.unlink(missing_ok=True)
            die(f"unpark script failed, claim released and {cp.name} removed: {err}")
        print(f"dispatched: {cp}")
    print(line(t, load_all()))
else:
    die(__doc__, 1)
