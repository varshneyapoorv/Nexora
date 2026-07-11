namespace Nexora.Chat.Domain;

public enum ConversationType
{
    /// <summary>Two students with a shared course + an accepted connection request.</summary>
    StudentStudent = 0,
    /// <summary>An enrolled student ↔ the educator of a course they're in (no request).</summary>
    StudentEducator = 1,
    // GroupCohort = 2 — Phase 2, not built.
}

public enum ConnectionStatus
{
    Pending = 0,
    Accepted = 1,
    Rejected = 2,
}

/// <summary>A 1:1 conversation (Phase 1). CourseId is the context that qualifies it
/// (the shared course for S↔S, the educator's course for S↔E).</summary>
public class Conversation
{
    public Guid Id { get; set; }
    public ConversationType Type { get; set; }
    public Guid CourseId { get; set; }
    /// <summary>Normalized "min|max" of the two participant ids — a unique index on
    /// (Type, PairKey) stops a race from creating two threads for the same pair (review #17).</summary>
    public string PairKey { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public List<Participant> Participants { get; set; } = [];

    public static string MakePairKey(Guid a, Guid b) =>
        a.CompareTo(b) <= 0 ? $"{a}|{b}" : $"{b}|{a}";
}

public class Participant
{
    public Guid Id { get; set; }
    public Guid ConversationId { get; set; }
    public Guid UserId { get; set; }
}

public class Message
{
    public Guid Id { get; set; }
    public Guid ConversationId { get; set; }
    public Guid SenderId { get; set; }
    public string Body { get; set; } = "";
    public DateTimeOffset SentAt { get; set; }
}

/// <summary>Student↔student gate: a DM needs an accepted request (plan §9b).</summary>
public class ConnectionRequest
{
    public Guid Id { get; set; }
    public Guid FromUserId { get; set; }
    public Guid ToUserId { get; set; }
    public Guid CourseId { get; set; }         // the shared course that justifies the request
    public ConnectionStatus Status { get; set; } = ConnectionStatus.Pending;
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Per-user, per-direction flags (WhatsApp-style). Row = "UserId did X to OtherUserId".
/// Blocked stops messaging in BOTH directions and removes the pair from delivery (M3).</summary>
public class UserRelationship
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid OtherUserId { get; set; }
    public bool Blocked { get; set; }
    public bool Muted { get; set; }
    public bool Archived { get; set; }
}

/// <summary>The event-fed enrollment READ MODEL (security-critical, M2). One row per
/// (user, course); carries EducatorId so send-time authz is a pure local lookup.
/// `UpdatedAt` backs the staleness bound + periodic reconciliation vs Learning.</summary>
public class EnrollmentProjection
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid CourseId { get; set; }
    public Guid EducatorId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Per-user chat settings. DND = office-hours toggle (M5): when on, students
/// can't OPEN a new DM to this educator (existing threads keep working).</summary>
public class UserSettings
{
    public Guid UserId { get; set; }
    public bool DndEnabled { get; set; }
}
