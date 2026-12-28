#!/bin/bash
# Status of a running loop: one line at the start and every 10 minutes, and one when the loop ends.
# Usage: loop-status.sh <loop log> <name of the run script> <clone of the repo>
# The run script writes "LOOP EXIT <code>" to the log when the loop ends.
# Only the newest copy for a log goes on: monitors survive /clear, and a new session starts another one.
L=$1; RUN=$2; CLONE=$3; OWNER="$L.monitor"; ME="$$-$(date +%s%N)"
PAUSE=${LOOP_STATUS_PAUSE:-600}; CHECK=${LOOP_STATUS_CHECK:-30}  # Seconds; shorter only for tests.
[ -n "$CLONE" ] && [ -f "$L" ] || { echo "usage: loop-status.sh <loop log> <name of the run script> <clone>"; exit 2; }
echo "$ME" > "$OWNER"
newest() { [ "$(cat "$OWNER" 2>/dev/null)" = "$ME" ]; }
# This script names the run script too, so it must not count.
running() { ! grep -q '^LOOP EXIT' "$L" && pgrep -af "$RUN" | grep -vq 'loop-status'; }
while running; do
  newest || exit 0
  log=$(ls -t "$CLONE"/.sandcastle/logs/* 2>/dev/null | head -1)
  echo "$(date +%H:%M) | $(grep -E '=== Issue' "$L" | tail -1) | merged: $(grep -c '^Merged' "$L") | last step: $(grep -E '^\[|^--- |^Merged' "$L" | tail -1) | last tests: $(grep -E '=+ .*(passed|failed|error).* =+' "$L" | tail -1 | tr -d =) | test lines with failures: $(grep -cE '^tests.*(F|E)[.FE]* +\[|^FAILED|^ERROR' "$L") | newest agent log written: $([ -n "$log" ] && date -r "$log" +%H:%M)"
  for ((s = 0; s < PAUSE; s += CHECK)); do sleep "$CHECK"; newest || exit 0; running || break; done
done
newest && echo "$(date +%H:%M) | loop ended | merged: $(grep -c '^Merged' "$L") | $(grep '^LOOP EXIT' "$L" || echo 'no LOOP EXIT line: it was stopped')"
exit 0
