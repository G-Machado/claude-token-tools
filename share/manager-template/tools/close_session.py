"""Close a finished worker session (user authorisation 2026-12-04: the manager may close
unused sessions once they are done and documented).

    python -I tools/close_session.py <sid-prefix|name>          # dry run: checks only
    python -I tools/close_session.py <sid-prefix|name> --yes    # checks, then ends the process tree

Refuses (exit 2) unless every gate passes:
  1. exactly one live session matches (~/.claude/sessions/<pid>.json, sid prefix >= 6 or exact name);
  2. it is not this session;
  3. its status is idle;
  4. no board task it owns (sid prefix or topic:<t>) is pending/in_progress/plan_review;
  5. documented: a checkpoint, report or inbox note (incl. inbox/done) names its sid, or
     --doc <path> is given, and that file is no older than the session's last activity - 10 min.
Then it asks TokenChat to close the tab holding the session ({"Close":{"SessionId":..}} on the
TokenChat-<user> pipe: process ends, tab row goes, a restart does not bring it back); when no
TokenChat holds it (a console session, TokenChat not running), it ends the process tree as before.
Each close is appended to manager/closed.log, with the path that closed it.
"""
import json, os, subprocess, sys, time
from pathlib import Path

HOME = Path.home()
SESS = HOME / ".claude" / "sessions"
CKPT = HOME / ".claude" / "checkpoints"
ROOT = Path(__file__).resolve().parent.parent
BOARD = ROOT / "board" / "tasks"
LOG = ROOT / "manager" / "closed.log"
ACTIVE = {"pending", "in_progress", "plan_review"}
SLACK = 600  # s: a park is written just before the session's last status flip


def die(msg):
    print(f"close_session: REFUSED - {msg}", file=sys.stderr); sys.exit(2)


def alive(pid):
    out = subprocess.run(["tasklist", "/FI", f"PID eq {pid}", "/FO", "CSV", "/NH"],
                         capture_output=True, text=True).stdout
    return str(pid) in out and ("claude" in out.lower() or "node" in out.lower())


def tokenchat_close(sid):
    """'closed' / 'no-tab' / 'ambiguous' from TokenChat's instance pipe, or None when it cannot be reached."""
    import threading
    pipe = r"\\.\pipe\TokenChat-" + os.environ.get("USERNAME", "")
    out = {}

    def talk():
        try:
            with open(pipe, "r+b", buffering=0) as f:
                f.write((json.dumps({"Close": {"SessionId": sid}}) + "\n").encode("utf-8"))
                out["r"] = f.readline().decode("utf-8", "replace").strip()
        except OSError:
            pass
    th = threading.Thread(target=talk, daemon=True); th.start(); th.join(10)
    return out.get("r") or None


def main(a):
    if not a or a[0].startswith("-"): print(__doc__); sys.exit(1)
    key, yes = a[0], "--yes" in a
    doc = Path(a[a.index("--doc") + 1]) if "--doc" in a else None
    rows = []
    for f in SESS.glob("*.json"):
        try: d = json.loads(f.read_text(encoding="utf-8"))
        except Exception: continue
        sid, name = d.get("sessionId", ""), d.get("name", "")
        if name == key or (len(key) >= 6 and sid.startswith(key)): rows.append(d)
    rows = [d for d in rows if alive(d["pid"])]
    if len(rows) != 1: die(f"{len(rows)} live sessions match {key!r} (need exactly 1)")
    d = rows[0]; sid = d["sessionId"]; short = sid[:8]
    if sid == os.environ.get("CLAUDE_CODE_SESSION_ID"): die("that is this session")
    if d.get("status") != "idle": die(f"status is {d.get('status')!r}, not idle")
    last = d.get("updatedAt", 0) / 1000
    for t in BOARD.glob("*.json"):
        j = json.loads(t.read_text(encoding="utf-8"))
        own = str(j.get("owner") or "")
        if j.get("status") in ACTIVE and own and (own.startswith(short) or sid.startswith(own)):
            die(f"owns active task {j['id']} ({j['status']})")
    if doc is None:
        cands = [*CKPT.glob("*.md"), *CKPT.glob("reports/*.md"), *(ROOT / "inbox").glob("*.md"),
                 *(ROOT / "inbox" / "done").glob("*.md")]
        cands = [p for p in cands if p.stat().st_mtime >= last - SLACK]
        doc = next((p for p in sorted(cands, key=lambda p: -p.stat().st_mtime)
                    if short in p.read_text(encoding="utf-8", errors="ignore")), None)
        if doc is None: die(f"no checkpoint/report/inbox note naming {short} written since its last activity; pass --doc <path>")
    elif not doc.exists() or doc.stat().st_mtime < last - SLACK:
        die(f"--doc {doc} missing or older than the session's last activity")
    # gate 4b: a task owned by topic:<t>, where t is the doc's topic (park header or file name)
    head = doc.read_text(encoding="utf-8", errors="ignore")[:400]
    topic = head.split("topic=")[1].split()[0] if "topic=" in head else (doc.stem.split(".")[1] if doc.stem.count(".") >= 1 else "")
    for t in BOARD.glob("*.json"):
        j = json.loads(t.read_text(encoding="utf-8"))
        if topic and j.get("status") in ACTIVE and j.get("owner") == f"topic:{topic}":
            die(f"its topic {topic!r} owns active task {j['id']} ({j['status']})")
    line = (f"{time.strftime('%Y-%m-%d %H:%M')} · {d.get('name')} · sid {short} · pid {d['pid']} · "
            f"cwd {d.get('cwd')} · doc {doc}")
    if not yes: print(f"would close: {line}"); return
    how = tokenchat_close(sid)
    if how == "closed":
        line += " · via TokenChat"
    else:
        r = subprocess.run(["taskkill", "/PID", str(d["pid"]), "/T", "/F"], capture_output=True, text=True)
        if r.returncode: die(f"taskkill failed: {r.stderr.strip() or r.stdout.strip()}")
        line += f" · via taskkill (TokenChat: {how or 'unreachable'})"
    with LOG.open("a", encoding="utf-8") as f: f.write(line + "\n")
    print(f"closed: {line}")


if __name__ == "__main__":
    main(sys.argv[1:])
