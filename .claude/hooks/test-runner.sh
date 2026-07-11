#!/usr/bin/env bash
# Run backend + frontend tests. Call manually (`bash .claude/hooks/test-runner.sh`)
# or wire to a Stop hook later. Not auto-wired (would be noisy on an empty repo).
ok=0
if command -v dotnet >/dev/null 2>&1 && ls server/*.sln >/dev/null 2>&1; then
  echo "==> dotnet test"; dotnet test server/*.sln || ok=1
fi
if [ -f client/package.json ]; then
  echo "==> client tests"; npm --prefix client test --silent || ok=1
fi
[ "$ok" -eq 0 ] && echo "all tests passed" || echo "some tests failed"
exit $ok
