#!/usr/bin/env python3
"""atlas_build.py - regenerate ATLAS.md and the AUTO section of projects/<proj>/CARD.md.

Zero Claude tokens: reads only local files.
  sources: ~/.claude/projects/<slug>/*.jsonl (cwd + last activity),
           ~/.claude/projects/<slug>/memory/*.md (frontmatter description),
           ~/.claude/checkpoints/<proj>.<topic>.md (Next / Waiting sections),
           git (branch, last commit, dirty count) in each project's cwd.
  writes:  ATLAS.md (whole file, generated)
           projects/<proj>/CARD.md: only between the AUTO markers; everything else is the
           manager's hand-curated text and is preserved.
Active = any activity in the last --days (default 60). include.txt / exclude.txt (one project
name per line) in the repo root override that.

Usage: python -I tools/atlas_build.py [--days 60] [--dry-run]
Fails loudly (exit 1) when it finds 0 projects or 0 checkpoints.
"""
import json, os, re, subprocess, sys, time
from pathlib import Path

HOME = Path.home()
CL = HOME / ".claude"
ROOT = Path(__file__).resolve().parent.parent
DAYS = 60
DRY = "--dry-run" in sys.argv
if "--days" in sys.argv:
    DAYS = int(sys.argv[sys.argv.index("--days") + 1])
NOW = time.time()
sys.stdout.reconfigure(encoding="utf-8")
AUTO_START, AUTO_END = "<!-- AUTO:START (atlas_build.py - do not edit inside) -->", "<!-- AUTO:END -->"


def ago(ts):
    d = (NOW - ts) / 86400
    return "today" if d < 1 else f"{int(d)}d"


def read_list(name):
    p = ROOT / name
    if not p.exists():
        return set()
    return {l.strip() for l in p.read_text(encoding="utf-8").splitlines() if l.strip() and not l.startswith("#")}


def cwd_of(slug_dir):
    """Real cwd from the newest transcript's first lines (slug decoding is ambiguous on '-')."""
    files = sorted(slug_dir.glob("*.jsonl"), key=lambda p: p.stat().st_mtime, reverse=True)
    for f in files[:3]:
        try:
            with f.open(encoding="utf-8", errors="replace") as fh:
                for i, line in enumerate(fh):
                    if i > 60:
                        break
                    m = re.search(r'"cwd":"((?:[^"\\]|\\.)*)"', line)
                    if m:
                        return json.loads('"' + m.group(1) + '"'), files
        except OSError:
            pass
    return decode_slug(slug_dir.name), files


def decode_slug(slug):
    """No transcript left: rebuild the path from the slug, choosing '/' or '-' (or '_'/'.')
    at each dash by what exists on disk. None if it cannot be resolved."""
    m = re.match(r"^([A-Za-z])--(.*)$", slug)
    if not m:
        return None
    path, parts = m.group(1).upper() + ":/", m.group(2).split("-")
    cur = parts[0]
    for part in parts[1:]:
        if os.path.isdir(path + cur):
            path, cur = path + cur + "/", part
        else:
            cur = cur + "-" + part
    full = path + cur
    for alt in (full, full.replace("-", "_")):
        if os.path.isdir(alt):
            return alt
    return None


def section(text, head):
    m = re.search(r"^## " + re.escape(head) + r"[^\n]*\n(.*?)(?=^## |\Z)", text, re.S | re.M)
    return m.group(1).strip() if m else ""


def first_line(s, n=140):
    for l in s.splitlines():
        l = l.strip()
        if l and not l.startswith("```"):
            return (l[:n] + "…") if len(l) > n else l
    return ""


def git(cwd, *args):
    try:
        r = subprocess.run(["git", "-C", cwd, *args], capture_output=True, text=True, timeout=20,
                           encoding="utf-8", errors="replace")
        return r.stdout.strip() if r.returncode == 0 else None
    except Exception:
        return None


def mem_desc(p):
    t = p.read_text(encoding="utf-8", errors="replace")
    m = re.search(r"^description:\s*(.+)$", t, re.M)
    return m.group(1).strip() if m else first_line(t)


# ---- 1. projects from ~/.claude/projects
projects = {}  # name -> dict
for d in ((CL / "projects").iterdir() if (CL / "projects").is_dir() else []):   # fresh machine: no sessions yet
    if not d.is_dir():
        continue
    cwd, files = cwd_of(d)
    if not cwd:
        continue
    name = Path(cwd).name or cwd
    last = max((f.stat().st_mtime for f in files), default=0)
    p = projects.setdefault(name, {"name": name, "cwds": set(), "last": 0, "mem": [], "cps": []})
    p["cwds"].add(cwd)
    p["last"] = max(p["last"], last)
    md = d / "memory"
    if md.is_dir():
        p["mem"] += [(f, mem_desc(f)) for f in sorted(md.glob("*.md")) if f.name != "MEMORY.md"]

# ---- 2. checkpoints -> project (exact basename, else longest "<name>-" prefix = worktree)
cps = sorted((CL / "checkpoints").glob("*.md"))
names = sorted(projects, key=len, reverse=True)
for f in cps:
    proj, _, topic = f.stem.partition(".")
    proj = proj or "claude-home"   # ".claude.<topic>.md": sessions started in ~/.claude
    owner = proj if proj in projects else next((n for n in names if proj.startswith(n + "-")), None)
    if owner is None:
        owner = proj
        projects.setdefault(proj, {"name": proj, "cwds": set(), "last": 0, "mem": [], "cps": []})
    t = f.read_text(encoding="utf-8", errors="replace")
    projects[owner]["cps"].append({
        "file": f, "topic": topic, "lane": proj, "mtime": f.stat().st_mtime,
        "next": first_line(section(t, "Next")), "wait": first_line(section(t, "Waiting on the user")),
        "goal": first_line(section(t, "Goal")),
    })
    projects[owner]["last"] = max(projects[owner]["last"], f.stat().st_mtime)

if not projects or not cps:
    sys.exit(f"atlas_build: found {len(projects)} projects, {len(cps)} checkpoints - refusing to write an empty atlas")

# ---- 2b. merge projects that are one repo (worktrees, subfolders): key = git common dir.
#      Canonical name = repo root folder name; the others survive as lanes.
groups = {}
for n, p in projects.items():
    key = None
    for c in sorted(p["cwds"], key=len):
        if os.path.isdir(c):
            cd = git(c, "rev-parse", "--path-format=absolute", "--git-common-dir")
            if cd:
                key = os.path.normcase(os.path.normpath(cd))
                break
    if key:
        groups.setdefault(key, []).append(n)
for key, members in groups.items():
    if len(members) < 2:
        continue
    root_name = Path(key).parent.name if Path(key).name == ".git" else Path(key).name
    canon = root_name if root_name in members else min(members, key=len)
    for n in members:
        if n == canon:
            continue
        q = projects.pop(n)
        c = projects[canon]
        c["cwds"] |= q["cwds"]
        c["last"] = max(c["last"], q["last"])
        c["mem"] += q["mem"]
        c["cps"] += q["cps"]
        c.setdefault("lanes", []).append(n)
# worktree lanes whose folder is gone (no git key): "<base>-<lane>" folds into <base>
keyed = {n for m in groups.values() for n in m if n in projects}
for n in sorted(projects, key=len, reverse=True):
    if n in keyed:
        continue
    base = next((b for b in sorted(projects, key=len, reverse=True) if b != n and n.startswith(b + "-")), None)
    if base:
        q = projects.pop(n)
        c = projects[base]
        c["cwds"] |= q["cwds"]; c["last"] = max(c["last"], q["last"]); c["mem"] += q["mem"]; c["cps"] += q["cps"]
        c.setdefault("lanes", []).append(n)

# ---- 3. select
inc, exc = read_list("include.txt"), read_list("exclude.txt")
skip_pat = re.compile(r"^(~|AppData|scratch|tmp|Temp)|save-backups|\.claude$|^memory$", re.I)


def active(p):
    if p["name"] in exc:
        return False
    if p["name"] in inc:
        return True
    if skip_pat.search(p["name"]) or any("AppData" in c or "scratch" in c for c in p["cwds"]):
        return False
    return NOW - p["last"] < DAYS * 86400


sel = sorted((p for p in projects.values() if active(p)), key=lambda p: -p["last"])
dropped = sorted(n for n, p in projects.items() if p not in sel)

# ---- 4. git per project (first existing cwd that is a repo)
for p in sel:
    p["git"] = None
    for c in sorted(p["cwds"], key=len):
        if not os.path.isdir(c):
            continue
        br = git(c, "rev-parse", "--abbrev-ref", "HEAD")
        if br is None:
            continue
        log = git(c, "log", "-1", "--format=%cs %h %s") or ""
        dirty = git(c, "status", "--porcelain", "--untracked-files=no")
        p["git"] = {"cwd": c, "branch": br, "last": log[:90], "dirty": len(dirty.splitlines()) if dirty else 0}
        break
    p["cps"].sort(key=lambda c: -c["mtime"])

# ---- 4b. board counts (tools/board.py tasks): ready / active / blocked per project
board, tasks = {}, {}
for f in (ROOT / "board" / "tasks").glob("*.json"):
    t = json.loads(f.read_text(encoding="utf-8")); tasks[t["id"]] = t
for t in tasks.values():
    b = board.setdefault(t["project"], {})
    if t["status"] in ("in_progress", "plan_review"):
        k = "active"
    elif t["status"] == "pending":
        k = "blocked" if any(tasks.get(x, {}).get("status") != "completed" for x in t["blocked_by"]) else "ready"
    else:
        continue
    b[k] = b.get(k, 0) + 1

# ---- 5. ATLAS.md
L = [f"# ATLAS — all active projects", "",
     f"Generated {time.strftime('%Y-%m-%d %H:%M')} by `tools/atlas_build.py` (window {DAYS}d). "
     "Do not hand-edit; curated text goes in `projects/<proj>/CARD.md` outside the AUTO block "
     "and in `ATLAS-NOTES.md`.", "",
     "| project | last | git | arcs | board r/a/b | open arc → next | waiting on user |",
     "|---|---|---|---|---|---|---|"]
for p in sel:
    g = p["git"]
    gs = f"{g['branch']}{' +' + str(g['dirty']) if g['dirty'] else ''}" if g else "—"
    top = p["cps"][0] if p["cps"] else None
    nxt = f"`{top['topic']}` {ago(top['mtime'])}: {top['next'][:90]}" if top else "—"
    wait = next((c["wait"][:70] for c in p["cps"][:3] if c["wait"]), "")
    bd = board.get(p["name"], {})
    bs = f"{bd.get('ready', 0)}/{bd.get('active', 0)}/{bd.get('blocked', 0)}" if bd else "—"
    L.append(f"| [{p['name']}](projects/{p['name']}/CARD.md) | {ago(p['last'])} | {gs} | {len(p['cps'])} | {bs} | "
             f"{nxt.replace('|', '/')} | {wait.replace('|', '/')} |")
L += ["", f"Not indexed ({len(dropped)}): " + ", ".join(dropped), "",
      "Drill-down: `projects/<proj>/CARD.md` → its checkpoints (`~/.claude/checkpoints/<proj>.<topic>.md`) "
      "→ memory dir → repo. Search: `rg -n <term> ~/.claude/checkpoints projects`."]
# ---- 5b. ATLAS-NOTES waiting lines tagged [<task-id>,...]: flag those whose tasks are all completed
notes_p = Path(os.environ.get("ATLAS_NOTES") or ROOT / "ATLAS-NOTES.md")
TAG = re.compile(r"\[([A-Za-z][\w-]*-\d+(?:\s*,\s*[A-Za-z][\w-]*-\d+)*)\]")
resolved, untagged = [], 0
if notes_p.exists():
    for l in section(notes_p.read_text(encoding="utf-8"), "Conflicts").splitlines():
        if not l.startswith("- "):
            continue
        m = TAG.search(l)
        if not m:
            untagged += 1
            continue
        ids = [x.strip() for x in m.group(1).split(",")]
        if all(tasks.get(i, {}).get("status") == "completed" for i in ids):
            resolved.append(l[2:])
if resolved or untagged:
    L += ["", f"ATLAS-NOTES waiting lines: {len(resolved)} resolved (all tagged tasks completed - delete them), "
              f"{untagged} untagged (add `[<task-id>]`)."]
    L += [f"- resolved: {r[:160]}" for r in resolved]
atlas = "\n".join(L) + "\n"

# ---- 6. CARD.md AUTO blocks
cards = {}
for p in sel:
    A = [AUTO_START, f"_as of {time.strftime('%Y-%m-%d %H:%M')}_", ""]
    A.append("**Paths:** " + ", ".join(f"`{c}`" for c in sorted(p["cwds"])))
    if p["git"]:
        g = p["git"]
        A.append(f"**Git:** `{g['branch']}` · last `{g['last']}` · {g['dirty']} modified tracked files")
    A += ["", "**Arcs (newest first, max 8):**"]
    for c in p["cps"][:8]:
        lane = f" (lane `{c['lane']}`)" if c["lane"] != p["name"] else ""
        A.append(f"- `{c['topic']}`{lane} · {time.strftime('%m-%d', time.localtime(c['mtime']))} · goal: {c['goal'][:100]}")
        if c["next"]:
            A.append(f"  - next: {c['next'][:140]}")
        if c["wait"]:
            A.append(f"  - **waiting on user:** {c['wait'][:140]}")
    if len(p["cps"]) > 8:
        A.append(f"- …{len(p['cps']) - 8} older: `ls ~/.claude/checkpoints/{p['name']}*`")
    if p["mem"]:
        A += ["", "**Project memories:**"]
        A += [f"- `{f.name}` — {d[:120]}" for f, d in p["mem"]]
    A += [AUTO_END]
    auto = "\n".join(A)
    path = ROOT / "projects" / p["name"] / "CARD.md"
    if path.exists():
        old = path.read_text(encoding="utf-8")
        if AUTO_START in old and AUTO_END in old:
            new = old[:old.index(AUTO_START)] + auto + old[old.index(AUTO_END) + len(AUTO_END):]
        else:
            new = old.rstrip() + "\n\n" + auto + "\n"
    else:
        new = (f"# {p['name']}\n\n## What it is\n_(manager: fill in — 2-3 lines)_\n\n"
               "## Current milestone\n_(manager)_\n\n## Decided — do not reopen\n_(manager)_\n\n"
               "## Known traps\n_(manager: link memory files)_\n\n## Tech debt\nsee `debt/" + p["name"] + ".md`\n\n"
               "## Generated\n" + auto + "\n")
    unstamp = lambda s: re.sub(r"^_as of [^\n]*_$", "", s, flags=re.M)
    if not path.exists() or unstamp(new) != unstamp(path.read_text(encoding="utf-8")):
        cards[path] = new

if DRY:
    print(atlas)
    print(f"[dry-run] {len(cards)} cards")
    sys.exit(0)
(ROOT / "ATLAS.md").write_text(atlas, encoding="utf-8", newline="\n")
for path, text in cards.items():
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8", newline="\n")
orphans = sorted(d.name for d in (ROOT / "projects").iterdir()
                 if (d / "CARD.md").exists() and d.name not in {p["name"] for p in sel})
if orphans:
    print(f"atlas_build: cards not indexed this run (orphan or inactive, not deleted): {', '.join(orphans)}")
print(f"atlas_build: cards written {len(cards)}/{len(sel)}, notes lines resolved {len(resolved)} untagged {untagged}")
print(f"atlas_build: {len(sel)} projects indexed, {len(dropped)} skipped, "
      f"{sum(len(p['cps']) for p in sel)} arcs, ATLAS {len(atlas)} chars (~{len(atlas)//4} tok)")
