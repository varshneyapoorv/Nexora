# Playbook — Bug Fix

1. **Reproduce first** — through the gateway (curl or the SPA), never by calling a service directly; the bug may live in routing/policy.
2. **Write the failing test before the fix** (xUnit through `WebApplicationFactory`, or Vitest). If it can't be tested at this layer, say so in the PR/summary rather than skipping silently.
3. **Fix at the boundary the invariant lives at** — e.g. an authz bug is fixed in the handler/policy, not patched in a controller.
4. **Sweep for siblings**: the M5 pattern — one race found in `/verify` ⇒ check the consumer, the webhook, and the sweep for the same shape.
5. Run the full suites (backend twice), then the affected checklist (`checklists/security-review.md` if auth/money/stream touched).
6. Record: `server/m<N>.md` notes/gotchas if milestone-relevant; decisions-log only if the fix changed a real decision.

Escalation: repeated same-cause bugs → `/refactor-plan`; production money bug → `playbooks/incident-response.md` first, fix second.
