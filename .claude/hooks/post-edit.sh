#!/usr/bin/env bash
# PostToolUse hook (Edit|Write|MultiEdit) — wired in .claude/settings.json.
# Windows: runs via Git Bash. Defensive by design: never blocks an edit, always exits 0.
# Logs the edit and best-effort formats ONLY the edited file (once code exists).

LOG_DIR="$(cd "$(dirname "$0")/../logs/ai-sessions" 2>/dev/null && pwd)"
[ -n "$LOG_DIR" ] && mkdir -p "$LOG_DIR" 2>/dev/null

payload="$(cat 2>/dev/null)"
file=""
if command -v jq >/dev/null 2>&1; then
  file="$(printf '%s' "$payload" | jq -r '.tool_input.file_path // empty' 2>/dev/null)"
fi

[ -n "$LOG_DIR" ] && echo "$(date -u +%FT%TZ) edit ${file:-<unknown>}" >> "$LOG_DIR/edits.log" 2>/dev/null

# Best-effort, guarded format of the single edited file. Failures are swallowed.
case "$file" in
  *.cs)
    if command -v dotnet >/dev/null 2>&1 && ls server/*.sln >/dev/null 2>&1; then
      dotnet format --include "$file" >/dev/null 2>&1 || true
    fi ;;
  *.ts|*.tsx|*.js|*.jsx)
    if command -v npx >/dev/null 2>&1 && [ -d client ]; then
      npx --no-install prettier --write "$file" >/dev/null 2>&1 || true
    fi ;;
esac
exit 0
