---
description: Release checklist — build, test, security/cost sanity, deploy notes.
argument-hint: <version or milestone>
---

Prepare release: **$ARGUMENTS**

1. **Green build:** `dotnet build server/Nexora.sln` + `npm --prefix client run build`; full test run — all must pass.
2. **Security pass:** run `qa-agent` / `/security-review` over the diff since last release; confirm `docs/SECURITY.md` controls hold for anything changed.
3. **Cost sanity:** any new always-on service or infra? Reconcile against `docs/COST.md` tiering; update it if the footprint changed.
4. **Docs consistency:** `plan.md` + `docs/*` reflect what shipped; append to `.claude/memory/decisions-log.md` if a decision changed.
5. **Deploy notes:** env/secrets set (not committed), migrations applied, warm/scale-to-zero tiers correct. Summarize what's shipping and any manual steps. Don't tag/push unless asked.
