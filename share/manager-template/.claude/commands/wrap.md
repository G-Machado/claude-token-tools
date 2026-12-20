---
description: End-of-usage-window consolidation - ingest, tech-debt review, plan ahead, report, self-checkpoint
argument-hint: "[--minutes N]  (default: from the 5-hour window in statusline-payload.json)"
allowed-tools: Bash(python:*), Bash(git:*), Bash(ls:*), Bash(rg:*), Bash(node:*), Bash(mv:*), Bash(mkdir:*), Read, Write, Edit
---

The 5-hour usage window is about to reset with quota left; spend it on durable value.
Launched by `tools/wrap_watch.ps1` or typed by the user.

## 0. Budget
`python -I tools/window.py` prints `minutes_left used_pct`. If minutes_left < 3 → do only step 5.
Steps are ordered by value; **each step ends with a commit**, so a reset mid-wrap loses nothing.
Stop starting new steps when minutes_left < 4 (re-run `tools/window.py` between steps).

## 1. Ingest
Run the `/ingest` procedure (`.claude/commands/ingest.md`). If `inbox/` is empty and a project
was active in the last 24 h without a fresh checkpoint, run
`python -I tools/distill.py --since 24h` first (local Ollama, zero quota) and ingest its notes.

## 2. Tech-debt review (projects active in the last 7 days, most recent first)
Per project, cheapest rung only: `git -C <path> log --since=7.days --stat --oneline | head -60`
and `git -C <path> diff --stat`. Look for: TODO/FIXME/HACK added (`git log -p -S TODO --since=7.days`
limited to 40 lines), large uncommitted trees, files touched by many arcs, ruled-out approaches
still in code. Write to `debt/<proj>.md` with `file:line` evidence, tag `verified` (you saw it)
or `assumed`. Never edit project code. Commit.

## 3. Plan ahead
Per active project: `plans/<proj>.md` — next 3 arcs (goal, first action, what it waits on),
derived from the card + newest checkpoint `## Next` + debt top items. Commit.

## 3b. Queue tasks
Turn the top plan items into board tasks (`tools/board.py add <proj> ... --after/--files/--plan`)
so the next window's workers can `claim --next` without a manager turn: 5–6 ready per active
project at most, research/review tasks before implementation. Commit.

## 4. Report
`reports/<YYYY-MM-DD>.md` (append a `## HH:MM wrap` section if it exists):
moved since last report · waiting on the user (max 5) · top 5 debt items across projects ·
proposed first dispatch for the next window. Commit.

## 5. Self-checkpoint
Rewrite `manager/STATE.md` and copy it to `~/.claude/checkpoints/ManagerInstance.manager.md`
(park format). Commit this repo. Reply with the report path and 3 lines from it.
