# Nexora — Architecture (as-shipped, M1–M10)

> The reviewer's map. Authoritative design is `plan.md`; this is the built system.

## System
.NET 10 microservices orchestrated by **.NET Aspire**; **React 19 (Vite)** SPA.
**YARP gateway** is the only public entry; every service is internal-ingress only,
owns its **own Postgres database**, and talks to peers via **events** (MassTransit /
RabbitMQ) or **`/internal/*` HTTP reads** — never a shared table.

```
SPA (Cloudflare Pages) ─ same-site ─► Gateway (YARP) ─► { Identity, Catalog, Payments,
   Learning, Media, Chat }  ·  TranscodeWorker (queue-driven)
        events: MassTransit + RabbitMQ (transactional outbox)   reads: /internal/* (token-gated)
        data: Neon Postgres (db-per-service, pooled) · Redis · Cloudflare R2/CDN
```

## Services
| Service | Owns | Responsibility |
|---|---|---|
| **Gateway** | — | Sole public surface; JWT validate, security headers, rate limits, size caps, routing |
| **Identity** | `identity-db` | Register/login/refresh (RS256 + JWKS), 3 roles, educator approval, admin |
| **Catalog** | `catalog-db` | Courses/sections/lessons, FTS search, ownership, publish → `LessonPublished` |
| **Payments** | `payments-db` | Razorpay order+snapshot → verify → 50/50 Route split → outbox `PaymentVerified`; refund → `Unenrolled`; educator/admin money dashboards |
| **Learning** | `learning-db` | Idempotent enrollment (from `PaymentVerified`) → `EnrollmentCreated`; progress (Redis-buffered); enrollment snapshot for Chat |
| **Media** | `media-db` | Presigned upload → quarantine → ffprobe → `VideoUploaded`; stream authz (path-scoped signed cookies) + `LessonPublished` projection |
| **TranscodeWorker** | — | `VideoUploaded` → FFmpeg HLS ladder → R2 → `VideoReady` (ephemeral) |
| **Chat** | `chat-db` | SignalR 1:1 DM; event-fed enrollment read-model (+ reconciler); every send re-authorized |

## The event flow (money → access → everything)
```
Payments.verify ──PaymentVerified──► Learning ──EnrollmentCreated──► Chat (read-model)
   │  (Route split, ledger, outbox)      │  (idempotent enrollment)      Media (stream authz via /internal)
   └──refund webhook──► Unenrolled ──────┴──► Learning (revoke) · Chat (revoke+group evict) · Media (cache bust)
Catalog.publish ──LessonPublished/Retired──► Media (stream-authz projection)
Media.upload ──VideoUploaded──► TranscodeWorker ──VideoReady──► Media (asset Ready)
```

## Cross-cutting (shared in `Nexora.ServiceDefaults`)
- **Auth:** `AddNexoraJwtAuthentication()` — RS256 via Identity's JWKS, fails closed. Every JWT-validating service needs `.WithReference(identity)` in AppHost.
- **Errors:** `GlobalExceptionHandler` → consistent RFC-7807 problem-details + correlation id, never leaks; maps oversized/malformed to 413/400.
- **Hardening:** gateway security headers + CSP, 1 MB request cap (S5), OpenTelemetry logs/traces/metrics.
- **Internal auth (interim):** `X-Internal-Token` on `/internal/*` (→ per-service identity/mTLS at deploy).

## Deliberate restraint (plan §4b)
Pragmatic layered services (no MediatR/CQRS/event-sourcing); events only where decoupling pays; sync HTTP for reads. Reviewed against this at every milestone.

## Where the money/access invariants live
- Price **snapshot** at order creation; verify vs snapshot, not live price (P1).
- Split from **server config**, integer paise, sums exactly (P6); transactional **outbox** (no dual-write).
- Enrollment **idempotent on OrderId** (P3); refund revokes across Learning/Chat/Media (P7).
- Stream: **path-scoped signed cookies ≤60s** from a private bucket (C1/C2); enrollment re-checked, cached ≤60s, busted on unenroll (S7).
- Chat: **every send re-authorized** against the event-fed read-model (M1), reconciled vs Learning (M2).

## Docs
`plan.md` (authoritative) · `SECURITY.md` (threat→mitigation) · `PAYMENT_AND_STREAM_HARDENED.md` (§1 saga, §2 stream) · `COST.md` (tiering) · `DEPLOY.md` (deploy) · `API.md` (endpoints) · `server/m1..m10.md` (per-milestone runbooks).
