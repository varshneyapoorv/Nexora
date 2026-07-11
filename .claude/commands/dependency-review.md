---
description: Review the solution's NuGet/npm dependencies for license, version-pin, and vulnerability issues.
argument-hint: <package name to focus on; omit for a full sweep>
---

Review dependencies ($1 if given, else all of `server/**/*.csproj` + `client/package.json`) per `.claude/playbooks/dependency-upgrade.md`:

1. **Licenses** — flag anything not clearly OSS (the MassTransit-v9-is-commercial trap; we pin 8.5.10). Check the license of every package not seen before.
2. **Pins vs drift** — list packages where the resolved version diverges from the latest, and say whether each pin is deliberate (decisions-log) or just stale.
3. **Vulnerabilities** — `dotnet list package --vulnerable --include-transitive` and `npm --prefix client audit`; report real output, not summaries.
4. **Weight** — for client deps: anything unused or duplicating an existing capability (one API client, one router, shadcn-style components only).
5. End with a table: package · current · latest · license · action (keep-pinned / bump / investigate), and apply only the actions the user approves — except security patches, which you may apply and test directly.
