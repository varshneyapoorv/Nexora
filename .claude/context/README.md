# context/ — mapping, not duplication

The enterprise-layout `context/*` files all EXIST in this repo — under their real
homes. This folder is the lookup table so nobody creates a duplicate that drifts.

| Enterprise name | Lives at |
|---|---|
| architecture.md / system-overview.md | `.claude/memory/system-architecture.md` + `plan.md` §2–§6 |
| business-domain.md | `plan.md` §1, §7 + `.claude/memory/project-context.md` |
| tech-stack.md | `plan.md` §5 |
| coding-conventions.md | `.claude/rules/coding-standards.md` (auto-loaded) |
| api-overview.md | `.claude/rules/api-design-rules.md` + `docs/API.md` |
| database-schema.md | `plan.md` §7 (+ per-service `Migrations/`) |
| authentication.md / authorization.md | `docs/SECURITY.md` §1–§2 + `server/m2.md` |
| deployment.md / infrastructure.md / environments.md | `docs/COST.md` + `server/m10.md` + `.claude/checklists/release.md` |
| observability.md / monitoring.md | Aspire dashboard (ServiceDefaults OTel) — formalized at M10 |
| troubleshooting.md | `.claude/playbooks/incident-response.md` + per-milestone `m<N>.md` gotchas |
| glossary.md | `.claude/memory/glossary.md` (auto-loaded) |

Rule: content has ONE home. If a table row is wrong, fix the row — don't fork the file.
