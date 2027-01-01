using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using PickleballBooking.Web.Features.Frontend;

namespace PickleballBooking.Tests;

public sealed class FrontendShellTests : IDisposable
{
    private const string Manifest = """
        {
          "src/main.tsx": {
            "file": "assets/main-abc123.js",
            "isEntry": true,
            "css": ["assets/main-abc123.css"],
            "imports": ["_vendor-def456.js"]
          },
          "_vendor-def456.js": {
            "file": "assets/vendor-def456.js",
            "css": ["assets/vendor-def456.css"]
          }
        }
        """;

    private readonly string _directory = Directory.CreateTempSubdirectory("shell-tests").FullName;

    [Fact]
    public void ReadManifest_ReturnsTheEntryScriptAndStylesFromItsImports()
    {
        var assets = FrontendAssetResolver.ReadManifest(Manifest);

        Assert.True(assets.IsAvailable);
        Assert.Equal("/app/assets/main-abc123.js", assets.ScriptUrl);
        Assert.Equal(["/app/assets/main-abc123.css", "/app/assets/vendor-def456.css"], assets.StyleUrls);
    }

    [Fact]
    public void ReadManifest_ReportsUnavailableWhenTheEntryIsMissing()
    {
        Assert.False(FrontendAssetResolver.ReadManifest("{}").IsAvailable);
    }

    [Fact]
    public async Task App_RendersTheShellWithTheBuiltFilesInsideTheSiteLayout()
    {
        var manifestPath = Path.Combine(_directory, "manifest.json");
        File.WriteAllText(manifestPath, Manifest);
        using var factory = CreateFactory(manifestPath);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/app");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<div id=\"root\">", html);
        Assert.Contains("<script type=\"module\" src=\"/app/assets/main-abc123.js\"></script>", html);
        Assert.Contains("href=\"/app/assets/main-abc123.css\"", html);
        Assert.Contains("COURT TIME", html);
        Assert.DoesNotContain("has not been built", html);
    }

    [Fact]
    public async Task Home_RendersTheReactShell()
    {
        using var factory = CreateFactory(Path.Combine(_directory, "missing.json"));
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<div id=\"root\">", html);
    }

    [Fact]
    public async Task Register_ShowsPasswordFormatWhileFillingOutTheForm()
    {
        using var factory = CreateFactory(Path.Combine(_directory, "missing.json"))
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.UseSetting("ConnectionStrings:Booking", "test-only");
                builder.UseSetting("McpOAuth:Issuer", "https://booking.test/");
                builder.UseSetting("McpOAuth:Resource", "https://booking.test/mcp/account");
            });
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync("/Account/Register");

        Assert.Contains("id=\"password-format\"", html);
        Assert.Contains("at least 6 characters", html);
        Assert.Contains("uppercase letter", html);
        Assert.Contains("lowercase letter", html);
        Assert.Contains("a number", html);
        Assert.Contains("non-alphanumeric character", html);
        Assert.Contains("aria-describedby=\"password-format\"", html);
        Assert.Contains("minlength=\"6\"", html);
    }

    [Fact]
    public async Task App_ExplainsHowToBuildWhenTheFrontEndIsMissing()
    {
        using var factory = CreateFactory(Path.Combine(_directory, "missing.json"));
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/app");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("has not been built", html);
        Assert.DoesNotContain("type=\"module\" src=\"/app/", html);
    }

    [Fact]
    public async Task App_LoadsFromTheViteDevServerInDevelopment()
    {
        using var factory = CreateFactory(Path.Combine(_directory, "missing.json"), devServerUrl: "http://localhost:5173/");
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync("/app");

        Assert.Contains("src=\"http://localhost:5173/@vite/client\"", html);
        Assert.Contains("src=\"http://localhost:5173/src/main.tsx\"", html);
        Assert.Contains("http://localhost:5173/@react-refresh", html);
    }

    [Fact]
    public async Task ExistingRazorPagesStillWork()
    {
        using var factory = CreateFactory(Path.Combine(_directory, "missing.json"));
        using var client = factory.CreateClient();

        var privacy = await client.GetAsync("/Home/Privacy");

        Assert.Equal(HttpStatusCode.OK, privacy.StatusCode);
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    private static WebApplicationFactory<Program> CreateFactory(string manifestPath, string? devServerUrl = null)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Vite:ManifestPath", manifestPath);
            if (devServerUrl is not null)
            {
                builder.UseEnvironment("Development");
                builder.UseSetting("Vite:DevServerUrl", devServerUrl);
            }
        });
    }
}
