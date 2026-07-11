# Glossary (Nexora)

- **Aspire** — .NET Aspire; orchestrates the service mesh (discovery, dashboard, Postgres/RabbitMQ/Redis resources).
- **AppHost / ServiceDefaults / Contracts** — Aspire orchestrator project / shared health+OTel+resilience / shared event & message DTOs.
- **YARP** — reverse-proxy gateway; the only public entry point.
- **Route (Razorpay Route)** — split-payment/transfers; splits a sale into platform commission + educator transfer at capture.
- **Linked account** — educator's Razorpay Route account receiving transfers (test-mode KYC).
- **Snapshot (price)** — course price frozen into the order at creation; payment verified against it, not live price.
- **Transactional outbox** — event written in the same DB tx as the state change, published by a relay; closes the dual-write hole.
- **Transfer state machine** — Pending → Transferred/Failed for a Route payout; reconciled via webhooks.
- **Signed cookies (path-scoped)** — CDN auth for HLS scoped to `/{courseId}/{lessonId}/*`, TTL ≤60s, renewed while watching.
- **Projection / read-model** — a service's local copy of another's data, fed by events (e.g. Media's lesson→course, Chat's enrollments).
- **HLS** — HTTP Live Streaming; `master.m3u8` + segments; adaptive quality.
- **Preview lesson** — publicly streamable lesson (no enrollment); short-circuits the authz chain.
- **Enrollment / Unenrolled** — student↔course access record; `Unenrolled` (refund) revokes enrollment, chat group, stream cache.
- **Educator / Admin / Student** — the three roles (see project-context.md).
