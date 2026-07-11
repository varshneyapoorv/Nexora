using System.Net;
using Microsoft.AspNetCore.Hosting;

namespace Nexora.Tests.Catalog;

public class TokenedCatalogApiFactory : CatalogApiFactory
{
    public const string Token = "test-internal-token";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("InternalAuth:Token", Token);
        base.ConfigureWebHost(builder);
    }
}

/// <summary>S2 stopgap (external review, 2026-07-04): /internal/* requires the
/// shared service token; anything else — missing, wrong, or unconfigured — is 401.</summary>
public class InternalApiTokenTests(TokenedCatalogApiFactory factory)
    : IClassFixture<TokenedCatalogApiFactory>
{
    [Fact]
    public async Task Internal_endpoint_without_token_is_401()
    {
        var course = await factory.SeedCourseAsync(Guid.NewGuid(), "Internal Auth Course", published: true);

        var res = await factory.CreateClient().GetAsync($"/internal/courses/{course.Id}");

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Internal_endpoint_with_wrong_token_is_401()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Internal-Token", "not-the-token");

        var res = await client.GetAsync($"/internal/courses/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Internal_endpoint_with_the_token_returns_purchase_info_including_educator_id()
    {
        var educatorId = Guid.NewGuid();
        var course = await factory.SeedCourseAsync(educatorId, "Internal Auth Course Two", published: true);

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Internal-Token", TokenedCatalogApiFactory.Token);
        var res = await client.GetAsync($"/internal/courses/{course.Id}");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadAsStringAsync();
        Assert.Contains(educatorId.ToString(), body); // the field the public API hides
    }

    [Fact]
    public async Task Unconfigured_token_fails_closed()
    {
        // The default factory has NO InternalAuth:Token — everything must be 401.
        using var bare = new CatalogApiFactory();
        var res = await bare.CreateClient().GetAsync($"/internal/courses/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }
}
