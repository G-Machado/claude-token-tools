#!/usr/bin/env bash
# Install the token tools into ~/.claude.
#
# The scripts address each other by absolute path ($HOME/.claude/...), so they
# have to live there rather than being run out of the repo. This copies them,
# backs up anything it would overwrite, and prints the settings.json wiring.
#
# The widget is the interface, so this also puts a "Claude Widget" shortcut on
# the Desktop - the only way in, now that the terminal pane is retired.
#
#   ./install.sh            copy everything + slash commands, then print the wiring
#   ./install.sh --link     symlink instead of copy (edit in the repo, live)
#   ./install.sh --no-cmds  skip the slash commands (/park, /unpark, /handoff, ...)
#   ./install.sh --dry-run  say what would happen, change nothing
#   ./install.sh --no-manager   skip creating the manager folder (see below)
#   ./install.sh --no-shortcut  skip the Desktop shortcut
#
# The manager (~/Documents/ClaudeProjects/ManagerInstance) is created from
# share/manager-template only when that folder does not exist yet; an existing
# one is never touched. It becomes its own git repo (no remote): your memory.
set -u
SRC="$(cd "$(dirname "$0")" && pwd)"
DEST="$HOME/.claude"
MODE=copy; CMDS=1; DRY=0; MGR=1; SHORTCUT=1
for a in "$@"; do
  case "$a" in
    --link)    MODE=link ;;
    --no-cmds) CMDS=0 ;;
    --dry-run) DRY=1 ;;
    --no-manager)  MGR=0 ;;
    --no-shortcut) SHORTCUT=0 ;;
    -h|--help) sed -n '2,20p' "$0"; exit 0 ;;
    *) echo "unknown option: $a" >&2; exit 2 ;;
  esac
done

[ -d "$DEST" ] || { echo "no $DEST - install Claude Code and run it once first" >&2; exit 1; }
STAMP=$(date +%Y%m%d-%H%M%S)

place() {  # place <src file> <dest file>
  s="$1"; d="$2"
  if [ -e "$d" ] && ! [ -L "$d" ]; then
    if cmp -s "$s" "$d"; then echo "  same    $(basename "$d")"; return; fi
    [ "$DRY" = 1 ] || cp -p "$d" "$d.bak-$STAMP"
    echo "  backup  $(basename "$d") -> $(basename "$d").bak-$STAMP"
  fi
  if [ "$DRY" = 1 ]; then echo "  would   $MODE $(basename "$d")"; return; fi
  rm -f "$d"
  if [ "$MODE" = link ]; then ln -s "$s" "$d"; else cp "$s" "$d"; fi
  chmod +x "$d" 2>/dev/null
  echo "  $MODE    $(basename "$d")"
}

echo "scripts -> $DEST"
for f in "$SRC"/bin/*.sh; do place "$f" "$DEST/$(basename "$f")"; done
for f in "$SRC"/bin/*.js; do [ -e "$f" ] || continue; place "$f" "$DEST/$(basename "$f")"; done

echo "windows -> $DEST"
# files only: windows/token-chat is TokenChat's source tree, built and run in place
for f in "$SRC"/windows/*; do [ -f "$f" ] || continue; place "$f" "$DEST/$(basename "$f")"; done

echo "share   -> $DEST"
# files only: share/manager-template is the manager's seed, placed below
for f in "$SRC"/share/*; do [ -f "$f" ] || continue; place "$f" "$DEST/$(basename "$f")"; done

if [ "$CMDS" = 1 ]; then
  echo "commands -> $DEST/commands"
  [ "$DRY" = 1 ] || mkdir -p "$DEST/commands"
  for f in "$SRC"/commands/*.md; do place "$f" "$DEST/commands/$(basename "$f")"; done
fi

# Where this clone lives, so the pane can offer an update and take it: u runs a
# pull here and then this installer again. Recorded on every install so moving
# the clone fixes itself the next time you run it.
if [ "$DRY" = 0 ]; then
  printf '%s
' "$SRC" > "$DEST/token-tools-src"
  echo "source  -> $DEST/token-tools-src"
fi

# The manager: one session above every project (board, atlas, dispatch). It
# lives outside ~/.claude because it is the user's own memory repo: /ingest and
# /wrap commit there. Seeded once from the template, never overwritten, so a
# re-install or a widget update leaves an existing manager exactly as it is.
MI="$HOME/Documents/ClaudeProjects/ManagerInstance"
if [ "$MGR" = 0 ]; then
  echo "manager -> skipped (--no-manager)"
elif [ -e "$MI" ]; then
  echo "manager -> kept (exists): $MI"
elif [ "$DRY" = 1 ]; then
  echo "manager -> would create $MI (git init + first commit)"
else
  mkdir -p "$(dirname "$MI")" && cp -R "$SRC/share/manager-template" "$MI" && echo "manager -> created $MI"
  if [ -d "$MI" ]; then
    # ATLAS.md is imported by the manager's CLAUDE.md: build it now so the first /manager loads it
    py=$(command -v python || command -v python3 || true)
    why=$([ -n "$py" ] && "$py" -I "$MI/tools/atlas_build.py" 2>&1 >/dev/null | tail -1 || echo "Python 3 not found")
    if [ -s "$MI/ATLAS.md" ]; then echo "  atlas   built"
    else  # placeholder so the @ATLAS.md import resolves; atlas_build replaces it once projects exist
      printf '# Atlas (not built yet)\n\n%s\nRun `python -I tools/atlas_build.py` after your first parked checkpoint.\n' "$why" > "$MI/ATLAS.md"
      echo "  atlas   placeholder ($why)"
    fi
    if command -v git >/dev/null 2>&1; then
      ( cd "$MI" && git init -q && git add -A &&
        git commit -q -m "Manager instance from claude-token-tools" ) 2>/dev/null \
        && echo "  git     initialised, first commit made (no remote)" \
        || echo "  git     initialised; first commit failed (set git user.name/user.email, then commit)" >&2
    else
      echo "  git     not found: the folder works, but /ingest and /wrap cannot commit" >&2
    fi
  fi
fi

# The desktop shortcut. The widget IS the interface - there is no terminal pane
# to fall back on any more - so an install that stops before this one leaves
# nothing to open, which is how a fresh clone used to end up looking like a
# different program. A .lnk is a COM object rather than a file, so this is the
# one step that has to go through PowerShell.
case "$([ "$SHORTCUT" = 1 ] && uname -s || echo off)" in
  off) echo "shortcut -> skipped (--no-shortcut)" ;;
  MINGW*|MSYS*|CYGWIN*)
    echo "shortcut -> Desktop"
    winpath() { cygpath -w "$1" 2>/dev/null || printf '%s' "$1"; }
    if powershell -NoProfile -ExecutionPolicy Bypass          -File "$(winpath "$SRC/windows/token-shortcut.ps1")"          -Dest "$(winpath "$DEST")" $([ "$DRY" = 1 ] && printf %s -DryRun); then :; else
      echo "  failed - make it by hand: a shortcut to" >&2
      echo "  wscript.exe \"%USERPROFILE%\.claude\token-widget.vbs\"" >&2
    fi ;;
  *) echo "shortcut -> skipped (not Windows; the widget is a Windows program)" ;;
esac

cat <<'WIRING'

--------------------------------------------------------------------
One manual step left: the hooks and the status line.

Merge this into ~/.claude/settings.json (keep any keys you already have):

  "permissions": {
    "allow": [ "Read(~/.claude/checkpoints/**)", "Read(~/.claude/token-master/**)" ],
    "deny": [ "Read(~/.ssh/**)", "Read(~/.aws/**)", "Read(~/.claude/.credentials.json)",
              "Read(**/.env)", "Read(**/.env.*)", "Read(**/*.pem)" ]
  },
  "statusLine": {
    "type": "command",
    "command": "bash \"$HOME/.claude/token-cycles.sh\" --status"
  },
  "hooks": {
    "UserPromptSubmit": [
      { "hooks": [
        { "type": "command", "shell": "bash", "timeout": 10,
          "command": "bash \"$HOME/.claude/token-block.sh\"" },
        { "type": "command", "shell": "bash", "timeout": 10,
          "command": "bash \"$HOME/.claude/token-gap-warn.sh\"" },
        { "type": "command", "shell": "bash", "timeout": 5,
          "command": "node \"$HOME/.claude/token-me.js\" --line" } ] }
    ],
    "Stop": [
      { "hooks": [ { "type": "command", "shell": "bash", "timeout": 10,
          "command": "bash \"$HOME/.claude/token-cycles.sh\" --alert" } ] },
      { "hooks": [ { "type": "command", "shell": "bash", "timeout": 240,
          "command": "node \"$HOME/.claude/token-cs-gate.js\"" } ] }
    ],
    "PreToolUse": [
      { "matcher": "Read|Bash", "hooks": [ { "type": "command", "shell": "bash", "timeout": 5,
          "command": "node \"$HOME/.claude/token-readguard.js\"" } ] },
      { "matcher": "Bash|Edit|Write|MultiEdit|NotebookEdit", "hooks": [ { "type": "command", "shell": "bash", "timeout": 5,
          "command": "node \"$HOME/.claude/token-guard.js\"" } ] }
    ],
    "PostToolUse": [
      { "matcher": "*", "hooks": [ { "type": "command", "shell": "bash", "timeout": 5,
          "command": "node \"$HOME/.claude/token-cycle-nudge.js\"" } ] }
    ],
    "SessionEnd": [
      { "hooks": [ { "type": "command", "shell": "bash", "timeout": 10,
          "command": "node \"$HOME/.claude/token-scorecard.js\"" } ] }
    ],
    "SessionStart": [
      { "hooks": [
        { "type": "command", "shell": "bash", "timeout": 10,
          "command": "bash \"$HOME/.claude/token-warm-hint.sh\"" },
        { "type": "command", "shell": "bash", "timeout": 10,
          "command": "node \"$HOME/.claude/token-compact-reinject.js\"" } ] }
    ],
    "PreCompact": [
      { "hooks": [ { "type": "command", "shell": "bash", "timeout": 15,
          "command": "node \"$HOME/.claude/token-precompact-park.js\"" } ] }
    ]
  }

Then restart Claude Code. The Stop hook starts writing token-history.csv on
the next cycle; everything else here reads that file, so the views are thin
until you have ~20 cycles on disk.

  the "Claude Widget" shortcut on your Desktop   the live readout
  bash ~/.claude/token-cycles.sh                 this session, per cycle
  bash ~/.claude/token-cycles.sh --stats         across sessions
--------------------------------------------------------------------
WIRING
