---
description: Hotfix workflow — fast, narrow, verified fix for a production-critical issue.
argument-hint: <incident/issue>
---

Hotfix: **$ARGUMENTS**

Speed with discipline — narrow scope, no collateral changes.
1. **Confirm impact + root cause** (briefly — trace, don't guess). State blast radius.
2. **Smallest safe fix** on a hotfix branch off `main`. Nothing unrelated.
3. **Targeted test** proving the fix; run the affected suite.
4. **Security/access check** if the path touches auth/payments/stream (`docs/SECURITY.md`).
5. **Report + log:** what changed, verification output, and append a `.claude/memory/decisions-log.md` line if it revealed a design gap. Don't push unless asked.
