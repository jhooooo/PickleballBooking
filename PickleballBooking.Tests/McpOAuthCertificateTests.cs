using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Configuration;
using PickleballBooking.Web.Features.Mcp;

namespace PickleballBooking.Tests;

public sealed class McpOAuthCertificateTests
{
    [Fact]
    public void LoadProduction_LoadsPasswordlessPfxValuesAsEphemeralRsaCertificates()
    {
        using var signing = CreateCertificate("CN=Signing");
        using var encryption = CreateCertificate("CN=Encryption");
        var signingThumbprint = signing.Thumbprint!.ToUpperInvariant();
        var encryptionThumbprint = encryption.Thumbprint!.ToUpperInvariant();
        var signingPfx = signing.Export(X509ContentType.Pfx);
        var encryptionPfx = encryption.Export(X509ContentType.Pfx);

        var configuration = CreateConfiguration(
            signingThumbprint,
            encryptionThumbprint,
            Convert.ToBase64String(signingPfx),
            Convert.ToBase64String(encryptionPfx));

        using var certificates = McpOAuthCertificates.LoadProduction(configuration);

        Assert.Single(certificates.Signing);
        Assert.Single(certificates.Encryption);
        Assert.Equal(signingThumbprint, certificates.Signing[0].Thumbprint);
        Assert.Equal(encryptionThumbprint, certificates.Encryption[0].Thumbprint);
        Assert.NotNull(certificates.Signing[0].GetRSAPrivateKey());
        Assert.NotNull(certificates.Encryption[0].GetRSAPrivateKey());
    }

    [Fact]
    public void LoadProduction_MissingPfxValueThrowsClearError()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["McpOAuth:SigningCertificateThumbprints"] = "A".PadRight(40, 'A'),
                ["McpOAuth:EncryptionCertificateThumbprints"] = "B".PadRight(40, 'B')
            })
            .Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => McpOAuthCertificates.LoadProduction(configuration));

        Assert.Contains("missing", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("McpOAuth:Certificates:", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LoadProduction_InvalidBase64ThrowsClearErrorWithoutContent()
    {
        var signingThumbprint = "A".PadRight(40, 'A');
        var encryptionThumbprint = "B".PadRight(40, 'B');
        const string secretValue = "NOT-BASE64-SECRET-CONTENT";
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["McpOAuth:SigningCertificateThumbprints"] = signingThumbprint,
                ["McpOAuth:EncryptionCertificateThumbprints"] = encryptionThumbprint,
                [$"McpOAuth:Certificates:{signingThumbprint}"] = secretValue
            })
            .Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => McpOAuthCertificates.LoadProduction(configuration));

        Assert.Contains("not valid Base64", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(secretValue, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LoadProduction_RejectsSameThumbprintForSigningAndEncryption()
    {
        var thumbprint = "A".PadRight(40, 'A');
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["McpOAuth:SigningCertificateThumbprints"] = thumbprint,
                ["McpOAuth:EncryptionCertificateThumbprints"] = thumbprint
            })
            .Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => McpOAuthCertificates.LoadProduction(configuration));

        Assert.Contains("separate certificates", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LoadProduction_RejectsThumbprintMismatch()
    {
        using var certificate = CreateCertificate("CN=Mismatch");
        var configuredThumbprint = "A".PadRight(40, 'A');
        var encryptionThumbprint = "B".PadRight(40, 'B');
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["McpOAuth:SigningCertificateThumbprints"] = configuredThumbprint,
                ["McpOAuth:EncryptionCertificateThumbprints"] = encryptionThumbprint,
                [$"McpOAuth:Certificates:{configuredThumbprint}"] =
                    Convert.ToBase64String(certificate.Export(X509ContentType.Pfx))
            })
            .Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => McpOAuthCertificates.LoadProduction(configuration));

        Assert.Contains("invalid", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LoadProduction_RejectsExpiredCertificate()
    {
        using var certificate = CreateCertificate("CN=Expired", expired: true);
        var signingThumbprint = certificate.Thumbprint!.ToUpperInvariant();
        var encryptionThumbprint = "B".PadRight(40, 'B');
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["McpOAuth:SigningCertificateThumbprints"] = signingThumbprint,
                ["McpOAuth:EncryptionCertificateThumbprints"] = encryptionThumbprint,
                [$"McpOAuth:Certificates:{signingThumbprint}"] =
                    Convert.ToBase64String(certificate.Export(X509ContentType.Pfx))
            })
            .Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => McpOAuthCertificates.LoadProduction(configuration));

        Assert.Contains("invalid", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static IConfiguration CreateConfiguration(
        string signingThumbprint,
        string encryptionThumbprint,
        string signingPfx,
        string encryptionPfx)
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["McpOAuth:SigningCertificateThumbprints"] = signingThumbprint,
                ["McpOAuth:EncryptionCertificateThumbprints"] = encryptionThumbprint,
                [$"McpOAuth:Certificates:{signingThumbprint}"] = signingPfx,
                [$"McpOAuth:Certificates:{encryptionThumbprint}"] = encryptionPfx
            })
            .Build();
    }

    private static X509Certificate2 CreateCertificate(string subject, bool expired = false)
    {
        using var rsa = RSA.Create(3072);
        var request = new CertificateRequest(
            subject,
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(
                X509KeyUsageFlags.DigitalSignature,
                critical: false));
        var notBefore = expired ? DateTimeOffset.UtcNow.AddDays(-10) : DateTimeOffset.UtcNow.AddMinutes(-5);
        var notAfter = expired ? DateTimeOffset.UtcNow.AddDays(-1) : DateTimeOffset.UtcNow.AddDays(30);
        return request.CreateSelfSigned(notBefore, notAfter);
    }
}
