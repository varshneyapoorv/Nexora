# Hardened Design — Payment Saga & Stream Authorization

> Companion to `plan.md` §4, §8, §9. Addresses the failure modes and trust gaps
> surfaced in architecture review. Two flows: **§1 Payment → Enrollment → Payout**
> and **§2 Stream authorization + content protection**.

---

## 1. Payment → Enrollment → Payout Saga (hardened)

### 1.1 Principles

- **Money and access are decoupled by an event**, so a failure on one side never silently
  corrupts the other.
- **Idempotent everywhere** — every step is safe to run twice (at-least-once delivery).
- **Price is snapshotted at order creation** — the amount the user pays is fixed then,
  immune to later Catalog edits.
- **Transfer (payout) has its own state machine** — capturing the payment and paying the
  educator are separate, independently-retryable outcomes.

### 1.2 Flow

```
 STUDENT                 PAYMENTS (svc)              RAZORPAY            LEARNING (svc)
   │  POST /checkout        │                           │                   │
   │───────────────────────►│  read live price          │                   │
   │                        │  SNAPSHOT price → Order    │                   │
   │                        │  create Razorpay order─────►│                   │
   │◄──────order id + amt───│                           │                   │
   │  pay (Razorpay JS)─────┼──────────────────────────►│                   │
   │◄───────────────────────┼──────signature/callback───│                   │
   │  POST /verify {ids,sig} │                          │                   │
   │───────────────────────►│  VERIFY HMAC (server)     │                   │
   │                        │  amount == Order.snapshot? │                   │
   │                        │  ── split (server calc) ──►│  Route transfer   │
   │                        │  ledger: Credit (Pending)  │                   │
   │                        │  publish PaymentVerified ──┼──────────────────►│ consume (idempotent on orderId)
   │                        │                            │                   │ amount == snapshot? create Enrollment
   │                        │                            │                   │ publish EnrollmentCreated
   │◄──────200 enrolled─────│                           │                   │
```

### 1.3 Order creation (price snapshot)

```csharp
// Payments — POST /checkout
var course = await catalog.GetCourseAsync(req.CourseId);      // live read, ONCE
var order  = new Order {
    UserId          = caller.Sub,
    CourseId        = course.Id,
    EducatorId      = course.EducatorId,
    AmountSnapshot  = course.Price,        // <-- frozen here; verify against THIS
    CommissionPct   = _config.PlatformCommissionPct,  // server config, not client
    Status          = OrderStatus.Created,
    CreatedAt       = now
};
// create Razorpay order for AmountSnapshot, persist, return { razorpayOrderId, amount }
```

### 1.4 Verify + split (server-side, atomic-ish)

```csharp
// Payments — POST /verify
if (!VerifyHmac(razorpayOrderId, razorpayPaymentId, signature, secret))
    return Unauthorized();                                // P2

var order = await _db.Orders.SingleAsync(o => o.RazorpayOrderId == razorpayOrderId);
if (order.Status == OrderStatus.Verified)                // idempotent replay of /verify
    return Ok(order);                                     // already done, no double work

if (capturedAmount != order.AmountSnapshot)              // P1 — tamper / price drift
    return Conflict("amount mismatch");

// server-side split — never trust client for commission
var educatorShare      = order.AmountSnapshot * (1 - order.CommissionPct);
var platformCommission = order.AmountSnapshot - educatorShare;
Debug.Assert(platformCommission + educatorShare == order.AmountSnapshot);  // P6

using var tx = await _db.BeginTransactionAsync();
order.Status = OrderStatus.Verified;
_db.Splits.Add(new Split {
    OrderId = order.Id, PlatformCommission = platformCommission,
    EducatorShare = educatorShare, TransferStatus = TransferStatus.Pending  // P5
});
_db.Ledger.Add(new LedgerEntry {
    EducatorId = order.EducatorId, PaymentId = order.Id,
    Amount = educatorShare, Type = LedgerType.Credit, State = LedgerState.Pending
});
// Outbox pattern: enqueue PaymentVerified in the SAME transaction as the state change
_db.Outbox.Add(PaymentVerified(order));                  // published after commit by relay
await tx.CommitAsync();
```

> **Transactional outbox** is the key correctness lever: the `PaymentVerified` event is
> written in the *same DB transaction* as the order state change, then a relay publishes it.
> This removes the "committed the payment but the broker was down" dual-write hole.

### 1.5 Route transfer state machine (P5 — the money-owed hole)

```
        create split
            │
            ▼
      ┌───────────┐   Route transfer ok    ┌──────────────┐
      │  Pending  │───────────────────────►│  Transferred │  ledger: Credit → Settled
      └─────┬─────┘                        └──────────────┘
            │ transfer error / KYC lapsed
            ▼
      ┌───────────┐   retry (backoff, N×)   reconcile job (vs. Razorpay) + ALERT
      │  Failed   │───────────────────────► if still failing → hold funds, flag educator
      └───────────┘
```

- Transfer status is **reconciled from Razorpay webhooks** (`transfer.processed`,
  `transfer.failed`) — signature-verified and **deduped on event id** (P4).
- The platform never reports an educator as "paid" until the ledger entry is `Settled`.
- A dashboard surfaces `Pending`/`Failed` transfers to Admin.

### 1.6 Enrollment consumer (idempotent)

```csharp
// Learning — consumes PaymentVerified
public async Task Consume(PaymentVerified e) {
    // unique index on (OrderId) makes this safe under duplicate delivery — P3
    var exists = await _db.Enrollments.AnyAsync(x => x.OrderId == e.OrderId);
    if (exists) return;                                  // already enrolled, ack & drop

    if (e.Amount != await SnapshotPriceFor(e.OrderId))   // defence in depth
        { _log.Warn("amount drift"); return; }

    _db.Enrollments.Add(new Enrollment {
        UserId = e.UserId, CourseId = e.CourseId, OrderId = e.OrderId,
        CourseSnapshot = e.CourseSnapshot, CreatedAt = now
    });
    _db.Outbox.Add(new EnrollmentCreated(e.UserId, e.CourseId));  // Chat/read-models
    await _db.SaveChangesAsync();
}
```

> **Implementation note (M5, 2026-07-04):** the "amount == snapshot" re-check shown
> above is NOT implemented in the consumer — Learning has no independent snapshot
> source to compare against (the event's amount IS the snapshot, already verified
> against the captured amount in Payments before publication). The consumer instead
> hardens the other §1.6 property: idempotency on OrderId **and** on (UserId, CourseId)
> (a double-buy duplicate is dropped, never a poison message).

### 1.7 Refund → revoke (P7)

```
Razorpay refund webhook (verified, deduped)
  → Payments: ledger Debit, split reversed
  → publish Unenrolled{userId, courseId}
     → Learning removes enrollment
     → Chat removes user from course group + updates read-model
     → Media invalidates stream-authz cache for (user, course)
```

---

## 2. Stream Authorization & Content Protection (hardened)

### 2.1 The problem with the original design

The plan issues "a short-TTL signed HLS URL." A single signed URL to a master playlist is
still a **shareable, scriptable download** for the length of the TTL. HLS is hundreds of
small segment requests — if the signature is a blanket/wildcard one, `yt-dlp` pulls the
whole asset. We fix this with **path-scoped signed cookies** (or per-segment signatures)
and we **honestly document** the residual (an enrolled user can always rip — that needs DRM).

### 2.2 Authorization flow (resilient + cache-correct)

```
 CLIENT                 MEDIA (svc)                 CATALOG        LEARNING
   │  GET /stream/lesson/{id}  │                       │              │
   │──────────────────────────►│  cache hit? ──────────┼──────────────┼─► return grant
   │                           │  (key: user+lesson, TTL ≤60s)        │
   │                           │  miss ▼                               │
   │                           │  lesson→(courseId,isPreview) ─────────► (or local projection)
   │                           │  isPreview? ──► YES: short-circuit, no Learning call
   │                           │            └──► NO: enrolled(user,course)? ──────────► yes/no
   │                           │  issue SIGNED COOKIES scoped to /hls/{courseId}/{lesson}/*
   │◄────────signed cookies────│  (Set-Cookie: CloudFront/Cloudflare policy, TTL ≤60s)
   │  GET master.m3u8 + segs ──┼──────────────────────► CDN validates cookie policy per request
```

### 2.3 Key hardening points

1. **Path-scoped signed cookies, not a blanket URL** (C2)
   - Cookie policy authorizes only `/{courseId}/{lessonId}/*` on the private R2/CDN origin.
   - TTL ≤ 60s, **renewed** by the player via a lightweight re-auth ping while watching.
   - Where the CDN supports it, bind the policy to session/IP to blunt link-sharing.

2. **Media survives Catalog downtime** (scalability + availability)
   - Media keeps a **local projection of `(lessonId → courseId, isPreview)`** fed by a
     `LessonPublished` event, so already-enrolled playback doesn't hard-depend on a live
     Catalog call. Falls back to sync call only on projection miss.

3. **Cache is short and invalidated, never an authz backdoor** (S7)
   - Authz grant cached on `(userId, lessonId)`, TTL ≤ 60s.
   - **Invalidated immediately** on `Unenrolled`/refund events (§1.7).
   - Preview lessons cached publicly (no per-user key).

4. **Previews short-circuit** — `isPreview == true` never calls Learning (public content).

### 2.4 Presigned upload hardening (C4)

```csharp
// Media — presign for educator upload
var policy = new PresignPolicy {
    Key            = $"raw/{educatorId}/{Guid.NewGuid()}",   // key prefix bound to owner
    ContentType    = AllowedVideoTypes,                       // whitelist only
    MaxBytes       = 5_000_000_000,                           // hard size cap
    Expiry         = TimeSpan.FromMinutes(15)
};
// upload lands in a QUARANTINE bucket → ffprobe validation → only then VideoUploaded
```

- Raw upload lands in a **quarantine** prefix; a validation step (`ffprobe`) confirms it's a
  real media file of allowed codec/duration before `VideoUploaded` is emitted.
- Ownership prefix (`raw/{educatorId}/…`) means one educator can't overwrite another's asset.

### 2.5 Residual risk (must be stated) (C3)

> **Without DRM (Widevine/FairPlay), a legitimately-enrolled user can download the HLS
> segments and reconstruct the video.** Signed short-TTL cookies stop hotlinking, casual
> sharing, and non-enrolled access — they do **not** stop a determined enrolled ripper.
> DRM is explicitly out of scope for this build; this is an accepted, documented risk.

---

## 3. Test Matrix (extends `plan.md` §12)

| Area | Case | Expected |
|---|---|---|
| Payment | Tampered signature | 401, no enrollment |
| Payment | Amount ≠ snapshot | 409, no enrollment |
| Payment | Price edited after order created | verify uses snapshot, not new price |
| Payment | Duplicate `PaymentVerified` | exactly one enrollment, one transfer |
| Payment | Duplicate webhook (same event id) | processed once (idempotency table) |
| Payout | Route transfer fails | split=Failed, ledger=Pending, retried, Admin alerted |
| Refund | Refund webhook | enrollment removed, group membership removed, cache invalidated |
| Stream | Non-enrolled, non-preview | denied |
| Stream | Preview lesson, anonymous | allowed, no Learning call |
| Stream | Enrolled, Catalog down | playback still authorized via local projection |
| Stream | Unenrolled mid-session | next cookie renewal denied (≤60s) |
| Upload | Wrong content-type / oversize | presign rejected / upload blocked |
| Upload | Non-video file | quarantine validation fails, no `VideoUploaded` |
