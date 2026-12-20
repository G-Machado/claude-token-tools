# claude-token-tools

A token-cost dashboard and budget enforcement layer for [Claude Code](https://claude.com/claude-code).

Claude Code tells you nothing about what a session costs while you are in it. These tools
read what the CLI already writes to disk and turn it into three things: a **status line** that
prices the session you are typing into, a **desktop widget** that watches every session on the
machine at once, and two **hooks** that speak up at the two moments where money is actually
lost — a prompt cycle that pulled in far more than it needed, and a big session resumed after
its prompt cache expired.

Everything is bash + awk reading local files. **No API calls and no model tokens** — every
number comes off disk. The only network call in the whole repo is an optional once-a-day
version check, which downloads nothing without a keypress and can be turned off.

---

## The problem it solves

Claude Code's prompt cache lives one hour. Reading from it costs `0.1x` an input token;
writing to it costs `2x`. That is a **20x swing on identical content**. Walk away from a
200k-token session for ninety minutes, come back and type one word, and you have just paid
~400k input-equivalents before the model has read your sentence.

Measured here over 354 cycles:

| where the money went | share |
|---|---|
| cache writes | 49% |
| output | 34% |
| cache reads | 17% |

And gap-induced rewrites — sessions parked across the cache TTL — were **9% of cycles but 26%
of total weighted cost**. They also repeat: a session parked once tends to get parked again.

None of that is visible from inside Claude Code. This repo makes it visible, and then tells
you which of three things to do about it (carry on / park / clear).

---

## What you get

### `token-cycles.sh` — the per-cycle meter

A *cycle* is one user message plus every tool call until control returns to you. The script
scores each one against two budgets:

- **output** (thinking + text + tool arguments) — the signal for how much work the cycle did
- **growth** — how much *new* material got pulled into the window, charged at the 2x cache-write
  rate and re-charged on every later cache miss

Two budgets because they are different failures. Over on output usually means one prompt
bundled discovery, design and implementation. Over on growth means too much was read.

Runs three ways: as a table (`token-cycles.sh [tier]`), as the **status line**
(`--status`), and as a **Stop hook** (`--alert`) that warns on a breach and appends one raw
row per cycle to `token-history.csv`. The history stores measured quantities only — never a
bucket or a verdict — so retuning a threshold never invalidates it and `--stats` rescores
whatever is already on disk.

### `token-widget.ps1` — the live readout

Every Claude Code session on the machine, sorted with the one about to lapse at the top.
Per row: context size, spend so far split green/orange/blue (output / cache writes / cache
reads), a growth sparkline, an A–F grade, and **minutes of prompt-cache life left**.

Each row also carries a verdict glyph — act now / a cut would pay / nothing to decide — off
the same ladder the advice line underneath is written from. Rows are named from the words the
session itself used, and `/n build-fix` names one yourself for the windows you live in.
It is an always-on-top panel, opened from the **Claude Widget** shortcut that `install.sh`
puts on your Desktop, and it reads everything through `token-sessions.sh`, which stays the data
engine behind it (`--json`, `--checkpoints`, `--blocks`). The history view has where the spend
went, median and p90 per cycle, a 14-day sparkline, breach and gap-rewrite rates, and
7d-vs-before with arrows.

The terminal pane that used to do this is retired: it needed a hand-made mintty shortcut and
its own `.minttyrc`, and without both it came up in whatever font and geometry the terminal had,
which read as a layout bug. `--watch`, `--browse` and `--analytics` now exit with a pointer to
the widget.

It exists because the expensive failure is **cross-session**: 59% of measured gap rewrites had
another of your own sessions active during the idle window. The window you cannot see is the
one costing money.

### `token-gap-warn.sh` — the gap hook

A `UserPromptSubmit` hook. Silent unless you have just resumed a large session after a long
idle. It tells apart *about to lapse* (act now and save the pass) from *already lapsed* (the
2x rewrite is sunk — compacting right now is the salvage, and this is the cheapest moment
there will ever be to do it). Fires in two tiers, 60k and 130k, and logs every firing.

### `/park` and `/unpark` — the checkpoint pair

`/park` writes a resume checkpoint — task in flight, `file:line` state, verified vs assumed,
next step — to `~/.claude/checkpoints/<project>.<topic>.md`, then tells you whether to
compact, clear, or leave the session open. `/unpark` picks it back up in a fresh session
without re-deriving. `/handoff` does both ends at once: parks, opens a new window already
running `/unpark <topic>`, and blocks the old one so it stays read-only for consultation.

The point is the arithmetic: re-derivation after a `/clear` measured **34,066 tokens without a
checkpoint** (n=29) and **~5k with one**, which is what makes clearing cheap enough to be the
right move at all.

### `/tokens`

Per-cycle cost for the session you are in, in-conversation.

### The manager — one session above every project

`install.sh` creates `~/Documents/ClaudeProjects/ManagerInstance` from `share/manager-template/`
**only if that folder does not exist yet**. An existing one is never touched, by a re-install, an
update or `uninstall.sh`. It holds a task board (`tools/board.py`), a generated cross-project
atlas (`tools/atlas_build.py`), project cards, debt and plans. The installer makes it its own git
repo with a first commit and no remote. It is your memory, so `/ingest` and `/wrap` commit there.
`--no-manager` skips it.

Open a Claude Code session in that folder and type `/manager`. It answers cross-project questions,
queues work as board tasks and dispatches them to project sessions, which follow
`docs/WORKER.md`.

Works with no extra setup: the board, the atlas, `/manager`, `/ingest` and `/wrap`. These
abilities need extra setup and skip with a one-line message when it is missing:

- **Opening and closing worker tabs** (`board.py dispatch`, `tools/close_session.py`): TokenChat
  (`windows/token-chat`). Without it, `close_session.py` falls back to ending the process.
- **Microsoft To Do** (`tools/todo.py`): register an Azure app, then
  `python -I tools/todo.py set-client <id>` and `python -I tools/todo.py login`.
- **Usage-window watch** (`tools/window.py`, `tools/wrap_watch.ps1`): cswap accounts writing
  `~/.claude/.cswap-usage.json`. Schedule `wrap_watch.vbs` yourself in Task Scheduler.
- **Local summaries of unparked sessions** (`tools/distill.py`): a local Ollama install.
- **adb devices, rclone Drive remotes**: no manager tool uses them. Only your own project notes
  might.

---

## Quick start

```sh
git clone <this repo> claude-token-tools
cd claude-token-tools
./install.sh
```

Then merge the printed `statusLine` + `hooks` block into `~/.claude/settings.json` and restart
Claude Code. Full walkthrough: **[docs/INSTALL.md](docs/INSTALL.md)**.

The views are thin until the Stop hook has written ~20 cycles of history. Give it a day of
normal use before judging any number.

## Updates

The pane checks once a day whether a newer version has been released and offers it in the
footer — `u` pulls and reinstalls, `U` dismisses. Detached, 4-second timeout, silent on every
failure, and nothing downloads without that keypress. `TOKEN_UPDATE_CHECK=0` turns it off.

## Requirements

- Claude Code, run at least once (so `~/.claude/` exists)
- **bash 4+** and **awk** — Git Bash on Windows, or any Linux/macOS shell
- **Windows** for the widget itself (PowerShell/WinForms); the bash side runs anywhere
- Optional: `clip.exe` / `pbcopy` / `xclip` for copying

Developed on Windows 11 + Git Bash. The paths are all `$HOME`-relative and nothing is
Windows-specific except the clipboard (`y`) and desktop-notification helpers, which degrade
quietly.

## Where to go next

| | |
|---|---|
| **[docs/INSTALL.md](docs/INSTALL.md)** | install, wiring, verification, uninstall |
| **[docs/TUTORIAL.md](docs/TUTORIAL.md)** | a week with the tools, from first run to retuning |
| **[docs/REFERENCE.md](docs/REFERENCE.md)** | every flag, key, column, env var, data file |
| **[docs/COST-MODEL.md](docs/COST-MODEL.md)** | the policy the tools enforce — park/clear thresholds and where they come from |
| **[docs/workflow-debt.md](docs/workflow-debt.md)** | whether the policy actually works, and what is known wrong with it |
| **[docs/pricing-reference.md](docs/pricing-reference.md)** | price multipliers, cache TTL and invalidation rules |
| **[docs/failsafe-findings.md](docs/failsafe-findings.md)** | why automatic cache renewal is impossible — do not re-derive this |
| **[docs/strategy-refactor.md](docs/strategy-refactor.md)** | the original derivation of the budget tiers |
| **[docs/briefing.md](docs/briefing.md)** | full system briefing, written for another agent to cross-check |
| **[docs/settings-reference.md](docs/settings-reference.md)** | condensed `settings.json` reference |

## A caveat about the numbers

Every threshold in here — the ~63k cold floor, the 157k/224k restart bands, the 80k parking
bar, the tier budgets — was **measured on one machine, on one plan, doing one kind of work**
(a Unity project, Opus 5, ~6.6 cycles per session). They are a defensible starting point, not
constants. `token-cycles.sh --stats` and `--retune` rescore your own history; the derivations
in `docs/` show the working so you can redo it against your own data rather than trusting mine.

Cache reads are **modelled** (context x 2.3 requests per cycle), not measured — the CLI does
not report them per cycle. Everything else in the cost column is counted.

## License

MIT — see [LICENSE](LICENSE).
