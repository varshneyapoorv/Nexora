---
description: Bugfix workflow — reproduce, root-cause, minimal fix, regression test.
argument-hint: <bug description or issue link>
---

Fix this bug: **$ARGUMENTS**

1. **Reproduce:** find the failing behavior; identify the exact conditions. Don't guess.
2. **Root cause:** trace to the actual cause (not the symptom). State it in one sentence.
3. **Minimal fix:** smallest change that corrects it — no drive-by refactors or unrelated cleanup.
4. **Regression test:** add a test that fails before / passes after.
5. **Verify + report:** run the test and the touched suite; report real results. If it touches money/access/auth, re-check `docs/SECURITY.md`. Don't commit unless asked.
