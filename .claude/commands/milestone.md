---
description: Start or continue a Nexora build milestone from plan.md §11.
argument-hint: <milestone number>  (1-10; omit to continue the current one)
---

Work on **Milestone $1** from `plan.md` §11 (if no number given, determine the current milestone from what already exists in `server/` and `client/`, and continue it).

1. Read the milestone's scope in `plan.md` §11, plus the sections it references (e.g. M5 → §4/§8 + `docs/PAYMENT_AND_STREAM_HARDENED.md` §1; M6 → §9 + hardened §2).
2. Restate the concrete deliverables for this milestone and confirm nothing earlier is incomplete (milestones are ordered).
3. Implement following `CLAUDE.md` invariants and architecture principles. Use `dotnet-service-scaffolder` / `react-feature` subagents where they fit.
4. For any auth/payment/stream/upload/chat work, satisfy the binding specs in `docs/SECURITY.md` and `docs/PAYMENT_AND_STREAM_HARDENED.md`; then run the relevant `plan.md` §12 tests.
5. Build/test and report honestly. Summarize what landed and what remains before the milestone is done.
