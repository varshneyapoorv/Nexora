#!/usr/bin/env bash
# Lint / format verification. Call manually or from pre-commit.sh.
ok=0
if command -v dotnet >/dev/null 2>&1 && ls server/*.sln >/dev/null 2>&1; then
  echo "==> dotnet format --verify-no-changes"
  dotnet format server/*.sln --verify-no-changes || { echo "formatting issues"; ok=1; }
fi
if [ -f client/package.json ]; then
  echo "==> client lint"
  npm --prefix client run lint || ok=1
fi
[ "$ok" -eq 0 ] && echo "lint clean" || echo "lint issues found"
exit $ok
