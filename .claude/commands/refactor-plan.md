---
description: Produce a safe, incremental refactor plan (plan only — no edits).
argument-hint: <area/file to refactor and the goal>
---

Plan a refactor (no edits yet): **$ARGUMENTS**

Output an ordered, low-risk plan: current problems (concrete, with file:line), target state, and **small reversible steps** each independently testable. Respect `CLAUDE.md` invariants and `plan.md §4b` — the goal is to reduce complexity, **not** add abstraction. Explicitly avoid gold-plating: no new patterns/layers unless they remove more complexity than they add. Note which existing tests cover the area and what tests to add first as a safety net. Flag any behavior change. Wait for approval before editing.
