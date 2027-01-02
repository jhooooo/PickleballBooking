using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace PickleballBooking.Web.Features.Mcp;

public static class McpOAuthConfiguration
{
    public const string ClientId = "pickleball-booking-vscode";
    public const string ClientName = "VS Code";
    public const string ApiScope = "bookings.read";
    public const string OfflineAccessScope = "offline_access";
    public const string AccountResourcePath = "/mcp/account";
    public const string AuthorizationEndpoint = "/connect/authorize";
    public const string TokenEndpoint = "/connect/token";
    public const string AuthorizationPolicy = "McpAccount";
    public const string AuthenticationScheme = "McpMetadata";
    public const string ValidationScheme = "OpenIddict.Validation.AspNetCore";
    public const string BearerScheme = "Bearer";
    public const string AccountRateLimitPolicy = "McpAccountPerUser";
    public const string AuthorizationRateLimitPolicy = "McpAuthorization";
    public const string TokenRateLimitPolicy = "McpToken";

    public static McpOAuthUrls ReadUrls(IConfiguration configuration, bool requireHttps)
    {
        var issuer = ReadAbsoluteUri(configuration["McpOAuth:Issuer"], "McpOAuth:Issuer");
        var resource = ReadAbsoluteUri(configuration["McpOAuth:Resource"], "McpOAuth:Resource");

        if (requireHttps
            && (!string.Equals(issuer.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(resource.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("Production MCP OAuth issuer and resource URLs must use HTTPS.");
        }

        if (!string.Equals(resource.AbsolutePath, AccountResourcePath, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"McpOAuth:Resource must end with {AccountResourcePath}.");
        }

        return new McpOAuthUrls(issuer, resource);
    }

    private static Uri ReadAbsoluteUri(string? value, string settingName)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https")
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new InvalidOperationException($"{settingName} must be an absolute HTTP or HTTPS URL without a query or fragment.");
        }

        return uri;
    }
}

public sealed record McpOAuthUrls(Uri Issuer, Uri Resource);

public sealed class McpOAuthCertificates(
    IReadOnlyList<X509Certificate2> signing,
    IReadOnlyList<X509Certificate2> encryption) : IDisposable
{
    public IReadOnlyList<X509Certificate2> Signing { get; } = signing;

    public IReadOnlyList<X509Certificate2> Encryption { get; } = encryption;

    public void Dispose()
    {
        foreach (var certificate in Signing.Concat(Encryption))
        {
            certificate.Dispose();
        }
    }

    public static McpOAuthCertificates LoadProduction(IConfiguration configuration)
    {
        var signingThumbprints = ReadThumbprints(
            configuration["McpOAuth:SigningCertificateThumbprints"],
            "signing");
        var encryptionThumbprints = ReadThumbprints(
            configuration["McpOAuth:EncryptionCertificateThumbprints"],
            "encryption");
        if (signingThumbprints.Intersect(encryptionThumbprints, StringComparer.OrdinalIgnoreCase).Any())
        {
            throw new InvalidOperationException("MCP OAuth signing and encryption certificates must be separate certificates.");
        }

        var loadedCertificates = new List<X509Certificate2>();
        try
        {
            var signing = LoadCertificates(signingThumbprints, "signing", configuration, loadedCertificates);
            var encryption = LoadCertificates(encryptionThumbprints, "encryption", configuration, loadedCertificates);
            return new McpOAuthCertificates(signing, encryption);
        }
        catch
        {
            foreach (var certificate in loadedCertificates)
            {
                certificate.Dispose();
            }

            throw;
        }
    }

    private static X509Certificate2[] LoadCertificates(
        IEnumerable<string> thumbprints,
        string purpose,
        IConfiguration configuration,
        ICollection<X509Certificate2> loadedCertificates)
    {
        var certificates = new List<X509Certificate2>();
        foreach (var thumbprint in thumbprints)
        {
            var certificate = LoadCertificate(configuration, thumbprint, purpose);
            loadedCertificates.Add(certificate);
            certificates.Add(certificate);
        }

        return certificates.ToArray();
    }

    private static string[] ReadThumbprints(string? value, string purpose)
    {
        var thumbprints = value?
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(thumbprint => thumbprint.Replace(" ", string.Empty, StringComparison.Ordinal).ToUpperInvariant())
            .ToArray() ?? [];
        if (thumbprints.Length == 0
            || thumbprints.Any(thumbprint =>
                thumbprint.Length != 40 || !thumbprint.All(Uri.IsHexDigit))
            || thumbprints.Distinct(StringComparer.OrdinalIgnoreCase).Count() != thumbprints.Length)
        {
            throw new InvalidOperationException(
                $"One or more unique valid MCP OAuth {purpose} certificate thumbprints must be configured.");
        }

        return thumbprints;
    }

    private static X509Certificate2 LoadCertificate(
        IConfiguration configuration,
        string thumbprint,
        string purpose)
    {
        var settingName = $"McpOAuth:Certificates:{thumbprint}";
        var encodedCertificate = configuration[settingName];
        if (string.IsNullOrWhiteSpace(encodedCertificate))
        {
            throw new InvalidOperationException(
                $"The MCP OAuth {purpose} certificate is missing. Configure {settingName} with a Base64-encoded passwordless PFX.");
        }

        byte[] pfx;
        try
        {
            pfx = Convert.FromBase64String(encodedCertificate);
        }
        catch (FormatException)
        {
            throw new InvalidOperationException(
                $"The MCP OAuth {purpose} certificate setting {settingName} is not valid Base64.");
        }

        X509Certificate2 certificate;
        try
        {
            certificate = X509CertificateLoader.LoadPkcs12(
                pfx,
                password: null,
                X509KeyStorageFlags.EphemeralKeySet);
        }
        catch (Exception exception) when (exception is CryptographicException or ArgumentException)
        {
            throw new InvalidOperationException(
                $"The MCP OAuth {purpose} certificate setting {settingName} is not a valid passwordless PFX.");
        }

        using var privateKey = certificate.GetRSAPrivateKey();
        if (!string.Equals(certificate.Thumbprint, thumbprint, StringComparison.OrdinalIgnoreCase)
            || !certificate.HasPrivateKey
            || certificate.NotBefore.ToUniversalTime() > DateTime.UtcNow
            || certificate.NotAfter.ToUniversalTime() <= DateTime.UtcNow
            || privateKey is null)
        {
            certificate.Dispose();
            throw new InvalidOperationException($"The MCP OAuth {purpose} certificate is invalid, expired, or has no RSA private key.");
        }

        return certificate;
    }
}
