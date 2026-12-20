---
description: Manager orientation - refresh the Atlas, report what moved, what waits on the user, what to do next
argument-hint: "[project | question]"
allowed-tools: Bash(python:*), Bash(git:*), Bash(ls:*), Bash(rg:*), Read, Write, Edit
---

The user typed: **/manager $ARGUMENTS**

1. `python -I tools/atlas_build.py` (cheap, no tokens beyond its one-line output). Then re-read
   `ATLAS.md` only if the line count of projects changed; otherwise the loaded copy is enough
   to orient, but use the fresh file for numbers.
2. `inbox/WRAP-REQUEST.md` exists → run `/wrap` now, then move it to `inbox/done/`.
   `ls inbox/` — if non-empty, say how many notes and offer `/ingest` (do not run it unasked
   unless more than 10 notes are waiting).
3. If `$ARGUMENTS` names a project: read its `CARD.md` and answer from tiers 0–1; go to tier 2
   only for what the card cannot answer, and say which file you opened.
4. If `$ARGUMENTS` is a question: answer from tier 0/1, label verified vs assumed.
5. No arguments: reply as
   - **Answer**: the 3 projects that most need attention and why (staleness, waiting on user,
     dirty tree, debt).
   - **Waiting on you**: every `waiting on user` line from the Atlas, grouped by project, max 5.
   - **Open**: an AskUserQuestion card proposing the next dispatch (project · arc · one-line brief).
