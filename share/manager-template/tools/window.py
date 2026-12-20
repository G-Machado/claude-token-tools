#!/usr/bin/env python3
"""window.py - minutes left in the active account's 5-hour window, and % used.

Source: ~/.claude/.cswap-usage.json (refreshed by token-window-keeper.sh every ~15 min).
NOT ~/.claude/statusline-payload.json: that file stopped updating on 2026-09-02 (checked
2026-12-03), so its rate_limits are stale.

Prints "minutes_left used_pct age_min account" (or JSON with --json). Exit 2, with the reason
on stderr, when no usable reading exists - callers must treat that as "unknown", never as "no
window".
"""
import json, sys, time
from datetime import datetime
from pathlib import Path

src = Path.home() / ".claude" / ".cswap-usage.json"
try:
    d = json.loads(src.read_text(encoding="utf-8"))
except Exception as e:
    sys.exit(f"window: cannot read {src}: {e}")

accs = d.get("accounts", [])
want = int(sys.argv[sys.argv.index("--account") + 1]) if "--account" in sys.argv else d.get("activeAccountNumber")
acc = next((a for a in accs if a.get("number") == want), None)
if "--account" not in sys.argv and (not acc or acc.get("usageStatus") != "ok"):
    ok = [a for a in accs if a.get("usageStatus") == "ok" and a.get("usage")]
    acc = ok[0] if len(ok) == 1 else acc   # cswap's active account can't be read: use the only fresh one
if not acc:
    print("window: no active account in cswap usage", file=sys.stderr); sys.exit(2)
fresh = acc.get("usageStatus") == "ok" and acc.get("usage")
u = acc["usage"] if fresh else acc.get("lastGoodUsage")
age = acc.get("usageAgeSeconds") if fresh else acc.get("lastGoodAgeSeconds")
if age is None:
    age = time.time() - src.stat().st_mtime
fh = (u or {}).get("fiveHour") or {}
if "resetsAt" not in fh:
    print(f"window: no fiveHour reading (status {acc.get('usageStatus')})", file=sys.stderr); sys.exit(2)
left = (datetime.fromisoformat(fh["resetsAt"]).timestamp() - time.time()) / 60
out = {"minutes_left": round(left, 1), "used_pct": fh.get("pct"), "age_min": round(age / 60, 1),
       "account": acc.get("number"), "status": acc.get("usageStatus")}
if left <= 0:
    print(f"window: reading is past its reset ({out})", file=sys.stderr); sys.exit(2)
print(json.dumps(out) if "--json" in sys.argv else
      f"{out['minutes_left']} {out['used_pct']} {out['age_min']} {out['account']}")
