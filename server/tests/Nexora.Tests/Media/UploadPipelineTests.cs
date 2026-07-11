using System.Net;
using System.Net.Http.Json;
using MassTransit.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nexora.Contracts;
using Nexora.Media.Infrastructure;
using Nexora.Tests.Catalog;

namespace Nexora.Tests.Media;

/// <summary>C4 rows of the hardened §3 matrix: presign constraints, quarantine
/// validation, owner scoping, VideoUploaded only after validation.</summary>
public class UploadPipelineTests(MediaApiFactory factory) : IClassFixture<MediaApiFactory>
{
    private record CreateResp(Guid AssetId, string UploadUrl, DateTimeOffset ExpiresAt);
    private record StatusResp(Guid AssetId, string Status, string? RejectReason, string? Qualities);

    private HttpClient Educator(out Guid id)
    {
        id = Guid.NewGuid();
        return factory.CreateClient().AsUser(id, role: "Educator", educatorStatus: "Approved");
    }

    [Fact]
    public async Task Upload_requires_educator_role()
    {
        var student = factory.CreateClient().AsUser(Guid.NewGuid(), role: "Student");
        var res = await student.PostAsJsonAsync("/api/media/uploads",
            new { fileName = "a.mp4", contentType = "video/mp4", sizeBytes = 1000 });
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Wrong_content_type_and_oversize_are_rejected_at_presign()
    {
        var client = Educator(out _);

        var exe = await client.PostAsJsonAsync("/api/media/uploads",
            new { fileName = "malware.exe", contentType = "application/octet-stream", sizeBytes = 1000 });
        Assert.Equal(HttpStatusCode.BadRequest, exe.StatusCode);

        var huge = await client.PostAsJsonAsync("/api/media/uploads",
            new { fileName = "big.mp4", contentType = "video/mp4", sizeBytes = 6_000_000_000 });
        Assert.Equal(HttpStatusCode.BadRequest, huge.StatusCode);

        var traversal = await client.PostAsJsonAsync("/api/media/uploads",
            new { fileName = "../escape.mp4", contentType = "video/mp4", sizeBytes = 1000 });
        Assert.Equal(HttpStatusCode.BadRequest, traversal.StatusCode);
    }

    [Fact]
    public async Task Key_prefix_is_owner_scoped()
    {
        var client = Educator(out var educatorId);
        var res = await client.PostAsJsonAsync("/api/media/uploads",
            new { fileName = "lecture.mp4", contentType = "video/mp4", sizeBytes = 1_000_000 });
        var created = await res.Content.ReadFromJsonAsync<CreateResp>();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MediaDbContext>();
        var asset = await db.Assets.SingleAsync(a => a.Id == created!.AssetId);
        Assert.StartsWith($"raw/{educatorId}/", asset.QuarantineKey); // C4 owner prefix
    }

    [Fact]
    public async Task Non_video_fails_quarantine_and_publishes_NOTHING()
    {
        var client = Educator(out _);
        var created = await (await client.PostAsJsonAsync("/api/media/uploads",
            new { fileName = "fake.mp4", contentType = "video/mp4", sizeBytes = 1000 }))
            .Content.ReadFromJsonAsync<CreateResp>();

        // "Upload" bytes into quarantine, then fail validation.
        SeedQuarantineObject(created!.AssetId, 1000);
        factory.Validator.Accept = false;
        try
        {
            var status = await (await client.PostAsync($"/api/media/uploads/{created.AssetId}/complete", null))
                .Content.ReadFromJsonAsync<StatusResp>();
            Assert.Equal("Rejected", status!.Status);
            Assert.NotNull(status.RejectReason);
        }
        finally
        {
            factory.Validator.Accept = true;
        }

        var harness = factory.Services.GetRequiredService<ITestHarness>();
        var published = await harness.Published.SelectAsync<VideoUploaded>(
            x => x.Context.Message.AssetId == created.AssetId).ToListAsync();
        Assert.Empty(published); // never emitted for a rejected file
    }

    [Fact]
    public async Task Valid_video_is_Validated_and_emits_VideoUploaded_once_with_idempotent_recomplete()
    {
        var client = Educator(out _);
        var created = await (await client.PostAsJsonAsync("/api/media/uploads",
            new { fileName = "real.mp4", contentType = "video/mp4", sizeBytes = 2000 }))
            .Content.ReadFromJsonAsync<CreateResp>();
        SeedQuarantineObject(created!.AssetId, 2000);

        var first = await (await client.PostAsync($"/api/media/uploads/{created.AssetId}/complete", null))
            .Content.ReadFromJsonAsync<StatusResp>();
        Assert.Equal("Validated", first!.Status);

        // Re-complete (double click / retry) → same state, no second event.
        var replay = await (await client.PostAsync($"/api/media/uploads/{created.AssetId}/complete", null))
            .Content.ReadFromJsonAsync<StatusResp>();
        Assert.Equal("Validated", replay!.Status);

        var harness = factory.Services.GetRequiredService<ITestHarness>();
        var published = await harness.Published.SelectAsync<VideoUploaded>(
            x => x.Context.Message.AssetId == created.AssetId).ToListAsync();
        Assert.Single(published);
    }

    [Fact]
    public async Task Cannot_complete_someone_elses_asset()
    {
        var owner = Educator(out _);
        var created = await (await owner.PostAsJsonAsync("/api/media/uploads",
            new { fileName = "mine.mp4", contentType = "video/mp4", sizeBytes = 1000 }))
            .Content.ReadFromJsonAsync<CreateResp>();

        var attacker = Educator(out _);
        var res = await attacker.PostAsync($"/api/media/uploads/{created!.AssetId}/complete", null);
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode); // no oracle
    }

    private void SeedQuarantineObject(Guid assetId, int size)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MediaDbContext>();
        var asset = db.Assets.Single(a => a.Id == assetId);
        factory.Storage.Objects[("nexora-quarantine", asset.QuarantineKey)] =
            (new byte[size], asset.ContentType);
    }
}
