using System.Net;
using Nexora.Contracts;

namespace Nexora.Catalog.Api.Clients;

/// <summary>Catalog → Media internal read (X-Internal-Token attached in Program).
/// Used to verify asset ownership when an educator attaches a MediaAssetId to a
/// lesson — an educator may only reference their OWN uploaded assets (Z2).</summary>
public class MediaClient(HttpClient http)
{
    public virtual async Task<MediaAssetInfo?> GetAssetAsync(Guid assetId, CancellationToken ct)
    {
        var res = await http.GetAsync($"internal/assets/{assetId}", ct);
        if (res.StatusCode == HttpStatusCode.NotFound) return null;
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadFromJsonAsync<MediaAssetInfo>(ct);
    }
}
