# System Architecture (pointer — do not duplicate plan.md)

The authoritative architecture is **`plan.md`** — this file is a stable map so agents know where to look. Do not restate plan.md here (avoids drift).

- **Overview + diagram:** plan.md §2
- **Services & ownership:** plan.md §3 (Gateway, Identity, Catalog, Payments, Learning, Media, Chat, TranscodeWorker; future AI §12b)
- **Inter-service comms (events vs sync, outbox, saga, stream authz):** plan.md §4
- **Architecture principles (restraint):** plan.md §4b
- **Solution structure:** plan.md §6
- **Data model per service:** plan.md §7
- **Security:** plan.md §8 + `docs/SECURITY.md`
- **Video pipeline & player, progress path:** plan.md §9
- **Chat service:** plan.md §9b
- **Cost model & compute tiering:** plan.md §10 + `docs/COST.md`
- **Payment saga & stream internals:** `docs/PAYMENT_AND_STREAM_HARDENED.md`

Event set on the bus: `PaymentVerified`, `EnrollmentCreated`, `Unenrolled`, `VideoUploaded`, `VideoReady`, `LessonPublished`, `MessageReceived` — all via transactional outbox.
