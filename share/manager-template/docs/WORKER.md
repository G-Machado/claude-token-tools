# Worker protocol (for project sessions taking a manager task)

`B="python -I ~/Documents/ClaudeProjects/ManagerInstance/tools/board.py"`

1. `$B show <id>`: read title, brief, files, plan_required.
2. `$B claim <id>` (no `--owner`: it defaults to your session id, which the board matches to live
   sessions; custom names can read as `(gone)`). If it is refused, report the reason and stop.
   A tab opened by `board.py dispatch` is already claimed (owner `topic:<topic>`): skip this step.
3. `plan_required`: investigate read-only, then `$B plan <id> "<numbered plan, files, risks>"`
   and **stop** until the manager approves (it answers through SendMessage or the user tells
   you). Edit only the task's `files`; if you need others, say so in the plan.
4. Do the work. Commit when your task is done and verified, or on the manager's go (user 2026-12-10: commit permission overridden), always with an explicit pathspec of your own files and a one-line message. **Never push** — a push needs the user's go typed in this tab.
5. `$B done <id> --summary "<what changed file:line · verified by <command> · assumed ...>"`.
   The gate refuses a summary without evidence. If it prints `unblocked:`, mention it.
6. Next: `$B claim --next --project <proj>` if the user wants you to continue, else `/arc`
   (which also drops the inbox note).
Can't finish → `$B release <id>` with the reason in your `/arc` note.

**The manager's go counts as the user's** (user 2026-12-08): a go relayed by the manager session, or given by it after the user has not answered for more than an hour, authorises the next step, including destructive steps that have an undo patch. It authorises commits too (user 2026-12-10). It never authorises a push: that still needs the user's go typed in this tab.
