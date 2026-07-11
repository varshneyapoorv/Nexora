namespace Nexora.Payments.Domain;

public enum OrderStatus
{
    Created = 0,
    Verified = 1,
    Refunded = 2,
}

/// <summary>One purchase attempt. Everything needed to verify and enroll is
/// SNAPSHOTTED here at creation (hardened §1.3) — later Catalog edits change
/// nothing about this order. Amounts are stored in paise (integer money).</summary>
public class Order
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid CourseId { get; set; }
    public Guid EducatorId { get; set; }

    /// <summary>Price frozen at order creation, in paise. Verification compares
    /// the captured amount against THIS, never the live Catalog price (P1).</summary>
    public long AmountSnapshotPaise { get; set; }
    public string Currency { get; set; } = "INR";
    /// <summary>Commission fraction (0..1) frozen from server config at creation (P6).</summary>
    public decimal CommissionPct { get; set; }
    /// <summary>Course title snapshot — becomes Enrollment.CourseSnapshot in Learning.</summary>
    public string CourseTitle { get; set; } = "";

    public string RazorpayOrderId { get; set; } = "";
    public string? RazorpayPaymentId { get; set; }

    public OrderStatus Status { get; set; } = OrderStatus.Created;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? VerifiedAt { get; set; }

    public Split? Split { get; set; }
}

public enum TransferStatus
{
    Pending = 0,
    Transferred = 1,
    Failed = 2,
    Reversed = 3, // refund after transfer
}

/// <summary>The money split for one verified order. Transfer (payout) has its
/// OWN state machine (hardened §1.5) — capturing the student's payment and
/// paying the educator are separate, independently-retryable outcomes.</summary>
public class Split
{
    public Guid Id { get; set; }
    public Guid OrderId { get; set; }
    public long PlatformCommissionPaise { get; set; }
    public long EducatorSharePaise { get; set; }
    public string? RouteTransferId { get; set; }
    public TransferStatus TransferStatus { get; set; } = TransferStatus.Pending;
    /// <summary>Why the last transfer attempt failed (KYC lapsed, no linked account…) — surfaced to Admin.</summary>
    public string? FailureReason { get; set; }
    public int TransferAttempts { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SettledAt { get; set; }
}

public enum LedgerType
{
    Credit = 0,
    Debit = 1,
}

public enum LedgerState
{
    Pending = 0,
    Settled = 1,
    Reversed = 2,
}

/// <summary>Educator earnings ledger. A Credit is Pending until the Route
/// transfer is confirmed by webhook (§1.5) — the platform never reports an
/// educator as paid before Settled. Refund appends a Debit (§1.7).</summary>
public class LedgerEntry
{
    public Guid Id { get; set; }
    public Guid EducatorId { get; set; }
    public Guid OrderId { get; set; }
    public long AmountPaise { get; set; }
    public LedgerType Type { get; set; }
    public LedgerState State { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Processed Razorpay webhook event ids — dedup table (P4). At-least-once
/// delivery means the same event id can arrive twice; the unique index makes the
/// second insert fail and the handler drop it.</summary>
public class WebhookEvent
{
    public Guid Id { get; set; }
    public string EventId { get; set; } = "";
    public string EventType { get; set; } = "";
    public DateTimeOffset ProcessedAt { get; set; }
}
