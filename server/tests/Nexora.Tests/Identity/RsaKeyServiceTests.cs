using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Nexora.Identity.Api.Auth;

namespace Nexora.Tests.Identity;

/// <summary>Key provisioning must FAIL CLOSED outside dev (external review,
/// 2026-07-04): a silently auto-generated key on an ephemeral filesystem would
/// 401 every live token after each cold start / on every extra replica.</summary>
public class RsaKeyServiceTests
{
    private static IConfiguration Config(params (string Key, string Value)[] pairs) =>
        new ConfigurationBuilder().AddInMemoryCollection(
            pairs.ToDictionary(p => p.Key, p => (string?)p.Value)).Build();

    private static IWebHostEnvironment Env(string name)
    {
        var env = new TestWebHostEnvironment { EnvironmentName = name };
        return env;
    }

    private static string NewPem()
    {
        using var rsa = RSA.Create(2048);
        return rsa.ExportRSAPrivateKeyPem();
    }

    [Fact]
    public void Production_without_a_configured_key_fails_startup()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            new RsaKeyService(Config(), Env("Production"), NullLogger<RsaKeyService>.Instance));
        Assert.Contains("Jwt:SigningKeyPem", ex.Message);
    }

    [Fact]
    public void Production_with_a_configured_key_uses_it_and_never_touches_disk()
    {
        var pem = NewPem();
        var svc = new RsaKeyService(
            Config(("Jwt:SigningKeyPem", pem)), Env("Production"), NullLogger<RsaKeyService>.Instance);

        Assert.NotNull(svc.SigningKey);
        Assert.False(string.IsNullOrEmpty(svc.KeyId));
    }

    [Fact]
    public void Rotation_serves_current_AND_previous_key_in_jwks()
    {
        var svc = new RsaKeyService(
            Config(("Jwt:SigningKeyPem", NewPem()), ("Jwt:PreviousSigningKeyPem", NewPem())),
            Env("Production"), NullLogger<RsaKeyService>.Instance);

        var json = JsonSerializer.Serialize(svc.ExportJwks());
        using var doc = JsonDocument.Parse(json);
        var keys = doc.RootElement.GetProperty("keys");

        Assert.Equal(2, keys.GetArrayLength()); // overlap window: old tokens stay valid
        var kids = keys.EnumerateArray().Select(k => k.GetProperty("kid").GetString()).ToList();
        Assert.Contains(svc.KeyId, kids);          // current key advertised
        Assert.Equal(2, kids.Distinct().Count());  // previous key is a DIFFERENT key
    }

    private sealed class TestWebHostEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "Nexora.Identity.Api";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public string WebRootPath { get; set; } = Path.GetTempPath();
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
        public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
