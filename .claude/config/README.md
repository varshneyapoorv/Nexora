# .claude/config — where the real config lives

Claude Code reads **`.claude/settings.json`** (one level up), **not** files in this folder.
Your original `config/*` files map to real mechanisms:

| You wanted | Real home |
|---|---|
| `tool-permissions.json` | `../settings.json` → `permissions.allow` / `permissions.deny` |
| `environment.json` | `../settings.json` → `env` |
| `model-routing.yaml` | **Per-agent** `model:` frontmatter in `../agents/*.md`, and `/model` at runtime. Claude Code has no project-level routing file. |

### Model routing policy (implemented via agent frontmatter)
- Heavy design/architecture/security reasoning → keep the default (Opus-tier).
- Routine scaffolding/formatting subagents → set `model: sonnet` in that agent's frontmatter to save cost.
- Switch the interactive model anytime with `/model`.

This file is documentation only.
