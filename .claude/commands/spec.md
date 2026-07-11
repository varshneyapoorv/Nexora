---
description: Generate a feature spec (the spec-template) from a short description.
argument-hint: <feature idea>
---

Write a feature spec for: **$ARGUMENTS**

Use `.claude/templates/spec-template.md`. Ground it in `plan.md` (which services/features it touches) and the invariants in `CLAUDE.md`. Cover: problem/goal, scope (in/out), affected services + data model deltas (plan.md §7), API changes (`.claude/rules/api-design-rules.md`), security considerations (`docs/SECURITY.md` codes), cost impact (`docs/COST.md`), test plan, and open questions. Recommend, don't survey — flag anything that would change the plan and stop for confirmation before it becomes work.
