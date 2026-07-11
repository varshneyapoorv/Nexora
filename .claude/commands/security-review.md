---
description: Security review of recent changes against the Nexora security contract (SECURITY.md codes + hardened docs).
argument-hint: <scope — files, feature, or milestone; omit for "changes in this session">
---

Run a security review of **$1** (default: the changes made in this session).

1. Load `.claude/checklists/security-review.md` and identify which sections apply (money? sessions? mesh? all changes).
2. Map the scope to the relevant `docs/SECURITY.md` threat codes (A/Z/P/C/M/S/I) and, for payments/stream work, the matching `docs/PAYMENT_AND_STREAM_HARDENED.md` section.
3. Delegate the deep pass to the **qa-agent** with: the scope, the specific codes to verify, and the instruction to report findings with severity + file:line + concrete failure scenario + fix — and to run the test suite and report the real result.
4. For each finding: fix it, add a regression test where meaningful, and update any doc the fix contradicts (honest amendment — e.g. a ✅ that was never true becomes 🟡 with the plan to close it).
5. Record the outcome in the current `server/m<N>.md` findings table. Never report clean without the checklist actually walked.
