# Nexora LMS — Security Design (Threat → Mitigation)

> Companion to `plan.md` §8. This is the security contract reviewers check against.
> Format: each row is a concrete threat, the control that closes it, and where it lives.
> Status legend: **✅ designed** · **⚠️ residual risk (accepted, documented)** · **🔜 phase-2**

---

## 0. Trust Boundaries

```
Untrusted ───────────────┐
  Browser / SPA          │  (holds access JWT in memory only; refresh in HttpOnly cookie)
                         ▼
              ┌──────────────────────┐   ← ONLY public surface
              │  YARP Gateway        │     TLS termination (same-site SPA+API),
              │  JWT validate, rate  │     rate limit, request-size caps
              └──────────┬───────────┘
   ═══════════ internal ingress only (not internet-reachable) ═══════════
                         ▼
        Identity · Catalog · Payments · Learning · Media · Chat · AI
                         │  service-to-service = per-service identity (mTLS / signed service JWT)
                         ▼
        Postgres (db-per-service)  ·  RabbitMQ  ·  Redis  ·  R2/CDN
```

**Core rule:** every service treats *every* inbound value — role, ownership, enrollment, userId, price — as **untrusted until re-verified server-side**. No authorization decision is ever made from a client-supplied claim.

---

## 1. Authentication

| # | Threat | Mitigation | Where | Status |
|---|---|---|---|---|
| A1 | Credential stuffing / brute force | Per-account lockout (5 fails → 10-min temp lock) **and** per-IP rate limit (20/min) on `/api/auth` at gateway; CAPTCHA on register + after lockout deferred | Identity + Gateway | ✅ (CAPTCHA 🔜) |
| A2 | Password DB theft | Argon2id (or ASP.NET Identity PBKDF2 with high iteration) hashing; never reversible; salts per-user | Identity | ✅ |
| A3 | Access-token theft (XSS) | Access JWT held **in memory only** (module-scope var, M4 — never localStorage), short TTL (≤15 min); output encoding via React JSX; **strict CSP + security headers at the gateway (M10)**; SPA-document CSP set at the Cloudflare Pages host (DEPLOY.md §4) | SPA + Gateway | ✅ |
| A4b | Multi-tab refresh race (self-DoS) | Cross-tab **Web Locks** mutex + per-tab single-flight on `/api/auth/refresh` — restored tabs refresh serially with the latest cookie instead of replaying a rotated one into reuse detection | SPA | ✅ (M4) |
| A4 | Refresh-token theft | Refresh token in **HttpOnly + Secure + SameSite=Strict** cookie; **rotation on every use** with **reuse detection** — presenting an already-rotated token revokes the entire token family and forces re-login | Identity | ✅ |
| A5 | CSRF on refresh/logout | Refresh & logout are **POST**; `SameSite=Strict` on the refresh cookie; cookie scoped to `/api/auth` path only. Accepted variant: Strict+POST+path-scope in lieu of a double-submit token (Strict blocks cross-site sends outright) | Identity + Gateway | ✅ |
| A6 | Token forgery | RS256 asymmetric signing; gateway validates signature+`iss`+`aud`+`exp`; services **re-validate** (defense in depth); key rotation via JWKS | Gateway + all services | ✅ |
| A7 | Session fixation / no logout | Logout revokes refresh-token family server-side (not just cookie clear); revocation list checked on refresh | Identity | ✅ |

---

## 2. Authorization (3 roles + resource ownership)

| # | Threat | Mitigation | Where | Status |
|---|---|---|---|---|
| Z1 | Privilege escalation via client role claim | Role read **only** from the signed JWT, issued server-side; never from request body/header | All services | ✅ |
| Z2 | IDOR — educator edits another educator's course | **Cross-cutting ownership filter**: every educator/media/earnings resource checked against `Course.EducatorId == caller.sub` before mutation; Admin bypasses. Implemented as an authorization policy/handler, not ad-hoc per-controller checks | Catalog, Media, Payments | ✅ |
| Z3 | Unapproved educator publishes | Publish gated on `EducatorProfile.ApprovalStatus == Approved`, checked server-side | Catalog + Identity | ✅ |
| Z4 | Student reaches educator/admin routes | Role policies at gateway **and** re-checked in-service | Gateway + services | ✅ |
| Z5 | Non-enrolled user streams paid content | Stream authz chain (see `PAYMENT_AND_STREAM_HARDENED.md` §2) | Media + Learning | ✅ |
| Z6 | Enrollment claim forged to unlock content | Enrollment verified against `learning_db`, never a client value; Media never trusts a "isEnrolled" header | Media + Learning | ✅ |

---

## 3. Payments & Payouts

| # | Threat | Mitigation | Where | Status |
|---|---|---|---|---|
| P1 | Client tampers with amount | Order created **server-side**; price **snapshotted into the order** at creation; verification compares captured amount to the snapshot, not live Catalog price | Payments | ✅ |
| P2 | Forged payment success | HMAC signature (`razorpay_order_id\|razorpay_payment_id` + secret) verified **server-side**; enrollment only via verified `PaymentVerified` event | Payments | ✅ |
| P3 | Double enrollment / double charge | Enrollment idempotent on `orderId` (unique constraint); saga consumer dedups; re-checks amount vs. snapshot | Learning | ✅ |
| P4 | Webhook replay / duplication | Webhook signature-verified **and** deduped on Razorpay event id (idempotency table); at-least-once safe | Payments | ✅ |
| P5 | Route transfer fails after capture (platform holds educator funds) | Explicit transfer state machine: `PendingTransfer → Transferred / TransferFailed`; failed transfers retried with backoff + alert; ledger reflects true state; reconciliation job vs. Razorpay | Payments | ✅ |
| P6 | Commission manipulation | Commission % read from **server config**, never client; split computed server-side; `PlatformCommission + EducatorShare == Amount` asserted | Payments | ✅ |
| P7 | Refund → access not revoked | Refund webhook → emit `Unenrolled` → Learning removes enrollment → Chat updates read-model → stream authz cache invalidated | Payments → Learning → Chat/Media | ✅ |

> Full flow in **`PAYMENT_AND_STREAM_HARDENED.md` §1**.

---

## 4. Content Protection (video)

| # | Threat | Mitigation | Where | Status |
|---|---|---|---|---|
| C1 | Public MP4 scraping | No public MP4s; HLS only; segments in a private R2 bucket | Media + R2 | ✅ |
| C2 | Signed-URL sharing / hotlinking | **Path-scoped signed cookies** (HMAC over `courseId\|lessonId\|assetId\|exp`, ≤60s renewable), not a blanket URL. **Enforced at the Media origin ✅**; the CDN-edge leg needs a Cloudflare Worker (R2 has no native signed-cookie eval — DEPLOY.md §9), so HLS is **origin-proxied through Media at launch** | Media (origin ✅; CDN edge 🟡) | ✅ origin / 🟡 CDN edge |
| C3 | Enrolled user rips the full video | **Accepted residual risk**: without DRM (Widevine/FairPlay) a legitimately-enrolled user *can* download HLS segments. Signed URLs + short TTL raise the effort bar but do **not** stop this. DRM is out of scope for the demo. | — | ⚠️ |
| C4 | Presigned upload abuse (storage bomb / malicious file) | Presign policy constrains **content-type, max size, key prefix**; server validates file (ffprobe) before transcode; quarantine bucket until validated | Media | ✅ |

> Full flow in **`PAYMENT_AND_STREAM_HARDENED.md` §2**.

---

## 5. Chat / Messaging

| # | Threat | Mitigation | Where | Status |
|---|---|---|---|---|
| M1 | Message someone you shouldn't | Every send re-verifies membership **and** the type rule via the single `MessageService`→`ChatAuthorizer` path (hub + REST share it) | Chat | ✅ (M9) |
| M2 | Stale enrollment read-model lets removed user chat | Read-model updated by `EnrollmentCreated`/`Unenrolled` (durable outbox+broker, idempotent) **plus a periodic reconciler (M10)** that diffs the projection vs Learning's authoritative snapshot every 15 min and repairs drift (deletes stale rows, adds/fixes missing) — the staleness bound is the sweep interval | Chat + Learning | ✅ (events M9 + reconciler M10) |
| M3 | Blocked user still receives pushes | On block/unenroll, server removes the user from the SignalR group (not just a send-side check). Single-instance ✅; multi-instance needs the connection tracker in Redis (🔜, masked in Phase 1 by the DB send-gate) | Chat | ✅ (M9, single-instance) |
| M4 | Spam / flooding | **Per-user send rate limit enforced in `MessageService`** (30/10s, covers BOTH hub + REST — middleware can't gate hub invocations). Report/flag + moderation UI 🔜 | Chat | ✅ rate-limit (M9); 🔜 moderation |
| M5 | Educator swamped | Office-hours / DND toggle on student↔educator DMs | Chat | ✅ |

> **Chat accepted-behavior decisions (review #11/#14, explicit):** (a) reading EXISTING
> conversation history is gated on participant membership only — sends are re-authorized
> (M1), reads persist WhatsApp-style after unenroll/block; non-participants get 404.
> (b) the progress heartbeat (highest-volume write) does not validate lesson↔course
> membership — enrolled-gated + self-scoped + upsert-deduped bounds abuse to the caller's
> own rows; validating on that hot path would defeat plan-§9 buffering.

---

## 6. Service-to-Service & Infra

| # | Threat | Mitigation | Where | Status |
|---|---|---|---|---|
| S1 | Internal endpoints reachable from internet | Services on **internal ingress only**; only the gateway has public ingress (verified per-platform — Container Apps/Cloud Run default to public, must be overridden) | Platform config | ✅ |
| S2 | One leaked secret = whole mesh | **In code (M5):** `/internal/*` requires a shared `X-Internal-Token` (per-run, constant-time, fails closed) + gateway hard-denies `/internal/*` — closes the flat-network hole (payout accounts, ownership). **Per-service identity (mTLS / signed service JWT) is a platform-ingress concern** completed at deploy (DEPLOY.md §5) — can't be meaningfully exercised in the local Aspire loop, so it stays 🟡 until the environment is wired | All services + platform | 🟡 (app-token ✅; per-service identity = deploy) |
| S3 | Secrets in source / logs | Secrets via env / user-secrets / platform secret store; never committed; scrubbed from logs and traces | All | ✅ |
| S4 | SQL injection | EF Core parameterized queries only; no string-built SQL; FluentValidation on every inbound DTO | All | ✅ |
| S5 | Oversized request / payload DoS | Request-size caps + timeouts at gateway; upload size bound in presign policy | Gateway + Media | ✅ |
| S6 | Cross-service DB access (boundary break) | Each service touches **only its own DB**; enforced by separate connection strings + review | All | ✅ |
| S7 | Cache used as an authz backdoor | Stream-authz cache keyed on (user, lesson), short TTL, **invalidated on unenroll/refund** | Media | ✅ |

---

## 7. AI Tutor (§12b — designed, not built)

| # | Threat | Mitigation | Status |
|---|---|---|---|
| I1 | API key in SPA | Anthropic key **server-side only** in `AI` service | 🔜 |
| I2 | Chatbot used to exfiltrate paid content | Access-gated retrieval — only chunks from courses the user can access; enrollment checked before retrieval | 🔜 |
| I3 | Prompt injection via lesson content | Retrieved transcripts treated as **data, not instructions**; system prompt isolates grounding context; tool calls scoped to the authenticated user server-side (never a model-supplied userId) | 🔜 |
| I4 | Cost abuse / spend blowout | Per-user rate limit at gateway; tiered model routing (Haiku default); prompt caching | 🔜 |

---

## 8. Transport & Headers (baseline)

- HTTPS everywhere; HSTS.
- Cross-origin: **none by design** — SPA + API ship same-site (one domain: SPA `/`, API `/api`; decided 2026-07-04), which keeps the refresh cookie `SameSite=Strict` and leaves no CORS surface to configure. If a second origin is ever added, it needs a strict allowlist AND a CSRF re-design (Strict stops protecting cross-site sends).
- Security headers: `Content-Security-Policy`, `X-Content-Type-Options: nosniff`, `Referrer-Policy`, `X-Frame-Options: DENY`.
- Cookies: `Secure`, `HttpOnly`, `SameSite` (Strict for refresh, Lax elsewhere as needed).

---

## 9. Residual Risks (explicitly accepted for the demo)

1. **No video DRM** (C3) — enrolled users can rip HLS. Mitigated by signed short-TTL access, not eliminated.
2. **Free-tier infra ceilings** — Neon / CloudAMQP free tiers cap connections/throughput; production would need paid tiers + pooling. Not a security hole but a stated availability limit.
3. **Single Postgres instance** — logical db-per-service, physical shared blast radius. Acceptable at demo scale.

---

*Reviewed against `plan.md` §8. Update this table before each milestone's hardening pass (Milestone 10).*
