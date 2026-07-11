# Checklist — Security Review (pre-merge, auth/payments/stream/upload/chat)

Condensed from `docs/SECURITY.md` — the full threat matrix is authoritative.
Run via qa-agent or `/security-review`.

## Every change
- [ ] No client-supplied role/price/ownership/enrollment/userId trusted anywhere (Z1) — identity only from the signed JWT
- [ ] Not-owned resources → **404, not 403** (no existence oracle)
- [ ] FluentValidation on every new inbound DTO; server-owned fields absent from write DTOs
- [ ] No secrets in code/config/logs; user-secrets or env only
- [ ] Parameterized queries only (EF); no raw SQL strings

## Money (Payments)
- [ ] Amounts compared against the **order snapshot**, never live Catalog price (P1)
- [ ] HMAC verified server-side, constant-time (P2); webhook HMAC over the **raw body** + event-id dedup (P4)
- [ ] Split math in integer paise; legs sum exactly (P6); commission from server config
- [ ] State-change + outbox event in the **same SaveChanges** (no dual-write)
- [ ] Outbound money calls idempotent (check-then-adopt — a lost response must not double-pay)
- [ ] Ledger `Settled` only on confirmed transfer; failures land in `Failed`, never silently `Pending`

## Sessions / tokens
- [ ] Access JWT in memory only (client); refresh cookie HttpOnly+Secure+Strict, path `/api/auth`
- [ ] Refresh rotation preserved; nothing introduces a parallel-refresh path (reuse detection kills families)
- [ ] Signing keys: from secret store in Prod (fails closed); never committed (`**/keys/`, `*.pem` ignored)

## Mesh
- [ ] Gateway remains the only public entry; new routes get the right `AuthorizationPolicy`
- [ ] `/internal/*`: X-Internal-Token enforced (until M10 per-service identity); never gateway-routed
- [ ] SPA+API stay **same-site** — introducing any cross-origin call is an architecture change (CSRF re-design), flag it
