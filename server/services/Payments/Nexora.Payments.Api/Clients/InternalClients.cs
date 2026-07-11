using System.Net;
using Nexora.Contracts;

namespace Nexora.Payments.Api.Clients;

/// <summary>Sync internal reads (plan §4: sync HTTP for reads, events for writes).
/// Service discovery resolves http://catalog / http://identity inside the mesh;
/// neither endpoint is gateway-routed (invariant #1).</summary>
public class CatalogClient(HttpClient http)
{
    /// <summary>The ONE live read at order creation (§1.3); null if the course doesn't exist.</summary>
    public virtual async Task<CoursePurchaseInfo?> GetCourseAsync(Guid courseId, CancellationToken ct)
    {
        var res = await http.GetAsync($"internal/courses/{courseId}", ct);
        if (res.StatusCode == HttpStatusCode.NotFound) return null;
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadFromJsonAsync<CoursePurchaseInfo>(ct);
    }
}

public class IdentityClient(HttpClient http)
{
    public virtual async Task<EducatorPayoutInfo?> GetEducatorPayoutAsync(Guid educatorId, CancellationToken ct)
    {
        var res = await http.GetAsync($"internal/educators/{educatorId}/payout", ct);
        if (res.StatusCode == HttpStatusCode.NotFound) return null;
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadFromJsonAsync<EducatorPayoutInfo>(ct);
    }
}
