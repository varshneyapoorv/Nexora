using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;

namespace Nexora.Identity.Api.Auth;

/// <summary>
/// Owns the RS256 signing key (SECURITY.md A6).
///
/// Key sourcing is environment-dependent and FAILS CLOSED outside dev
/// (external review, 2026-07-04 — an auto-generated key on an ephemeral
/// scale-to-zero filesystem would re-mint on every cold start and 401 every
/// live token):
///  - Production etc.: `Jwt:SigningKeyPem` MUST hold the PEM (secret store /
///    mounted secret). Missing ⇒ startup throws. Never generated, never on disk.
///  - Development/Testing: `Jwt:SigningKeyPem` if set, else a PEM file at
///    `Jwt:SigningKeyPath` (auto-generated on first run for dev convenience).
///
/// Rotation: `Jwt:PreviousSigningKeyPem` (optional) is served in the JWKS
/// alongside the current key, so tokens signed pre-rotation stay valid for
/// their ≤15-min TTL instead of instantly 401ing.
/// The private key never leaves this service; JWKS exposes public parts only.
/// </summary>
public sealed class RsaKeyService
{
    private readonly RSA _rsa;
    private readonly RSA? _previousRsa;

    public RsaSecurityKey SigningKey { get; }
    public string KeyId { get; }

    public RsaKeyService(IConfiguration config, IWebHostEnvironment env, ILogger<RsaKeyService> logger)
    {
        var pem = config["Jwt:SigningKeyPem"];
        if (!string.IsNullOrWhiteSpace(pem))
        {
            _rsa = RSA.Create();
            _rsa.ImportFromPem(pem);
        }
        else if (env.IsDevelopment() || env.IsEnvironment("Testing"))
        {
            var path = config["Jwt:SigningKeyPath"]
                       ?? Path.Combine(env.ContentRootPath, "keys", "jwt-signing.pem");

            _rsa = RSA.Create();
            if (File.Exists(path))
            {
                _rsa.ImportFromPem(File.ReadAllText(path));
            }
            else
            {
                _rsa = RSA.Create(2048);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, _rsa.ExportRSAPrivateKeyPem());
                logger.LogWarning("Generated new JWT signing key at {Path} (dev only).", path);
            }
        }
        else
        {
            // Fail closed: a silently regenerated key = platform-wide 401 storm.
            throw new InvalidOperationException(
                "Jwt:SigningKeyPem is required outside Development/Testing. " +
                "Provision the RS256 private key via the platform secret store — it is never auto-generated in deploy.");
        }

        var previousPem = config["Jwt:PreviousSigningKeyPem"];
        if (!string.IsNullOrWhiteSpace(previousPem))
        {
            _previousRsa = RSA.Create();
            _previousRsa.ImportFromPem(previousPem);
        }

        KeyId = ComputeKid(_rsa);
        SigningKey = new RsaSecurityKey(_rsa) { KeyId = KeyId };
    }

    /// <summary>JWKS document (public keys only) for /.well-known/jwks.json.
    /// Includes the previous key during a rotation window so in-flight tokens
    /// keep validating until their TTL expires.</summary>
    public object ExportJwks()
    {
        var keys = new List<object> { ToJwk(_rsa, KeyId) };
        if (_previousRsa is not null)
            keys.Add(ToJwk(_previousRsa, ComputeKid(_previousRsa)));
        return new { keys };
    }

    private static string ComputeKid(RSA rsa)
    {
        // kid = JWK thumbprint of the public key (stable across restarts).
        var jwk = JsonWebKeyConverter.ConvertFromRSASecurityKey(
            new RsaSecurityKey(rsa.ExportParameters(false)));
        return Base64UrlEncoder.Encode(jwk.ComputeJwkThumbprint());
    }

    private static object ToJwk(RSA rsa, string kid)
    {
        var p = rsa.ExportParameters(false);
        return new
        {
            kty = "RSA",
            use = "sig",
            alg = "RS256",
            kid,
            n = Base64UrlEncoder.Encode(p.Modulus!),
            e = Base64UrlEncoder.Encode(p.Exponent!),
        };
    }
}
