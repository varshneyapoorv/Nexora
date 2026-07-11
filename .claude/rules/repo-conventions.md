# Repo Conventions (Nexora)

**Layout:** `client/` (React) · `server/` (Nexora.sln, Aspire mesh) · `docs/` (specs) · `Claude/` (backbone index) · `.claude/` (functional config).

**Backend structure:** `server/services/<Name>/Nexora.<Name>.{Api,Domain,Infrastructure}`; shared: `Nexora.AppHost`, `Nexora.ServiceDefaults`, `Nexora.Contracts`; `server/gateway/Nexora.Gateway`; `server/workers/Nexora.TranscodeWorker`; `server/tests/Nexora.Tests`.

**Boundaries (hard rules):**
- Db-per-service; a service references only its own DbContext.
- Cross-service data → `Nexora.Contracts` events or an HTTP call, never a shared table.
- Gateway is the only public entry; services are internal-ingress only.

**Commits/branches:** small, focused commits; conventional-style messages (`.claude/templates/commit-message.md`); branch off `main`, PR with `.claude/templates/pr-template.md`. Commit/push only when asked.

**Docs consistency:** `plan.md` is authoritative; if a change alters architecture/security/cost, update the relevant doc + `.claude/memory/decisions-log.md` in the same change — no drift.
