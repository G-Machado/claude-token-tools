---
description: Fold inbox notes from project sessions into cards, logs, debt and the Atlas notes
allowed-tools: Bash(python:*), Bash(git:*), Bash(ls:*), Bash(mv:*), Bash(mkdir:*), Read, Write, Edit
---

Inbox notes are `inbox/<proj>.<topic>.<yyyymmdd-hhmm>.md`, written by `/park` and `/arc` in
project sessions (or by `tools/distill.py`, tagged `source: local-llm`).

1. `python -I tools/atlas_build.py`.
2. For each note, oldest first (read whole — they are ≤ 20 lines):
   - **Decided** lines → append to `projects/<proj>/log.md` as
     `- <date> · <topic> · <decision> — <why> · src: <note name> · reported`.
   - **Debt** lines → `debt/<proj>.md` table (`| item | cost guess | evidence | status | seen |`);
     merge with an existing row instead of duplicating.
   - **Milestone / changed** → update the curated `## Current milestone` of the card if it moved.
   - **Blocked / waiting** → `ATLAS-NOTES.md` § Conflicts / waiting on the user, each line ending
     with the board task(s) it waits on, `[<task-id>,...]` (atlas_build flags it once they complete).
   - `source: local-llm` notes: only Debt and Blocked are taken, each tagged `unverified`.
   - `kind: comment` notes (`<proj>.comment-<slug>.<stamp>.md`, the user's comment on a TokenChat
     organogram card) → log `- <date> · comment · <text> · src: <note name> · open` in
     `projects/<proj>/log.md`; act this turn if it is manager work (card/notes edit, board task),
     otherwise queue it (board task or an AskUserQuestion item). Moving it to `inbox/done/` is what
     TokenChat shows as "addressed".
2b. Board hygiene (agent-teams "idle teammate" check): `python -I tools/board.py list` — an
   `in_progress` task whose owner has no inbox note and no live session (`ListAgents`) for > 24 h →
   ask the user whether to `release` it (`board.py list` marks such owners `(gone)`; `release --stale`
   lists them, `--stale --yes` releases). Completed tasks since the last ingest → one line each in
   `projects/<proj>/log.md` with their summary, tagged `reported`.
   Delete the ATLAS-NOTES lines `ATLAS.md` lists under "ATLAS-NOTES waiting lines: N resolved"; tag
   untagged ones with their task id where one exists.
3. Move processed notes with plain `mv` (never `git mv`: it silently skips untracked notes):
   `mkdir -p inbox/done && mv inbox/<note> inbox/done/`. Then `ls inbox/*.md` must list only notes
   you did not process; if a processed one is still there, stop and say so.
4. Commit: `git add -A -- projects debt ATLAS.md ATLAS-NOTES.md inbox board && git commit -m "ingest <n> notes" -- projects debt ATLAS.md ATLAS-NOTES.md inbox board`.
5. Reply: one line per project touched (what changed), then Basis.
