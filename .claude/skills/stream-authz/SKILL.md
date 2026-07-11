---
name: stream-authz
description: The binding design for M6 Media/stream authorization — path-scoped signed cookies, enrollment checks, projections, upload quarantine. Use when building or changing anything in Media, the player, uploads, or HLS delivery.
---

# Working on stream authorization (M6+)

**Binding spec:** `docs/PAYMENT_AND_STREAM_HARDENED.md` §2 — re-read before any change.

## Non-negotiables
1. **Path-scoped signed cookies**, TTL ≤60s, renewed while watching — NEVER a blanket signed URL (C2). Cookie policy authorizes only `/{courseId}/{lessonId}/*`.
2. Segments live in a **private** R2 bucket. No public MP4s (C1).
3. Authz chain: preview lesson? → short-circuit public (no Learning call). Else enrollment verified against Learning — never a client claim (Z5/Z6).
4. Media keeps a **local projection** `(lessonId → courseId, isPreview)` fed by `LessonPublished` (emission deferred from M3 — Catalog starts emitting when Media's consumer lands; delete the deferral note in m3.md when done). Fallback = sync Catalog call on projection miss.
5. Authz grant cache: key `(userId, lessonId)`, TTL ≤60s, **invalidated on `Unenrolled`** (§1.7 leg 3 — consumer to build in Media).
6. Uploads: presign constrained (content-type whitelist, max size, `raw/{educatorId}/…` owner prefix) → **quarantine** → ffprobe → only then `VideoUploaded` (C4).
7. Residual risk stays documented, not hidden: enrolled users can rip HLS without DRM (C3 — accepted).

## Test matrix (hardened §3, stream rows)
non-enrolled denied · preview anonymous OK (no Learning call) · Catalog down → projection still authorizes · unenrolled mid-session → denied ≤60s · wrong content-type/oversize presign rejected · non-video quarantined.

Cost coupling: Media/Learning are warm-tier BECAUSE of the ≤60s renewal drumbeat (COST.md §3) — don't lengthen TTLs to "optimize" without reopening that decision.
