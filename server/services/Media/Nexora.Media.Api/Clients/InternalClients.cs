using System.Net;
using Nexora.Contracts;

namespace Nexora.Media.Api.Clients;

/// <summary>Sync internal reads; X-Internal-Token attached in Program (S2 stopgap).</summary>
public class LearningClient(HttpClient http)
{
    /// <summary>The Z6 source of truth. Only called for non-preview lessons on a cache miss.</summary>
    public virtual async Task<bool> IsEnrolledAsync(Guid userId, Guid courseId, CancellationToken ct)
    {
        var res = await http.GetAsync($"internal/enrollments/{userId}/{courseId}", ct);
        res.EnsureSuccessStatusCode();
        var status = await res.Content.ReadFromJsonAsync<EnrollmentStatusInfo>(ct);
        return status?.Enrolled ?? false;
    }
}

public class CatalogStreamClient(HttpClient http)
{
    /// <summary>Projection-miss fallback ONLY (hardened §2.2) — the projection is primary.</summary>
    public virtual async Task<LessonStreamFacts?> GetStreamFactsAsync(Guid lessonId, CancellationToken ct)
    {
        var res = await http.GetAsync($"internal/courses/lessons/{lessonId}/stream-facts", ct);
        if (res.StatusCode == HttpStatusCode.NotFound) return null;
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadFromJsonAsync<LessonStreamFacts>(ct);
    }
}
