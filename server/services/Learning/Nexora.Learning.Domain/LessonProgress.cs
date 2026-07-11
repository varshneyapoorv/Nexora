namespace Nexora.Learning.Domain;

/// <summary>Resume marker per user+lesson (plan §7/§9). The write path is the
/// platform's highest-volume write, so it's buffered in Redis (last-write-wins)
/// and flushed here periodically — a few seconds of durability loss on a crash
/// is accepted for an order-of-magnitude fewer DB writes (plan §9).</summary>
public class LessonProgress
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid CourseId { get; set; }
    public Guid LessonId { get; set; }
    public int PositionSec { get; set; }
    public bool Completed { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
