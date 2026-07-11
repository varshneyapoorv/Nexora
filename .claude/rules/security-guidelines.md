# Security Guidelines (summary — full contract: docs/SECURITY.md)

Non-negotiables when writing code:
- **Never trust the client** for role, ownership, enrollment, price, or userId — re-verify server-side from the signed JWT / owning service's DB.
- **AuthZ:** educators act only on their own courses (`Course.EducatorId == caller.sub`); Admin bypasses; unapproved educators can't publish.
- **Payments:** price snapshot at order creation; verify HMAC + amount==snapshot server-side; commission from server config; **transactional outbox** for events; Route transfer state machine + webhook signature + event-id dedup.
- **Stream:** private R2 bucket; **path-scoped signed cookies ≤60s** (never a blanket URL); presign constrained (type/size/owner-prefix) + quarantine + ffprobe.
- **Service-to-service:** per-service identity (mTLS / signed service JWT), not a shared secret; internal ingress only.
- **Secrets:** env/user-secrets/platform store; never committed; scrubbed from logs. Parameterized queries only.

Before merging anything in auth/payments/stream/upload/chat: run the `qa-agent` (or `/security-review`) against `docs/SECURITY.md`.
