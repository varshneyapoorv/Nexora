---
description: Diagnose a bug (root-cause analysis only — no fix yet).
argument-hint: <symptom / error / stack trace>
---

Analyze (do NOT fix yet): **$ARGUMENTS**

Deliver a diagnosis: reproduce or explain the failing path from the actual code, identify the **root cause** (not the symptom), list the evidence (file:line, logs, traces you traced — not assumptions), rate confidence, and propose the smallest fix plus a regression test. If it's a security/access/money bug, map it to a `docs/SECURITY.md` code and note blast radius. Stop at the analysis; wait for go-ahead to implement (use `/bugfix`).
