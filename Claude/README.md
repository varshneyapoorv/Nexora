# Claude Backbone — Nexora LMS

Human-readable index of how Claude is set up here. The **functional** config lives in
**`.claude/`** (auto-discovered) and **`CLAUDE.md`** (auto-loaded). This folder is a map, not config.

> Built as **functional-mapped**: every file below is wired to a real Claude Code mechanism.
> Folders that Claude Code doesn't natively execute (model-routing.yaml, workflows/*.yaml,
> config splits, standalone rules/memory) were mapped to what *does* work — see the table.

## What maps to what

| You wanted | Real form | Where |
|---|---|---|
| `config/settings.json` | settings.json (the only config file CC reads) | `.claude/settings.json` |
| `config/tool-permissions.json` + `environment.json` | folded into settings.json (`permissions`, `env`) | `.claude/settings.json` |
| `config/model-routing.yaml` | per-agent `model:` frontmatter + `/model` | `.claude/config/README.md` |
| `agents/*` | ✅ real subagents | `.claude/agents/` |
| `rules/*` | ✅ **imported into CLAUDE.md** (`@`) — active every session | `.claude/rules/` |
| `memory/*` | ✅ imported (context/glossary) or referenced (architecture/decisions) | `.claude/memory/` |
| `prompts/*` | ✅ **slash commands** | `.claude/commands/` |
| `workflows/*` | ✅ **slash commands** (CC has no YAML workflow engine) | `.claude/commands/` |
| `hooks/*` | ✅ scripts; `post-edit` wired in settings.json | `.claude/hooks/` |
| `templates/*` | reference docs cited by agents/commands | `.claude/templates/` |
| `logs/*` | opt-in / hook-written (not auto-populated) | `.claude/logs/` |
| `skills/*` | ✅ real skills (auto-load in their domain) | `.claude/skills/` |
| `checklists/*` | gate docs cited by commands/agents | `.claude/checklists/` |
| `playbooks/*` | operational runbooks (Nexora failure signatures) | `.claude/playbooks/` |
| `context/*` | **mapping table only** — content lives in memory/docs (no duplication) | `.claude/context/README.md` |
| `decisions/*` | ADR overflow; the log is `memory/decisions-log.md` | `.claude/decisions/README.md` |
| `onboarding/*` | developer quick start | `.claude/onboarding/developer.md` |
| `examples/*`, `metrics/*` | **deliberately not created** — the codebase is the example; metrics = COST.md + plan §12 (SLOs land at M10) | — |

## Agents (launch via the Task/subagent tool)
`backend-agent` · `frontend-agent` · `ui-ux-agent` (screens/flows/a11y) · `devops-agent` · `qa-agent` · `architecture-agent`

## Slash commands
- **Core:** `/milestone <N>` · `/new-service <Name>` · `/add-migration <Svc> <Name>`
- **Workflows:** `/feature` · `/bugfix` · `/hotfix` · `/release` · `/migrate`
- **Prompts:** `/spec` · `/analyze-bug` · `/refactor-plan` · `/debug-incident`
- **Reviews:** `/security-review <scope>` · `/dependency-review [pkg]`

## Skills (auto-load when working in their domain)
`payment-saga` (saga invariants + file map) · `stream-authz` (M6 binding design)

## Built-in (no setup — always available)
Skills: `/code-review`, `/security-review`, `/verify`, `/run`, `/init`, `/simplify`.
Agents: `Explore`, `Plan`, `general-purpose`, `claude-code-guide`.

## Spec docs (authoritative)
`../plan.md` · `../docs/SECURITY.md` · `../docs/PAYMENT_AND_STREAM_HARDENED.md` · `../docs/COST.md`

## Drive the build
1. **Restart/reload Claude Code** so it discovers `.claude/` + CLAUDE.md.
2. `/milestone 1` — scaffold the Aspire mesh.
3. `/new-service Identity`, … in plan.md §11 order; run `qa-agent` after each auth/payment/stream slice.

## Notes / caveats
- **Windows:** hooks run via **Git Bash** (`bash .claude/hooks/...`). `post-edit.sh` is defensive (never blocks; no-ops until code exists). `pre-commit.sh` is a *git* hook — enable it after `git init` (instructions in the file).
- **`Claude/` (this folder)** is inert to the harness by design — the dot-folder is what CC reads.
