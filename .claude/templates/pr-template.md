# <type>: <short summary>

## What & why
What this changes and the reason. Link the spec/issue.

## Scope
- Services/features touched:
- Milestone (plan.md §11):

## Checklist
- [ ] Follows `CLAUDE.md` invariants + `.claude/rules/*`
- [ ] Db-per-service respected (no cross-service tables)
- [ ] Inbound values re-verified server-side (no client-trusted authz)
- [ ] Tests added/updated and passing (`.claude/rules/testing-strategy.md`)
- [ ] Security reviewed if it touches auth/payments/stream/upload/chat (`docs/SECURITY.md`)
- [ ] Docs updated if architecture/security/cost changed (+ decisions-log)
- [ ] No gold-plating / unrelated refactors

## Test evidence
Paste real output (build + tests).

## Notes / follow-ups
