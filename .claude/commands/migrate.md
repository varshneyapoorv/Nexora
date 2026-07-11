---
description: Data/schema migration workflow across a Nexora service (safe, reversible).
argument-hint: <service> <what is changing>
---

Plan and run a migration: **$ARGUMENTS**

1. **Scope:** which service + DB (only its own — never cross-service). Confirm entities vs `plan.md` §7.
2. **Design:** additive/backward-compatible where possible; for breaking changes plan expand→migrate→contract. State rollback.
3. **Generate:** `dotnet ef migrations add <Name>` on that service's Infrastructure project (see `/add-migration`). Review the generated SQL.
4. **Data move:** if data must be transformed, script it idempotently; consider an event (`LessonPublished`-style) if other services' read-models must update.
5. **Apply locally + verify:** `dotnet ef database update`; confirm no consumer read-model breaks. Report results; note any prod runbook steps. Don't run against prod.
