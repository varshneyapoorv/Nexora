#!/usr/bin/env bash
# Git pre-commit hook (NOT a Claude Code hook — git runs it).
# Enable after `git init`:
#   cp .claude/hooks/pre-commit.sh .git/hooks/pre-commit && chmod +x .git/hooks/pre-commit
# (On Windows, git runs hooks via its bundled bash.)
DIR="$(cd "$(dirname "$0")" && pwd)"
bash "$DIR/lint-check.sh" || { echo "pre-commit: lint failed — commit aborted"; exit 1; }
exit 0
