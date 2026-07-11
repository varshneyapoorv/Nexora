namespace Nexora.Catalog.Domain;

public class Section
{
    public Guid Id { get; set; }
    public Guid CourseId { get; set; }
    public string Title { get; set; } = null!;
    public int Order { get; set; }

    public List<Lesson> Lessons { get; set; } = [];
}
