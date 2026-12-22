using System.Security.Cryptography.X509Certificates;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Mise.Server.Auth;

/// <summary>
/// A certificate credential for the code exchange (RFC 7523 <c>private_key_jwt</c>), Entra ID's preferred alternative to a
/// client secret: Mise signs a short-lived assertion with the certificate's private key and sends it in place of a secret.
/// Rotating the certificate is a file swap and a restart, never a code change (IDN-042).
/// </summary>
internal static class ClientAssertion
{
    public const string Type = "urn:ietf:params:oauth:client-assertion-type:jwt-bearer";

    /// <summary>The certificate (with its private key) at <paramref name="path"/>, a PKCS#12 / .pfx file.</summary>
    public static X509Certificate2 Load(string path, string? password) =>
        X509CertificateLoader.LoadPkcs12FromFile(path, string.IsNullOrEmpty(password) ? null : password);

    /// <summary>A signed assertion that <paramref name="clientId"/> is calling <paramref name="tokenEndpoint"/>, good for five minutes.</summary>
    public static string Create(X509Certificate2 certificate, string clientId, string tokenEndpoint, DateTimeOffset now)
    {
        if (!certificate.HasPrivateKey)
        {
            throw new InvalidOperationException("Auth:ClientCertificatePath must hold the certificate's private key (a .pfx).");
        }

        var key = new X509SecurityKey(certificate);
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = clientId,
            Audience = tokenEndpoint,
            Claims = new Dictionary<string, object>
            {
                ["sub"] = clientId,
                ["jti"] = Guid.NewGuid().ToString("N"),
            },
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = now.AddMinutes(5).UtcDateTime,
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSsaPssSha256),
            // PS256 with the SHA-256 thumbprint is what Entra ID asks for (it accepts only PS256 or RS256 here); it finds the
            // uploaded certificate by that thumbprint.
            AdditionalHeaderClaims = new Dictionary<string, object>
            {
                ["x5t#S256"] = Base64UrlEncoder.Encode(certificate.GetCertHash(System.Security.Cryptography.HashAlgorithmName.SHA256)),
            },
        });
    }
}
