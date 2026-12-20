#!/usr/bin/env python3
"""distill.py - local-LLM inbox notes for sessions that ended without /park or /arc.

Zero Anthropic quota: Ollama on this machine. Output is tagged `source: local-llm` and the
manager only takes its debt/blocked lines, as unverified (see .claude/commands/ingest.md).

Usage: python -I tools/distill.py [--since 24h] [--model qwen3.5:9b] [--dry-run] [--file X.jsonl]
Picks transcripts modified within --since whose project has no checkpoint newer than the
transcript, takes the last ~10k chars of user/assistant text, asks for the inbox format.
"""
import json, re, sys, time, urllib.request
from pathlib import Path

sys.stdout.reconfigure(encoding="utf-8")
CL = Path.home() / ".claude"
ROOT = Path(__file__).resolve().parent.parent
arg = lambda k, d: sys.argv[sys.argv.index(k) + 1] if k in sys.argv else d
SINCE = arg("--since", "24h"); MODEL = arg("--model", "qwen3.5:9b"); DRY = "--dry-run" in sys.argv
secs = int(SINCE[:-1]) * {"h": 3600, "d": 86400}[SINCE[-1]]
NOW = time.time()

PROMPT = """You summarise a coding-assistant session for a project manager. From the transcript tail
below, write AT MOST 10 lines in exactly this format (omit a line if nothing fits; no prose, no
markdown headers, never invent file names that are not in the text):
changed: <what was built or changed, with file paths if present>
decided: <decisions and why>
debt: <shortcuts, TODOs, known bugs, things left half-done>
blocked: <what waits on the user or on something external>
next: <the next step the session intended>

TRANSCRIPT TAIL:
"""


def tail_text(f, limit=10000):
    out = []
    with f.open(encoding="utf-8", errors="replace") as fh:
        for line in fh:
            try:
                o = json.loads(line)
            except ValueError:
                continue
            m = o.get("message") or {}
            role = m.get("role") or o.get("type")
            if role not in ("user", "assistant"):
                continue
            c = m.get("content")
            if isinstance(c, list):
                c = " ".join(x.get("text", "") for x in c if isinstance(x, dict) and x.get("type") == "text")
            if isinstance(c, str) and c.strip() and not c.startswith("<"):
                out.append(f"{role.upper()}: {c.strip()[:1500]}")
    s = "\n".join(out)
    return s[-limit:]


def ensure_server():
    """Ollama is not always running (often stopped): start it once, wait up to 20 s."""
    import subprocess, shutil
    try:
        urllib.request.urlopen("http://localhost:11434/api/version", timeout=3); return
    except OSError:
        if not shutil.which("ollama"):
            print("distill: skipped - Ollama is not installed (optional: https://ollama.com)")
            sys.exit(0)
        subprocess.Popen(["ollama", "serve"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                         creationflags=0x08000000)   # CREATE_NO_WINDOW
    for _ in range(20):
        time.sleep(1)
        try:
            urllib.request.urlopen("http://localhost:11434/api/version", timeout=3); return
        except OSError:
            pass
    sys.exit("distill: ollama did not start")


def ask(text):
    body = json.dumps({"model": MODEL, "stream": False, "think": False,
                       "options": {"num_ctx": 8192, "temperature": 0.2},
                       "messages": [{"role": "user", "content": PROMPT + text}]}).encode()
    req = urllib.request.Request("http://localhost:11434/api/chat", data=body,
                                 headers={"Content-Type": "application/json"})
    with urllib.request.urlopen(req, timeout=600) as r:
        o = json.load(r)
    return o["message"]["content"].strip(), o.get("eval_count", 0), o.get("total_duration", 0) / 1e9


files = [Path(arg("--file", ""))] if "--file" in sys.argv else [
    f for f in (CL / "projects").glob("*/*.jsonl") if NOW - f.stat().st_mtime < secs]
cps = list((CL / "checkpoints").glob("*.md"))
live = set()   # sessions still open: their own /park or /arc will report
for sj in (CL / "sessions").glob("*.json"):
    try:
        live.add(json.loads(sj.read_text(encoding="utf-8")).get("sessionId"))
    except (ValueError, OSError):
        pass
picked = 0
for f in sorted(files, key=lambda p: p.stat().st_mtime):
    cwd = next((json.loads('"' + m.group(1) + '"') for line in f.open(encoding="utf-8", errors="replace")
                for m in [re.search(r'"cwd":"((?:[^"\\]|\\.)*)"', line)] if m), None)
    if not cwd or "ManagerInstance" in cwd or ("--file" not in sys.argv and f.stem in live):
        continue
    proj = Path(cwd).name
    if "--file" not in sys.argv and any(c.name.startswith(proj + ".") and c.stat().st_mtime >= f.stat().st_mtime for c in cps):
        continue   # parked/arc'd after its last activity: the real note exists
    text = tail_text(f)
    if len(text) < 400:
        continue
    picked += 1
    if DRY:
        print(f"would distill {proj} {f.name} ({len(text)} chars)"); continue
    ensure_server()
    note, toks, sec = ask(text)
    name = f"{proj}.distill.{time.strftime('%Y%m%d-%H%M', time.localtime(f.stat().st_mtime))}.md"
    (ROOT / "inbox").mkdir(exist_ok=True)
    (ROOT / "inbox" / name).write_text(
        f"source: local-llm {MODEL} · {f.stem} · unverified\n{note}\n", encoding="utf-8", newline="\n")
    print(f"{name}: {toks} tok in {sec:.0f}s")
if picked == 0:
    print(f"distill: 0 unparked sessions in the last {SINCE}", file=sys.stderr)
