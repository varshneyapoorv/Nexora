# Nexora LMS — Implementation Plan

> Production-like Learning Management System (Udemy-inspired)
> **Stack:** .NET 10 microservices (orchestrated with **.NET Aspire**) + React 19 (Vite)
> **Messaging:** MassTransit + RabbitMQ · **Video:** HLS on Cloudflare R2/CDN
> **Status:** APPROVED — architecture: full microservices

---

## 1. Objectives (from brief)

A visitor can: browse/search courses publicly → view course + preview lessons → register → login → pay (Razorpay test mode) → get enrolled → watch videos with a modern player (resume, shortcuts, quality, PiP, subtitles) → chat with peers and the educator. **Three roles:** **Educators** author their own courses and earn a revenue split (Razorpay Route); **Admin** (platform owner) approves educators and oversees the platform; **Students** learn. **Security and cost-efficiency are first-class evaluation criteria**, designed in from the start.

---

## 2. Architecture — Microservices (.NET Aspire)

```
                         ┌──────────────────────────┐
   React 19 SPA  ──HTTPS─►   YARP API Gateway        │  (edge: rate limit,
   (Cloudflare Pages)      │   + JWT validation       │   JWT check, routing)
                           └───┬───┬───┬───┬──────────┘
             ┌─────────────────┘   │   │   └─────────────────┐
             ▼                     ▼   ▼                     ▼
     ┌──────────────┐     ┌──────────────┐   ┌──────────────┐   ┌──────────────┐
     │  Identity    │     │   Catalog    │   │   Payments   │   │   Media      │
     │  users/roles │     │ courses/     │   │  Razorpay/   │   │ assets/      │
     │  JWT/refresh │     │ lessons      │   │  orders      │   │ signed URLs  │
     └──────┬───────┘     └──────┬───────┘   └──────┬───────┘   └──────┬───────┘
            │ db                 │ db               │ db               │ db
            ▼                    ▼                  ▼                  ▼
     ┌──────────────────────────────────────────────────────────────────────┐
     │  PostgreSQL  (database-per-service: identity_db, catalog_db, …)       │
     └──────────────────────────────────────────────────────────────────────┘

     ┌──────────────┐        events        ┌───────────────────────────────┐
     │  Learning    │◄────────────────────►│   RabbitMQ (MassTransit)      │
     │ enrollments/ │  PaymentVerified     │   PaymentVerified,            │
     │ progress     │  VideoReady          │   VideoUploaded, VideoReady   │
     └──────────────┘                      └───────────────┬───────────────┘
                                                           ▼
                                            ┌───────────────────────────────┐
                                            │  Transcode Worker (ephemeral) │
                                            │  FFmpeg → HLS → R2 → VideoReady│
                                            └───────────────────────────────┘
```

**.NET Aspire** is the orchestrator: an **AppHost** project wires up every service + RabbitMQ + Postgres, provides service discovery, a live dashboard, and distributed tracing. A shared **ServiceDefaults** project gives every service health checks, OpenTelemetry, and resilient HTTP handlers for free.

*(Diagram shows the core mesh; also behind the gateway: the **Chat** service — SignalR + a small Redis backplane, §9b — and the future **AI** tutor service, §12b. Event set across the bus: `PaymentVerified`, `EnrollmentCreated`, `Unenrolled`, `VideoUploaded`, `VideoReady`, `LessonPublished`, `MessageReceived` — all via the transactional outbox, §4.)*

**Core principle:** the **Gateway is the only public entry point**; each service owns its own database and never reads another service's tables — only via API calls or events. This is the boundary reviewers actually check.

---

## 3. Services & Ownership

| Service | Owns (its DB) | Public? | Key responsibility |
|---|---|---|---|
| **Gateway** (YARP) | — | edge | Routing, rate limiting, JWT validation; same-site with the SPA (no CORS by design) |
| **Identity** | users, **roles (Student/Educator/Admin)**, educator approval status, refresh tokens | auth | Register/login/refresh/logout, issue JWT, educator self-register → **Admin approval**, role elevation |
| **Catalog** | **educator-owned** courses, sections, lessons | yes (reads) | Public browse/search (**Postgres FTS / `tsvector`**, not `ILIKE`)/detail; educator authors **their own** courses (resource-scoped) |
| **Payments** | payment records, Razorpay orders, **split/transfer records, educator earnings ledger** | student/educator | Create order, **verify HMAC signature**, **split via Razorpay Route** (configurable platform commission, remainder transferred to educator), emit `PaymentVerified` |
| **Learning** | enrollments, lesson progress | student | Consume `PaymentVerified`→enroll; My Courses, Continue Learning, progress |
| **Media** | video assets, HLS keys, status, lesson→course projection | educator/admin | Hardened presigned upload (quarantine + `ffprobe`), **path-scoped signed HLS cookies**, orchestrate transcode |
| **Chat** | conversations, messages, connection requests, relationship flags | student/educator | Real-time DM & course-group messaging (see §9b) |
| **Transcode Worker** | (stateless) | internal | FFmpeg → multi-quality HLS → R2, emit `VideoReady` |

Progress lives in **Learning** (student-centric learning data), not Catalog (public content) — different scaling/security profile.

**Three roles:** **Admin** (platform owner — manages users, approves/suspends educators, moderates content & chat, sees all revenue) · **Educator** (creates/manages *their own* courses, uploads videos, sees *their* students & earnings) · **Student** (browses, purchases, learns, chats). Course authoring is the **educator's** job; Admin oversees, not authors.

**Revenue split:** each sale is split at capture via **Razorpay Route** by a **configurable platform commission** — default **50/50** (a ₹1000 sale → ₹500 to the educator's linked account, ₹500 retained by the platform). The rate is configurable per platform (and could later be per-educator). Educators onboard a **Route linked account** (test-mode KYC); Payments records every split in an **earnings ledger** and exposes educator earnings + payout status.

---

## 4. Inter-Service Communication

**Async events (MassTransit + RabbitMQ), via the transactional-outbox pattern** — each event is written in the *same DB transaction* as the state change and published by a relay, closing the "committed the state but the broker was down" dual-write hole. Used for the workflows that cross a boundary and must survive retries:

- **Payment → Enrollment → Payout saga:** price is **snapshotted into the order at creation**; on `/verify`, Payments checks HMAC **and** captured-amount == snapshot → **Route split** (commission from server config) → earnings ledger (`Pending`) → outbox `PaymentVerified{userId, courseId, educatorId, orderId, amount}` → Learning consumes **idempotently** (unique `orderId`, re-checks vs. snapshot) → creates enrollment → outbox `EnrollmentCreated` (Chat read-model). The **Route transfer runs its own state machine** (`Pending → Transferred/Failed`, retried with backoff), reconciled from signature-verified, **event-id-deduped** Razorpay webhooks; the platform never reports an educator "paid" until the ledger entry is `Settled`. Full design: `docs/PAYMENT_AND_STREAM_HARDENED.md` §1.
- **Refund → revoke:** refund webhook (verified, deduped) → ledger Debit + split reversed → `Unenrolled{userId, courseId}` → Learning removes enrollment · Chat drops course-group membership · Media invalidates the `(user, course)` stream-authz cache.
- **Video pipeline:** Media publishes `VideoUploaded` → Worker transcodes → `VideoReady{assetId, hlsKey, qualities}` → Media marks asset `Ready`. Catalog publishes `LessonPublished` → Media projects `(lessonId → courseId, isPreview)` locally (used by stream authz below).

**Sync calls (HTTP via Aspire service discovery)** — for read-time composition:

- **Stream authorization:** Media receives `/stream/lesson/{id}` → resolves `(courseId, isPreview)` from its **local `LessonPublished` projection** (falls back to a sync Catalog call only on projection miss, so enrolled playback survives Catalog downtime) → if not preview, checks enrollment in **Learning** → issues **path-scoped signed cookies** (authorizing only `/{courseId}/{lessonId}/*`, TTL ≤60s, renewed by the player) — **not** a blanket signed URL. Grant cached on `(user, lesson)` ≤60s and **invalidated on `Unenrolled`/refund**. Previews short-circuit (no Learning call). Full design: `docs/PAYMENT_AND_STREAM_HARDENED.md` §2.
- **My Courses composition avoided:** Learning captures a **course snapshot** (title/thumbnail/price) at enrollment time, so the dashboard needs no live Catalog call.

**Contracts:** shared `Nexora.Contracts` project holds event/message DTOs so producers and consumers can't drift.

---

## 4b. Architecture Principles (intentional restraint)

Clean architecture and event-driven are **not alternatives** — they answer different questions. We use both, deliberately kept lean:

- **Inside a service → pragmatic layered ("clean-ish"), not full Clean Architecture.** Each service keeps Api / Domain / Infrastructure separation and dependency inversion at the boundaries (the parts that aid testability and review). We deliberately **avoid** ceremony that doesn't earn its place: no MediatR-everywhere, no interface-per-class, no use-case objects for trivial CRUD. Over-abstraction is treated as a defect, not a virtue.
- **Between services → selectively event-driven, not event-everything.** Async events (MassTransit + RabbitMQ) are used where decoupling/retry-safety genuinely pays: the two core workflows `Payment → Enrollment` (`PaymentVerified → EnrollmentCreated`) and `VideoUploaded → Transcode → VideoReady`, plus lightweight fan-out on existing events — Chat projects `EnrollmentCreated` into its enrollment read-model and rides the bus for offline `MessageReceived` notifications. Read-time queries (catalog reads, stream authorization) use **synchronous HTTP** — wrapping simple reads in events would add latency and complexity for no benefit.
- **Explicitly out of scope:** event sourcing, choreography-everywhere, and full CQRS. "Event-driven" here means *messaging between services*, not *rebuilding state from an event log*. These heavier patterns aren't justified at this scale and would hurt the cost/maintainability story.

**Net:** clean-ish layering *within* services + selective event-driven messaging *between* services — each applied where it pays for itself, and no further.

---

## 5. Technology Choices

| Concern | Choice | Why |
|---|---|---|
| Orchestration | **.NET Aspire** (AppHost + ServiceDefaults) | Modern .NET 10 story: service discovery, dashboard, tracing, one-command local run |
| Gateway | **YARP** | Native .NET reverse proxy, config-driven |
| Messaging | **MassTransit + RabbitMQ** | Durable events, retries, sagas; broker via docker/CloudAMQP |
| DB | **PostgreSQL** (local → Neon), db-per-service | Free tiers; one instance, many databases |
| Auth | ASP.NET Identity + JWT access + rotating refresh (HttpOnly cookie) | Roles, hashing, lockout |
| Validation | FluentValidation | Explicit, testable |
| Payments | Razorpay test mode, server-side signature verify | Mandated |
| Storage/CDN | **Cloudflare R2 + CDN** | **$0 egress** — video is the cost driver |
| Video | **HLS** multi-quality via FFmpeg | Adaptive streaming |
| Frontend | React 19 + Vite + TS + TanStack Query + Tailwind + shadcn/ui | Modern, responsive |
| Player | **hls.js** + custom controls | Shortcuts, resume, PiP, quality, subtitles |
| Testing | xUnit + WebApplicationFactory; Vitest + RTL | Auth/payment/API tests |

---

## 6. Solution Structure

```
LMS/
├─ backend/
│  └─ Nexora.sln
│     ├─ Nexora.AppHost/            # .NET Aspire orchestrator
│     ├─ Nexora.ServiceDefaults/    # health, OTel, resilience (shared)
│     ├─ Nexora.Contracts/          # event/message DTOs (shared)
│     ├─ gateway/  Nexora.Gateway/  # YARP
│     ├─ services/
│     │   ├─ Identity/   (Api / Domain / Infrastructure)
│     │   ├─ Catalog/
│     │   ├─ Payments/
│     │   ├─ Learning/
│     │   ├─ Media/
│     │   └─ Chat/       (SignalR hub; Redis backplane wired via AppHost)
│     ├─ workers/  Nexora.TranscodeWorker/
│     └─ tests/    Nexora.Tests/
├─ frontend/  (features: auth, courses, player, student-dashboard, educator-dashboard, admin, checkout, chat)
└─ docs/  (COST.md, SECURITY.md, PAYMENT_AND_STREAM_HARDENED.md, API.md, ARCHITECTURE.md)
```

Each service is internally kept pragmatic-layered (Api / Domain / Infrastructure) — no CQRS/MediatR unless it earns its place.

---

## 7. Data Model (per service)

- **Identity:** User(Id, Email, PasswordHash, DisplayName, **Role[Student|Educator|Admin]**, CreatedAt), **EducatorProfile(UserId, Bio, ApprovalStatus[Pending|Approved|Suspended], RouteLinkedAccountId)**, RefreshToken(hashed, expiry, revoked)
- **Catalog:** Course(Slug, Title, Subtitle, Desc, ThumbnailUrl, TrailerUrl, **EducatorId, EducatorDisplayName**, Price, Level, IsPublished), Section(CourseId, Title, Order), Lesson(SectionId, Title, Order, DurationSec, MediaAssetId, IsPreview)
- **Payments:** Payment(UserId, CourseId, **EducatorId**, RazorpayOrderId, RazorpayPaymentId, SignatureVerified, Amount, Status), **Split(PaymentId, PlatformCommission, EducatorShare, RouteTransferId, TransferStatus)**, **EarningsLedger(EducatorId, PaymentId, Amount, Type[Credit|Payout], CreatedAt)**
- **Learning:** Enrollment(UserId, CourseId, CourseSnapshot, CreatedAt — unique User+Course), LessonProgress(UserId, LessonId, PositionSec, Completed, UpdatedAt — unique User+Lesson)
- **Media:** VideoAsset(Id, StorageKey, HlsPlaylistKey, Status, Qualities[])
- **Chat:** Conversation(Type, CourseId?), Participant(ConvId, UserId, Role), Message(ConvId, SenderId, Body, SentAt), ConnectionRequest(FromUserId, ToUserId, CourseId, Status), UserRelationship(UserId, OtherUserId, Blocked, Muted, Archived)

---

## 8. Security Design (evaluation-critical)

- **Edge:** Gateway is sole public surface; services bind to the internal network only. HTTPS everywhere; **SPA and API are deployed SAME-SITE** (one registrable domain, SPA at `/`, API at `/api` — decided 2026-07-04), so no cross-origin requests exist: no CORS surface, and the refresh cookie keeps `SameSite=Strict`. **Rate limiting** on auth + payment routes.
- **AuthN:** short-lived access JWT held **in memory** (≤15 min, **RS256 + JWKS**) + **rotating refresh token in HttpOnly+Secure+SameSite=Strict cookie** with **reuse detection** (a replayed token revokes the entire token family); per-account lockout **and** per-IP rate limit. Gateway validates signature/`iss`/`aud`/`exp`; services re-validate (defense in depth).
- **AuthZ (three roles):** role policies (`Student`/`Educator`/`Admin`) **plus resource-ownership checks** — an educator may only edit/delete/upload-to/view enrollments for **their own** courses (verified server-side against `Course.EducatorId`, never a client claim); Admin bypasses ownership. Educators can only publish once **Admin-approved**. A service never trusts a client-supplied role, ownership, or enrollment claim.
- **Payments & payouts:** order + **price snapshot** created server-side; **HMAC verified server-side**; captured amount compared to the **snapshot** (not live price); enrollment only via the verified `PaymentVerified` event; **idempotent** on order id. Commission from **server config** (asserted `commission + educatorShare == amount`); **Route transfer has its own state machine** reconciled via signature-verified, event-id-deduped webhooks; events emitted via **transactional outbox**.
- **Service-to-service:** **per-service identity** — mTLS or short-lived signed service JWTs (`iss`/`aud`), **not** a single shared bearer, so a leaked credential can't unlock the whole mesh; internal ingress only, never exposed through the gateway.
- **Content:** no public MP4s; segments in a **private** R2 bucket served via **path-scoped signed cookies** (≤60s, renewable) — not a blanket URL; presigned uploads constrained by **content-type + size + owner key prefix**, landing in a **quarantine** bucket → `ffprobe` validation before `VideoUploaded`. **Residual risk (accepted, documented):** without DRM an enrolled user can still rip HLS segments.
- **Input/secrets:** FluentValidation on every DTO; EF parameterized queries; secrets via env/user-secrets/platform store, never committed, scrubbed from logs. 

> **Security contract lives in the companion docs:** full threat→mitigation matrix in `docs/SECURITY.md`; payment-saga & stream-authz internals (with the exact failure modes P1–P7, C1–C4) in `docs/PAYMENT_AND_STREAM_HARDENED.md`. These are the artifacts reviewers check against.

---

## 9. Video Pipeline & Player

**Pipeline (cost-optimized):** The **educator** (owner of the course) gets a **presigned R2 upload URL** — constrained by **content-type whitelist, max size, and an owner-scoped key prefix** (`raw/{educatorId}/…`, so no educator can overwrite another's asset) — and uploads directly to R2 into a **quarantine** prefix. A validation step (`ffprobe`) confirms it's a real media file of allowed codec/duration **before** `VideoUploaded` is emitted → **ephemeral FFmpeg worker** transcodes to HLS (360/480/720p; 1080p optional), writes `master.m3u8`+segments to a **private** R2 bucket, emits `VideoReady`, **then exits** (no idle compute). Playback is gated by **path-scoped signed cookies** (§4, `docs/PAYMENT_AND_STREAM_HARDENED.md` §2). **One course** is fully self-transcoded to real HLS; remaining courses use YouTube-embedded lessons for breadth.

**Player (React over hls.js):** play/pause, seek, volume, **keyboard shortcuts** (space, ←/→, ↑/↓, f, m, </>), **resume from saved position** (progress PUT every ~5s + on pause/unload), fullscreen, **speed control**, **Picture-in-Picture**, **quality selector** (HLS levels), **subtitles** (WebVTT).

**Progress write path (scale-aware):** the ~5s progress PUT is the platform's **highest-volume write** (one per active viewer, far exceeding payments/catalog). To keep it off the connection-capped Postgres hot path, progress is **debounced client-side** and **buffered in Redis** (last-write-wins per `User+Lesson`), **flushed to `learning_db` periodically** (and on pause/unload). This trades a few seconds of durability on the resume marker — an acceptable loss for a progress bookmark — for an order-of-magnitude fewer DB writes.

---

## 9b. Chat / Messaging Service

Real-time chat is **stateful and independently scaled**, so it's its own service (`Chat`) in the Aspire mesh, with its own database. Transport is **SignalR** (native .NET — keeps the single stack; WebSockets with fallback).

**Three conversation types:**
1. **Student ↔ student** — only between users enrolled in a **shared course**, and only after a **connection request is accepted** (pending → accepted/rejected).
2. **Student ↔ educator** — an enrolled student can message the course's educator **directly (no request)**; educators get an **office-hours / DND toggle** to avoid being swamped.
3. **Group chat** — **educator/admin-created course cohorts, one per course, auto-membership**: enrolled students are added automatically and removed on unenrollment.

**Relationship features (per-user flags, WhatsApp-style):** block / unblock / mute / archive.

**Access control (security-critical, re-checked on every send):**
- Chat keeps a **local read model of enrollments**, updated via the `EnrollmentCreated` (and unenroll) events — avoids a cross-service hop per message (chat is high-frequency). Because this is an **eventually-consistent replica used for authorization**, it carries a **staleness bound**: a **periodic reconciliation** against Learning corrects drift, and on `Unenrolled` the server both updates the read-model **and drops the user from the SignalR group** (send-side check alone isn't enough — a live connection would otherwise keep receiving pushes). See `docs/SECURITY.md` M2/M3.
- Every message send re-verifies: sender is a member of the conversation **and** the enrollment/connection rule for that conversation type still holds.
- Rate-limited per user (anti-spam); message send/history gated at the gateway.

**Data model (own DB):** Conversation(type, courseId?), Participant(convId, userId, role), Message(convId, senderId, body, sentAt), ConnectionRequest(fromUserId, toUserId, courseId, status), UserRelationship(userId, otherUserId, blocked/muted/archived flags). Media references only (no blobs — see below).

**Real-time delivery & offline:** SignalR pushes to connected clients; **Redis backplane** when running >1 instance. Offline users get a notification event (`MessageReceived`) → email/push via the existing bus. **Moderation:** report/flag a message + educator/admin visibility.

**Phasing (so the WhatsApp feature set doesn't swallow the project):**
- **Phase 1 (v1):** 1:1 DM (student↔student with request/accept, student↔educator direct), block/mute/archive, persistence, real-time delivery. **Text-only.**
- **Phase 2:** educator-created course group cohorts.
- **Phase 3:** presence, typing indicators, read receipts, reactions, **media attachments → Cloudflare R2** (reference stored in the message, never in the DB).

**Cost note:** Chat is the **one service that can't scale to zero** (persistent WebSocket connections) + a small Redis for the backplane — a modest, honestly-documented bump. Text messages are tiny; deferring attachments and presence to later phases keeps v1 cheap. Media, when added, reuses R2 (no new storage cost).

---

## 10. Cost Estimate & Justification

The microservice split is defended on cost by **tiered hosting**: latency-critical services keep **one warm replica**, everything bursty **scales to zero**. Blanket scale-to-zero was rejected as dishonest — the stream-authz path (Gateway → Media → Learning) plus ≤60s cookie renewal would stack cold starts into multi-second "play video" stalls, *and* the renewal drumbeat means Media/Learning never idle to zero in practice anyway.

**Warm tier (min-1 replica):** Gateway, Media, Learning, Catalog, **Payments** — the video-playback critical path, plus Payments because its transfer-retry sweep must keep running when no requests arrive (money owed to educators can't wait for a cold start; moved at M5). **Scale-to-zero tier:** Identity, Transcode, (future) AI — bursty, cold-start-tolerant. **Always-on:** Chat (persistent WebSockets) + Redis.

| Service | Plan | Est. ₹/mo |
|---|---|---|
| Compute — **warm tier** (Gateway/Media/Learning/Catalog/Payments, min-1) | ~1 always-on replica each | ~₹375–750 |
| Compute — **scale-to-zero tier** (Identity/Transcode) | pay-per-request | ~₹0–100 |
| PostgreSQL — Neon (one instance, many DBs) **+ pooler** | free tier + PgBouncer/Neon pooler | ₹0 |
| RabbitMQ — CloudAMQP | free ("Little Lemur") | ₹0 |
| Redis — progress buffer + Chat backplane (shared) | small instance | ~₹0–150 |
| Cloudflare R2 + CDN | $0 egress, ~10GB | ~₹0–80 |
| Cloudflare Pages (SPA) | free | ₹0 |
| Transcode compute | on-demand, seconds/video | ~₹0–50 |
| **Chat** — always-on SignalR service | can't scale to zero | ~₹0–200 |
| **Total** | | **~₹375–1,430/mo** |

**Free-tier connection ceiling (stated, not hidden):** 7+ services each holding a Postgres pool + a RabbitMQ connection will exhaust Neon-free / CloudAMQP-Little-Lemur connection caps **before real load**. A **connection pooler (PgBouncer / Neon pooler)** is mandatory, not optional; the single shared Postgres instance also means logical db-per-service but a **shared physical blast radius** — acceptable at demo scale, called out honestly.

`docs/COST.md` explains the full model: R2 kills egress fees (the real video cost driver); ephemeral transcode avoids an always-on encoder; the warm tier buys predictable playback latency. **Trade-off stated honestly:** the earlier ₹0–700 figure assumed blanket scale-to-zero, which the security hardening (cookie renewal, authz chain) made unrealistic — **₹375–1,430/mo is the defensible number** (revised at M5 when Payments moved to the warm tier for the transfer-retry sweep), and stating it beats an optimistic one a reviewer can puncture.

---

## 11. Milestones

1. **Aspire scaffold** — AppHost, ServiceDefaults, Contracts, Gateway, empty service shells, Postgres + RabbitMQ wired, dashboard up.
2. **Identity + 3 roles** — register/login/refresh/logout, JWT, Student/Educator/Admin roles, educator **self-register → Admin approval** workflow, protected routes through gateway.
3. **Catalog (educator-owned)** — courses/sections/lessons with `EducatorId` ownership, resource-scoped authoring, public browse/search/detail, preview gating; seed data.
4. **Frontend shell** — Vite + Tailwind + routing, homepage/hero, catalog, course page (public).
5. **Payments + Learning saga + Route split** — order **price snapshot** + verify → **Route split** → earnings ledger → **transactional-outbox** `PaymentVerified` → idempotent enrollment; **transfer state machine** + webhook reconciliation; refund → `Unenrolled`. (Impl per `docs/PAYMENT_AND_STREAM_HARDENED.md` §1.)
6. **Media + player** — hardened presigned upload (quarantine + `ffprobe`), **path-scoped signed-cookie** stream authz + Media `LessonPublished` projection, hls.js player, resume/progress, student dashboard. (Impl per `docs/PAYMENT_AND_STREAM_HARDENED.md` §2.)
7. **Transcode worker** — `VideoUploaded`→FFmpeg→HLS→R2→`VideoReady`; wire one real-HLS course.
8. **Educator + Admin dashboards** — Educator: own course CRUD, upload, my-students/enrollments, **earnings/payout status**; Admin: user management, **educator approval/suspension**, all enrollments/revenue, moderation.
9. **Chat (Phase 1)** — `Chat` service + SignalR; 1:1 DM (student↔student request/accept, student↔educator direct), block/mute/archive, enrollment read-model from events, text-only. *(Phase 2 groups + Phase 3 presence/receipts/media are follow-ups.)*
10. **Hardening + tests + deploy** — rate limiting, headers, service-to-service auth; auth/payment/**split**/access tests; deploy + COST.md/SECURITY.md/ARCHITECTURE.md.

---

## 12. Testing (meaningful subset)

- **Auth:** register/login happy path, wrong password, protected route without token, admin-only route as student.
- **Payment saga & split:** signature verify (valid + tampered); amount ≠ snapshot → 409; price edited after order → verify uses snapshot; split sums to amount; duplicate `PaymentVerified`/webhook → exactly one enrollment + one transfer; transfer failure → `Failed`, retried, Admin-alerted.
- **Refund:** refund webhook → enrollment removed, group membership removed, stream-authz cache invalidated.
- **Role & ownership:** educator cannot edit/delete another educator's course; unapproved educator cannot publish; student cannot reach educator/admin routes.
- **Access:** non-enrolled/non-preview → denied; preview streams anonymously; **enrolled + Catalog down → still authorized via Media projection**; unenrolled mid-session → next cookie renewal (≤60s) denied.

> The full case grid lives in `docs/PAYMENT_AND_STREAM_HARDENED.md` §3; this is the meaningful subset to automate.

---

## 12b. Future Extension — AI Tutor Chatbot (designed-for, not built yet)

An AI tutor fits the architecture as **one more service** behind the gateway — no rework of the existing mesh. It answers student questions grounded in the actual course/lesson content (RAG), respecting the same enrollment access rule as video.

**New service: `AI` (Assistant/Tutor) — single .NET stack (no Python/FastAPI)**
- Runs **inside the .NET Aspire mesh like every other service**, and uses the **official Anthropic .NET SDK** (`Anthropic` NuGet package) to call Claude. Streaming, tool use, and prompt caching are all first-class in the SDK, so nothing about the chatbot needs a second language.
- **RAG store:** lesson transcripts/notes chunked + embedded into **pgvector on the existing Postgres** (no new database — cost-aware).
- **Embeddings via a hosted API over HTTP** (e.g. Voyage AI — Anthropic's recommended partner — or Cohere), called from the .NET ingestion worker. Chosen over a self-hosted model specifically to keep the stack 100% .NET; the per-embed cost is negligible and paid once at ingestion, so per-question cost is just the Claude call.
- **Flow:** student asks → gateway routes to `AI` → service checks enrollment (sync call to `Learning`) → retrieves top-k relevant chunks *from courses the student can access* → calls Claude with those chunks as grounded context → **streams** the answer back (SSE through the gateway).

**Model choice & cost (evaluation-critical):**

| Model | ID | $/1M in | $/1M out | Role |
|---|---|---|---|---|
| Haiku 4.5 | `claude-haiku-4-5` | $1 | $5 | Default for high-volume lesson Q&A |
| Sonnet 5 | `claude-sonnet-5` | $3 ($2 intro→2026-08-31) | $15 ($10 intro) | Escalation for multi-step/reasoning |
| Opus 4.8 | `claude-opus-4-8` | $5 | $25 | Most capable; reserve for hardest queries |

- **Tiered routing** (Haiku default → escalate) keeps cost low; Opus 4.8 is the most capable if quality is prioritized over cost.
- **Prompt caching is the big lever:** cache the system prompt + retrieved course context (cache reads ≈ 0.1× input price). A class of students asking about the same lesson reuses the cached context → ~90% cheaper on the repeated prefix.
- **Streaming** is required for chat UX (token-by-token) and avoids request timeouts on long answers.
- **Tool use** grounds the model: expose retrieval + "look up my progress/enrollment" as tools so the tutor can pull the right lesson chunk and personalize, instead of hallucinating.

**Security (same trust boundary as the rest):**
- Anthropic API key lives **server-side only** in the `AI` service (env/secret) — never in the SPA.
- **Access-gated retrieval:** the tutor can only surface content from courses the student is enrolled in (or preview) — prevents using the chatbot to exfiltrate paid content.
- **Prompt-injection aware:** user input treated as untrusted; retrieved transcripts are the grounding context, not instructions.
- Rate-limited at the gateway (per-user) to cap abuse and spend.

**Cost note for submission:** the `AI` service sits in the **scale-to-zero tier** (§10 / `docs/COST.md` §3) — bursty and cold-start-tolerant, so it adds no warm-replica floor. With Haiku 4.5 + prompt caching + pgvector reusing the existing Postgres, incremental cost is roughly *pennies per active student per month* at demo scale — well inside the **~₹300–1,300/mo** defensible envelope (§10). No new infra beyond that one scale-to-zero service.

---

## 13. Confirmed Decisions

1. **Architecture:** full microservices — Identity, Catalog, Payments, Learning, Media, **Chat** + YARP Gateway + Transcode Worker, orchestrated by **.NET Aspire**.
2. **Messaging:** **MassTransit + RabbitMQ** (broker via docker locally / CloudAMQP in alpha).
3. **Database:** **local PostgreSQL** (db-per-service) → **Neon** at alpha; single Npgsql provider, connection strings via config.
4. **HLS scope:** one course real multi-quality HLS + rest YouTube-embedded.
5. **Refresh token:** HttpOnly+Secure+SameSite cookie.
6. **Roles:** three — **Student / Educator / Admin**; educators **self-register → Admin approval**; resource-scoped course ownership.
7. **Revenue:** **Razorpay Route** split at capture, configurable commission (default 50/50), earnings ledger + payout status.
8. **Chat:** own `Chat` service (SignalR + Redis); v1 text-only 1:1 DM + block/mute/archive; groups & presence phased later.
9. **AI tutor:** documented future extension (§12b) — single .NET stack, Anthropic .NET SDK, pgvector; **not built in the initial milestones**.
10. **Hardening contract:** payment saga uses **price snapshot + transactional outbox + transfer state machine**; stream access uses **path-scoped signed cookies + Media projection**; service auth is **per-service identity** (not a shared secret). `docs/SECURITY.md` and `docs/PAYMENT_AND_STREAM_HARDENED.md` are the binding specs. **Video DRM is out of scope** (accepted residual risk).
11. **Build target:** full plan, all **10 milestones** in order.

---

*Architecture approved. Hardened designs (`docs/SECURITY.md`, `docs/PAYMENT_AND_STREAM_HARDENED.md`) folded in. Ready to begin Milestone 1 (Aspire scaffold) on your go.*
