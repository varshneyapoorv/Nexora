# Playbook — Incident Response (Nexora-specific failure modes)

**First move, always:** Aspire dashboard → logs + traces for the failing service. The
mesh's most common failures have known signatures — check these before deep debugging.

## Known signatures → causes
| Symptom | Likely cause | Fix |
|---|---|---|
| EVERY token 401s at one service | that service can't reach Identity's JWKS — missing `.WithReference(identity)` in AppHost, or Identity down (validation fails CLOSED by design) | add the reference / restore Identity |
| Mass 401s after a deploy/restart | signing key changed without rotation overlap | previous key → `Jwt:PreviousSigningKeyPem`, redeploy Identity |
| Users spontaneously logged out, "Session revoked" | refresh reuse detection fired — either a real replay or a client making parallel refreshes (must be single-flight + cross-tab locked) | check Identity logs for REUSE warnings; if broad, look for a client regression |
| `/internal/*` calls 401 | `InternalAuth:Token` missing/mismatched between caller and callee | re-provision the env var everywhere |
| Payment verified but no enrollment | broker down or Learning consumer failing — event is SAFE in the outbox table | fix broker/consumer; outbox relay delivers on recovery; NEVER hand-insert enrollments |
| Educator not paid | `Splits` where `TransferStatus=Failed` (reason column says why — usually missing linked account/KYC) | fix the cause; the 5-min sweep retries ≤5 attempts; past cap = manual re-trigger |
| Split stuck `Pending` >10 min | crash between verify-commit and transfer attempt | the sweep picks these up automatically since the M5 review fix — if not, that's a bug |

## Money incidents — extra rules
1. **Never** mutate `Orders`/`Splits`/`Ledger` by hand mid-incident; state machines + webhooks reconcile.
2. Duplicate-purchase 409s log `refund required` — collect and refund via the Razorpay dashboard (Admin tooling lands M8).
3. After any payments incident: reconcile `Splits` vs the Razorpay transfers list before closing.

## Afterwards
Postmortem via `templates/postmortem.md`; new failure signature → add a row above; recurring cause → decisions-log entry.
