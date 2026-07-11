# Nexora LMS — Cost Model & Justification

> Companion to `plan.md` §10. The point of this doc is **honesty**: the number a reviewer
> can't puncture beats an optimistic one they can. We state the real drivers, the real
> ceilings, and where we deliberately trade durability/latency for cost.

---

## 1. TL;DR

| | Figure |
|---|---|
| **Defensible monthly estimate (demo scale)** | **~₹375–1,430 / mo** |
| Real cost driver avoided | **video egress** (killed by Cloudflare R2 $0-egress) |
| Second driver avoided | **always-on encoder** (killed by ephemeral transcode) |
| Why not ₹0–700? | Blanket scale-to-zero is unrealistic once the security hardening (≤60s cookie renewal + Gateway→Media→Learning authz chain) is in place — those paths need a warm replica. |

---

## 2. The three cost levers (why the bill is small at all)

1. **R2 zero-egress** — video is the only thing that moves real bytes. Traditional S3/CDN
   egress is *the* LMS cost killer; Cloudflare R2 charges **$0 egress**, so streaming
   10GB or 10TB costs the same on the egress line. This single choice is worth more than
   all the compute optimization combined.
2. **Ephemeral transcode** — FFmpeg worker spins up on `VideoUploaded`, transcodes in
   seconds-to-minutes, emits `VideoReady`, **then exits**. No idle encoder burning money
   24/7 (the classic mistake).
3. **Tiered compute** — only the video-playback critical path stays warm; everything
   bursty scales to zero (see §3).

---

## 3. Compute tiering (the honest replica policy)

Blanket scale-to-zero was **rejected**. Two reasons, both caused by the (correct) security design:

- The stream-authz path is **Gateway → Media → Learning** (+ Media's local projection).
  On cold replicas that stacks multiple cold starts into a **multi-second stall on "play
  video"** — unacceptable UX.
- Playback issues **path-scoped signed cookies with ≤60s TTL, renewed while watching**.
  That renewal is a steady request drumbeat — Media/Learning **never actually idle to
  zero** during any active session, so "scale to zero" for them is fiction anyway.

| Tier | Services | Policy | Rationale |
|---|---|---|---|
| **Warm (min-1 replica)** | Gateway, Media, Learning, Catalog, **Payments** | 1 always-on replica, autoscale up | Video-playback critical path; cold start = visible stall. **Payments moved here at M5:** its transfer-retry sweep is an in-process loop — money owed to educators must retry even when no requests arrive, which scale-to-zero can't guarantee (review finding, 2026-07-04) |
| **Scale-to-zero** | Identity, Transcode, (future) AI | pay-per-request | Bursty, cold-start-tolerant (a 1–2s stall on login is fine) |
| **Always-on** | Chat (+ Redis) | can't scale to zero | Persistent WebSocket connections |

---

## 4. Line-item estimate (demo scale)

| Line | Plan | ₹/mo | Notes |
|---|---|---|---|
| Compute — warm tier | Gateway/Media/Learning/Catalog/Payments, min-1 | ~375–750 | 5 small always-on replicas (Payments joined at M5 — retry sweep needs a live instance) |
| Compute — scale-to-zero tier | Identity/Transcode | ~0–100 | pay-per-request |
| PostgreSQL — Neon | free tier + pooler | 0 | one instance, many DBs; **pooler mandatory** (§5) |
| RabbitMQ — CloudAMQP | free "Little Lemur" | 0 | connection-capped (§5) |
| Redis | shared: progress buffer + Chat backplane | ~0–150 | one small instance serves both |
| Cloudflare R2 + CDN | ~10GB, $0 egress | ~0–80 | storage only; egress free |
| Cloudflare Pages (SPA) | free | 0 | static hosting |
| Transcode compute | on-demand, seconds/video | ~0–50 | ephemeral worker |
| Chat | always-on SignalR | ~0–200 | one small always-on service |
| **Total** | | **~₹375–1,430** | was ₹300–1,300 before Payments moved to warm (M5) |

---

## 5. Free-tier ceilings (stated, not hidden)

This is where "production-like" gets honest. At demo scale the free tiers hold; they will
**not** survive real load, and the plan says so:

- **Postgres connections** — 7+ services each with a connection pool against **Neon free**
  will exhaust its connection cap *before any real traffic*. A **connection pooler
  (PgBouncer / Neon's built-in pooler)** is **mandatory, not optional**. All services
  connect through the pooler, not directly.
- **Shared physical instance** — logical **db-per-service** (identity_db, catalog_db, …)
  on **one physical Postgres**. Clean boundary, but a **shared blast radius**: one runaway
  query can affect neighbours. Accepted at demo scale; production would split instances.
- **RabbitMQ (CloudAMQP Little Lemur)** — free tier caps connections/throughput. Fine for
  the low event volume here (payments, enrollments, video pipeline); would need a paid
  plan under load.
- **Progress writes** — the ~5s progress PUT is the highest-volume write. Buffering it in
  **Redis** (flush periodically to Postgres) is what keeps it *off* the connection-capped
  DB hot path — a cost/scale decision as much as a performance one. See `plan.md` §9.

---

## 6. Trade-offs we accept on purpose

| Trade-off | We accept | Because |
|---|---|---|
| Warm replicas cost more than ₹0 | ~₹300–600/mo floor | Predictable playback latency > a fictional zero |
| Progress durability | up to a few seconds of resume-marker loss on crash | It's a bookmark, not money; buys ~10× fewer DB writes |
| Shared Postgres blast radius | one instance for all DBs | Free tier; demo scale; clean logical separation |
| No video DRM | enrolled users can rip HLS | DRM out of scope (see `SECURITY.md` C3); signed cookies stop everything short of that |
| Microservice ops complexity | more moving parts than a monolith | Demonstrates system-design skill; cost kept low by the levers above |

---

## 7. Scaling-up path (what changes when this stops being a demo)

- Split Postgres into per-service instances (removes shared blast radius).
- Move RabbitMQ + Redis to paid tiers with real throughput/HA.
- Warm-tier autoscale tuned to concurrent-viewer count; Transcode stays ephemeral.
- Add DRM (Widevine/FairPlay) if content protection becomes a paid requirement.
- The R2 zero-egress advantage **scales for free** — the one line that doesn't grow with usage.

---

*The headline is ~₹375–1,430/mo at demo scale, dominated by the warm-compute floor, with
video egress — the real LMS cost killer — engineered to ₹0. That's the number we defend.*
