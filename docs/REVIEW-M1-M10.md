# Nexora LMS — Consolidated Review Findings (M1–M10)

> Full security / correctness / scalability review of the built codebase, milestones 1–10.
> Sources: direct audit of M1–M7 (payments saga, identity/auth, catalog, stream-authz, transcode)
> + parallel agent sweeps of M8 (dashboards), M9 (Chat), M10 (hardening + fix-verification)
> + test-suite runs. Date: 2026-07-07.
>
> **How to read this:** every item has a **location (file:line)**, a **concrete failure
> scenario** (the inputs/state that make it bite), and a **fix**. Work top-down — the
> ordering is by real-world impact. Check the box when done.
>
> **Scope note — no CRITICAL or HIGH *exploitable* auth/money/access hole was found.**
> The security core is strong and defended in depth. Everything below is either an
> operational-robustness gap, a defense-in-depth asymmetry, a doc/impl drift, or a
> product decision to make explicit. The two items that contradict a claimed `✅` in the
> docs (#2 CDN cookie, #10 flaky money test) matter most for honesty of the submission.

> **✅ RESOLUTION (2026-07-07): all 20 findings addressed.** Backend 90/90 (was
> 88; +suspended-checkout, +rejection-retry tests) stable ×3 — the flaky #10 is fixed
> (now waits on the committed outcome, not a stream snapshot); client 12/12. Fixes are
> code where a control was missing (#1 retry classification, #3 ffprobe semaphore, #5/#6
> connection anti-spam+rejection, #7 suspend blocks checkout, #8/#19 edge policies, #9
> quarantine delete, #4/#16/#17/#18 Chat robustness, #13 SQL aggregation, #12 paging, #20
> ILIKE, #15 reconciler log), and honest doc where the gap was operational (#2 CDN leg →
> origin-proxied + C2 re-marked, #11/#14 documented as explicit accepted behavior). #20's
> ToPaise was already fixed pre-review. See m10.md + decisions-log for the mapping.

---

## Test status (measured, not claimed)

- **Backend: 88 tests, FLAKY.** `Duplicate_PaymentVerified_creates_exactly_one_enrollment`
  failed in 2 of 4 full-suite runs (`Expected: 2, Actual: 0`), passes in isolation and on
  warm re-runs. See finding **#10**.
- **Client: 12/12 green** (verified directly — an agent's red result was environmental on its side).

---

## 🔴 Priority 1 — fix before "done"

### [x] 1. Transient transcode failures are treated as permanent (data-loss-shaped)
- **Where:** `server/workers/Nexora.TranscodeWorker/Consumers/VideoUploadedConsumer.cs:49-53`;
  no retry policy in `server/workers/Nexora.TranscodeWorker/Program.cs:23-37`.
- **Defect:** `catch (Exception ex) when (ex is not OperationCanceledException)` catches
  **everything** — including `AmazonS3Exception` from `storage.DownloadAsync` (line 37) and
  `UploadDirectoryAsync` (line 44) — then publishes `VideoTranscodeFailed` and ACKs. No
  `UseMessageRetry`/redelivery upstream.
- **Failure scenario:** a 30-second MinIO/R2 blip during download → asset permanently
  `TranscodeFailed` (`MediaConsumers.cs:107-124`) → educator must re-upload a multi-GB file.
- **Fix:** let **infrastructure** faults (S3 download/upload, timeouts) **throw** so
  MassTransit retries with backoff; publish `VideoTranscodeFailed` **only** for
  **deterministic input** failures (ffmpeg/ffprobe non-zero exit, watchdog kill, ffmpeg
  missing — which already throw from `Transcoder.cs:95-131`). Add `cfg.UseMessageRetry(r => r.Exponential(...))`.
  ~10 lines.

### [x] 2. CDN edge signed-cookie validation is not operationalized (contradicts SECURITY.md C1/C2 ✅)
- **Where:** `docs/DEPLOY.md:40` ("CDN evaluates the path-scoped signed cookie") + secrets
  table `docs/DEPLOY.md:62` provisions `Stream:CookieSecret` **only to Media**.
- **Defect:** Cloudflare R2+CDN has **no native signed-cookie evaluation** (that is a
  CloudFront feature). On Cloudflare this requires a **Worker** that verifies the HMAC
  (`courseId|lessonId|assetId|exp`) at the edge — and the edge currently has no key to
  verify with. Also unspecified: how a cookie the API origin sets with a `/api/media/hls/...`
  Path reaches the CDN hostname.
- **Failure scenario:** at deploy, either segments are served with no edge validation
  (private bucket effectively public behind the CDN — C1 broken), or playback fails and
  someone "fixes" it by loosening the bucket.
- **Fix (choose one):** (a) add a DEPLOY.md section specifying the Cloudflare Worker —
  verify HMAC + path prefix + exp, secret from CF secret store; **or** (b) state that at
  launch HLS stays **proxied through Media/gateway** (dev path, which *is* correctly gated)
  and re-mark C2's CDN leg `🟡` in SECURITY.md. Do not leave it as a bare ✅.

### [x] 3. ffprobe spools the entire upload through Media's local disk (authenticated self-DoS)
- **Where:** `server/services/Media/Nexora.Media.Api/Validation/MediaValidator.cs:24-28`
  (`content.CopyToAsync(temp)`); `server/services/Media/Nexora.Media.Api/Controllers/UploadsController.cs:121-125`.
- **Defect:** the whole quarantine object (up to the 5 GB cap) is copied to Media's temp
  per `/complete`; nothing serializes concurrent calls.
- **Failure scenario:** an educator scripts `complete` on several 5 GB assets concurrently
  → exhausts the ephemeral disk/network of Media, a **warm-tier** service that serves all
  HLS. Partial mitigations already present: size cap checked before read
  (`UploadsController.cs:110`), temp deleted in `finally`, Educator-role-only.
- **Fix:** probe without a full spool — point ffprobe at a **presigned GET URL** (ffprobe
  reads `http(s)://` natively), **or** stream only a bounded prefix (moov/faststart headers
  are near the start), **and/or** cap concurrent validations with a `SemaphoreSlim`.

---

## 🟡 Priority 2 — medium

### [x] 4. Chat: reconnect silently undoes block/unenroll SignalR group eviction
- **Where:** `server/services/Chat/Nexora.Chat.Api/Realtime/ChatHub.cs:30-33`
  (`OnConnectedAsync` auto-joins every participant group, no block/enrollment filter).
- **Defect:** `RelationshipsController.EvictFromSharedGroupsAsync` (`:59-73`) and the
  `UnenrolledChatConsumer` (`EnrollmentConsumers.cs:61-67`) remove a user's live connections
  from a group; the user refreshes → `OnConnectedAsync` re-adds them.
- **Failure scenario:** **masked today** (the send gate is symmetric — `ChatAuthorizer.cs:29-41`
  fails for both parties of a 1:1, so no message reaches the group), but a **client action
  (reconnect) reverses a server-side security control**, and it becomes a real message leak
  the day Phase-2 groups or any asymmetric rule lands.
- **Fix:** filter the auto-join in `OnConnectedAsync` through `ChatAuthorizer` — skip
  conversations where the type rule fails or a block exists. Runs once per connect, cheap.

### [x] 5. Chat: connection-request creation has no rate limit or pending cap
- **Where:** `server/services/Chat/Nexora.Chat.Api/Controllers/ConnectionsController.cs:26-54`;
  pending list unpaginated at `:62-66`. Also `RelationshipsController.Set:26-49` creates
  relationship rows for arbitrary Guids with no existence check.
- **Defect:** the M4 rate limiter lives inside `MessageService` and gates **message sends
  only**.
- **Failure scenario:** an attacker enrolled in one popular course loops
  `POST /api/chat/connections` over classmates' userIds → unbounded `ConnectionRequest`
  rows + a flooded pending queue for every victim.
- **Fix:** reuse `SendRateLimiter` (or a second bucket) on request creation; cap open
  pending requests per sender.

### [x] 6. Chat: a single rejection deadlocks a pair forever; stale-request reuse ignores Status/CourseId
- **Where:** `server/services/Chat/Nexora.Chat.Api/Controllers/ConnectionsController.cs:42-44`
  (reuse lookup filters neither `Status` nor `CourseId`); `Accept` 409s on non-Pending at `:76`.
- **Defect + scenario:** B rejects A (row → `Rejected`); A (or B — lookup is bidirectional)
  retries → the `Rejected` row is returned as-is, no new request created, `Accept` 409s.
  Pair deadlocked permanently. Also a request for course X reused for course Y carries the
  wrong `CourseId` into the conversation.
- **Fix:** exclude `Rejected` rows from reuse (delete/supersede them); match on course where
  it matters. (A rejected-request-retry test would have caught this.)

### [x] 7. Suspending an educator does not stop monetization
- **Where:** `server/services/Identity/Nexora.Identity.Api/Controllers/AdminEducatorsController.cs:54-67`.
- **Defect:** suspend sets `Suspended` and correctly revokes refresh families
  (`RefreshTokenService.cs:124-127`) and blocks *new* publishes — but already-published
  courses stay published, `PaymentsController` checkout never consults approval status, and
  the transfer machine keeps paying the suspended educator's Route account on each new sale.
- **Failure scenario:** admin suspends an educator for fraud → course stays public and
  purchasable, fraudster keeps receiving payouts. The documented ≤15-min stale-claim bound
  covers publish-gating only, not this.
- **Fix:** on suspend, unpublish the educator's courses **or** block checkout for suspended
  educators; **or** write this into SECURITY.md as an explicit accepted risk. Currently it's
  neither.

### [x] 8. `/api/payments/admin/*` is not admin-gated at the gateway (Z4 defense-in-depth gap)
- **Where:** `server/gateway/Nexora.Gateway/appsettings.json:42-47` routes all
  `/api/payments/*` with only `"AuthorizationPolicy": "authenticated"`.
- **Defect:** SECURITY.md Z4 ("role policies at gateway **and** re-checked in-service", ✅)
  gets its edge half only for identity-admin (`:12-18`). In-service enforcement holds
  (`AdminRevenueController.cs:21-22` `[Authorize(Roles="Admin")]`), so a student gets 403
  **today** — but a future refactor dropping that one attribute exposes platform-wide
  GMV/payout data to any logged-in user with no second gate.
- **Fix:** add a `payments-admin` route (match `/api/payments/admin/{**}`) with the `admin`
  policy, Order 0. ~5 lines. (Flagged independently by two reviewers.)

### [x] 9. Quarantine raw uploads are never deleted
- **Where:** `server/services/Media/Nexora.Media.Api/Consumers/MediaConsumers.cs:85-124`
  (status flip only); `server/workers/Nexora.TranscodeWorker/Consumers/VideoUploadedConsumer.cs:54-57`
  (local temp only); neither storage seam has a delete
  (`Media/Storage/ObjectStorage.cs:24-36`, `workers/Storage/WorkerStorage.cs:23-30`). Only
  trace is `.claude/checklists/release.md:13`.
- **Defect:** raw sources (up to 5 GB each) accumulate forever on success **and** rejection;
  dev MinIO has no lifecycle rule at all; DEPLOY.md itself never states the rule.
- **Failure scenario:** unbounded R2/MinIO storage growth (undermines the COST.md story);
  unvetted/rejected uploads retained indefinitely.
- **Fix:** delete the quarantine object after `VideoReady`/`Rejected` (add a delete to the
  storage seam), **or** an R2 bucket **lifecycle rule** (24–48h expiry) documented in
  DEPLOY.md, not only the checklist. Lifecycle rule is the cheaper, more robust option.

### [x] 10. Flaky duplicate-payment test
- **Where:** `server/tests/Nexora.Tests/Learning/LearningTests.cs:90`
  (`Duplicate_PaymentVerified_creates_exactly_one_enrollment`).
- **Defect:** fails on cold full-suite runs (MassTransit test-harness `Consumed` returns 0
  within the timeout), passes in isolation / warm. Violates testing-strategy.md
  ("deterministic tests").
- **Failure scenario:** a flaky test on the **duplicate-payment** path trains engineers to
  re-run past red — exactly the wrong test to habituate ignoring.
- **Fix:** await consumption explicitly before asserting counts (raise/await the harness
  `Consumed` expectation) rather than a fixed timeout.

---

## 🟢 Priority 3 — low / backlog

### [x] 11. Chat read paths not gated by type-rule or blocks
- `server/services/Chat/Nexora.Chat.Api/Controllers/ConversationsController.cs:68-69` — history
  + list check participant membership only; a refunded/unenrolled or blocked user can still
  read the full back-catalog and the other user's id/last-message (`:50-56`). Binding spec
  gates **sends** only. **Decide explicitly:** WhatsApp-style (reads persist) vs. gate reads too.

### [x] 12. Unpaginated list endpoints (api-design-rules.md violation)
- `ConversationsController.cs:38-58` — `GET /conversations` loads **all** of a user's
  conversations + a 2N+2 round-trip (last-message + relationship per thread).
- `AdminUsersController.cs:44` and `AdminEducatorsController.cs:34` — hard `.Take(200)`, no
  paging/total; user #201 silently invisible.
- **Fix:** cursor/page+size with a capped page size. (Message history is correctly clamped 1–100.)

### [x] 13. Admin revenue aggregates in memory over an unbounded set
- `AdminRevenueController.cs:29-38` pulls **every** verified order into the API process and
  sums client-side (full materialization at 100k+ orders). Paise math itself is correct.
- **Fix:** `SumAsync` in SQL. (Same pattern in `EducatorEarningsController.cs:39-50` but
  per-educator-bounded — acceptable.)

### [x] 14. Progress endpoint accepts arbitrary LessonId (unbounded row growth)
- `Learning .../ProgressController.cs:33-48` verifies enrollment (Z6 ✓) but never verifies
  the `LessonId` exists/belongs to the course; each fresh GUID becomes a row at flush
  (`ProgressFlushService.cs:50-61`); no rate limit on the learning route.
- **Fix:** validate lesson membership; consider a per-user rate limit. Authenticated+enrolled
  attacker, resource-abuse only.

### [x] 15. Chat reconciler delete-backstop disables silently at the 10k cap
- `EnrollmentReconciler.cs:90,96-103` — when `snapshot.Count >= 10000` (Learning truncates at
  10k, `InternalEnrollmentsController.cs:32`) deletes are skipped (correct for safety) but
  **nothing logs it**; M2 self-correction degrades to events-only with no operator signal.
  Also `ToListAsync()` (`:87`) loads the whole projection each sweep.
- **Fix:** `LogWarning` when `deletesTrustworthy` is false (cap or empty-snapshot).

### [x] 16. Legacy `EducatorId == Guid.Empty` projection rows open a broken S↔E thread
- `ConversationService.cs:24-27` — a pre-M10 zero-educator row yields `educatorId = Guid.Empty`;
  self-chat/block checks pass and `StudentEducatorRuleAsync` matches the zero educator
  (`ChatAuthorizer.cs:46-48`) → messages flow into a thread no educator sees. Mitigated by
  the tracked pre-deploy EducatorId backfill.
- **Fix:** guard `enrollment.EducatorId == Guid.Empty → 409/"try later"`; confirm the backfill
  runs before deploy.

### [x] 17. Duplicate-conversation race
- `ConversationService.cs:29-37,44-45` — find-then-create with no DB uniqueness on the
  participant pair; two concurrent opens (or a double-accept race, `ConnectionsController.cs:76-80`)
  create two threads. Cosmetic split-history, not security.
- **Fix:** unique index on the normalized participant pair; handle the insert race.

### [x] 18. Chat: unblock/unenroll eviction asymmetries
- `RelationshipsController.cs:51-52` — `unblock` never re-adds live connections to shared
  groups, so both parties silently miss real-time pushes until reconnect (mirror of #4).

### [x] 19. gateway `chat-hub` route has no rate-limiter policy
- `server/gateway/Nexora.Gateway/appsettings.json:64-68` — anonymous `/hubs/chat/negotiate`
  spam reaches Chat unthrottled; per-user `SendRateLimiter` only applies post-auth. (Edge
  `authenticated` policy is correctly absent — it would break the `?access_token` WS handshake.)
- **Fix:** per-IP limiter on the hub route.

### [x] 20. Money rounding + misc correctness nits
- `Payments/.../Money.cs:8` — `ToPaise` cast-truncates while `Split` uses `Math.Floor`; both
  floor so they agree, but a price with >2 decimals truncates silently. Guard price precision
  at the Catalog boundary or `Math.Round`.
- `AdminUsersController.cs:31` — `Email.Contains(term)` is case-sensitive on Postgres; use
  `ILIKE`/`ToLower` (injection-safe already).
- `Transcoder.cs:78` — master-playlist `RESOLUTION` assumes 16:9; cosmetic, players adapt on
  bandwidth.

---

## Accepted residuals — verified consistent with the docs (NOT action items)

- **No video DRM** (SECURITY.md C3) — enrolled users can rip HLS; signed cookies stop
  everything short of that.
- **Chat multi-instance eviction gap** (SECURITY.md M3) — `ConnectionTracker` is per-instance;
  block/unenroll eviction + `IsOnline` are single-instance-correct, honestly scoped in the doc.
- **Per-service identity is a shared token stopgap** (SECURITY.md S2 `🟡`) — real mTLS/service
  JWT deferred to platform, labeled honestly (fail-closed, constant-time compare today).
- **Free-tier ceilings / shared Postgres blast radius / progress-marker durability** — all
  stated in COST.md as deliberate demo-scale trade-offs.
- **Snapshot truncation at 10k** (reconciler) — documented with delete-safety in place;
  release-checklist item.

---

## Suggested fix order

1. **#1** transcode retry classification (data-loss shaped, ~10 lines)
2. **#2** CDN cookie Worker — spec it or descope + re-mark C2 (deploy blocker + doc honesty)
3. **#3** ffprobe bounded probe + semaphore (warm-tier DoS)
4. **#10** stabilize the flaky money test (doc claims green)
5. **#8** payments-admin edge policy (~5 lines) + **#4/#5/#6** Chat trio
6. **#7** suspension-monetization decision (fix or document)
7. **#9** quarantine lifecycle; then the Priority-3 backlog

*None require redesign — all are contained changes. The architecture and security core are sound.*
