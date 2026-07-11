---
name: payment-saga
description: Rules and file map for working safely on the Nexora payment/payout saga (Payments + Learning services, Razorpay Route). Use whenever touching checkout, verify, transfers, refunds, webhooks, or enrollment.
---

# Working on the payment saga

**Binding spec:** `docs/PAYMENT_AND_STREAM_HARDENED.md` §1 (P1–P7) — re-read before any change.

## File map
- Verify/checkout: `server/services/Payments/Nexora.Payments.Api/Controllers/PaymentsController.cs`
- Webhooks (refund + transfer reconcile): `.../Controllers/WebhookController.cs`
- Transfer state machine + retry sweep: `.../Services/TransferService.cs`
- Money math (integer paise): `server/services/Payments/Nexora.Payments.Domain/Money.cs`
- Enrollment consumer: `server/services/Learning/Nexora.Learning.Api/Consumers/PaymentVerifiedConsumer.cs`
- Tests: `server/tests/Nexora.Tests/Payments/` + `Learning/` (46-test suite; `OutboxTests` = broker-down proof)

## Invariants a change may NOT break (each has a regression test)
1. Verification compares captured amount **to the order snapshot** — never live price, never a client value (P1).
2. HMAC constant-time; webhook HMAC over the RAW body + event-id dedup committed atomically with the state change (P2/P4).
3. State change + event in ONE `SaveChangesAsync` (MassTransit bus outbox). Publish BEFORE SaveChanges — the outbox stages it.
4. Split legs always sum to the snapshot (integer paise, floor + remainder). Commission from server config only (P6).
5. Transfer failure can never block/unwind a verified payment — it parks the split (`Failed`, reason, retried ≤5×; stale `Pending` swept too).
6. Outbound transfers are **adopt-if-exists** (GET before create) — a lost response must not double-pay (P5).
7. One verified order per (user, course): 409 guard + partial unique index backstop.
8. Ledger `Settled` ONLY on confirmed transfer; refunds debit only settled credits; partial refunds never auto-revoke.
9. Learning consumer idempotent on OrderId AND (UserId, CourseId) — duplicates drop, never poison.

After ANY change here: run `checklists/security-review.md` (money section) + the full backend suite twice.
