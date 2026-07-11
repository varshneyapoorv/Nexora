---
description: Structured incident debugging — triage a live/failing-system problem.
argument-hint: <what's broken, since when, blast radius>
---

Debug incident: **$ARGUMENTS**

Work it methodically:
1. **Triage:** what's failing, since when, who/what is affected. Check the obvious first (recent deploy, config/secret, dependency down — Postgres/RabbitMQ/Redis/R2/Razorpay).
2. **Narrow:** which service? Use logs/traces (OTel via ServiceDefaults), health checks, the Aspire dashboard. Trace across boundaries (gateway → service → DB/bus).
3. **Hypothesis → verify:** one hypothesis at a time, confirmed against evidence, before acting. Before any state-changing command (restart/rollback/config edit), confirm the evidence supports *that* action.
4. **Mitigate then fix:** stop the bleeding (rollback/flag) if needed; then root-cause. Use `/hotfix` for the code fix.
5. **Write up:** timeline, cause, fix, and a `.claude/memory/decisions-log.md` line if it revealed a design/ops gap. Log details under `.claude/logs/errors/` if useful.
