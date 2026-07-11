---
description: Full feature-development workflow — spec → implement → test → review.
argument-hint: <feature description>
---

Develop this feature end-to-end: **$ARGUMENTS**

1. **Spec:** restate scope, affected services/features, and how it maps to `plan.md`. Flag anything not covered by the plan and confirm before building.
2. **Implement:** use `backend-agent` and/or `frontend-agent`. Follow `CLAUDE.md` invariants + `.claude/rules/*`. Keep the diff focused; reuse existing code.
3. **Test:** add the meaningful tests (`.claude/rules/testing-strategy.md`); run them.
4. **Review:** if it touches auth/payments/stream/upload/chat, run `qa-agent` against `docs/SECURITY.md`.
5. **Report:** what landed, test results (honestly), any follow-ups. Don't commit unless asked.
