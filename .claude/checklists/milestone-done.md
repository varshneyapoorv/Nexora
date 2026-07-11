# Checklist — Milestone Done (the bar M1–M5 actually met)

A milestone is DONE only when every box is ticked. This is the workflow that has
been enforced since M1 — write it down, don't rediscover it.

- [ ] **Scope built** exactly per `plan.md` §11 (no gold-plating — §4b restraint)
- [ ] **Binding docs honored** (auth/payments/stream/upload/chat → `docs/SECURITY.md`, `docs/PAYMENT_AND_STREAM_HARDENED.md`)
- [ ] **Tests green**: `dotnet test server/Nexora.sln` + `npm --prefix client test` — run the backend suite **at least twice** (flaky = not green)
- [ ] **Live-verified through the gateway** (never just direct service calls); output recorded in `server/m<N>.md`
- [ ] **qa-agent review** run against the relevant SECURITY.md codes; every finding fixed or explicitly accepted with a reason
- [ ] **Regression test per finding** (qa-agent and external-review findings both)
- [ ] **Docs updated in the same change**: `server/m<N>.md`, `.claude/memory/project-context.md`, `.claude/memory/decisions-log.md`, `CLAUDE.md` status line — and any spec the change contradicts (plan.md wins conflicts; amend honestly, never let drift stand)
- [ ] **New JWT-validating service?** `.WithReference(identity)` in AppHost (the M3 rule)
- [ ] **New service?** own DB, `/api/<name>/...` route prefix, gateway route + policy, marker type for tests
- [ ] AppHost + containers stopped after verification
