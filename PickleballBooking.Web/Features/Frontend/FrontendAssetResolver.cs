using System.Text.Json;

namespace PickleballBooking.Web.Features.Frontend;

public sealed record FrontendAssets(
    string? DevServerUrl,
    string? ScriptUrl,
    IReadOnlyList<string> StyleUrls)
{
    public bool IsAvailable => DevServerUrl is not null || ScriptUrl is not null;
}

// Finds the React bundle: the Vite dev server in development, otherwise the files named in the Vite manifest.
public sealed class FrontendAssetResolver(IWebHostEnvironment environment, IConfiguration configuration)
{
    public const string EntryName = "src/main.tsx";
    public const string AssetPath = "/app";

    public FrontendAssets Resolve()
    {
        var devServerUrl = configuration["Vite:DevServerUrl"];
        if (environment.IsDevelopment() && !string.IsNullOrWhiteSpace(devServerUrl))
        {
            return new FrontendAssets(devServerUrl.TrimEnd('/'), null, []);
        }

        var manifestPath = configuration["Vite:ManifestPath"]
            ?? Path.Combine(environment.WebRootPath ?? string.Empty, "app", "manifest.json");
        return File.Exists(manifestPath)
            ? ReadManifest(File.ReadAllText(manifestPath))
            : new FrontendAssets(null, null, []);
    }

    public static FrontendAssets ReadManifest(string manifestJson)
    {
        using var document = JsonDocument.Parse(manifestJson);
        var manifest = document.RootElement;
        if (!manifest.TryGetProperty(EntryName, out var entry) || !entry.TryGetProperty("file", out var file))
        {
            return new FrontendAssets(null, null, []);
        }

        var styles = new List<string>();
        CollectStyles(manifest, entry, styles, []);
        return new FrontendAssets(null, Url(file.GetString()!), styles);
    }

    private static void CollectStyles(JsonElement manifest, JsonElement chunk, List<string> styles, HashSet<string> visited)
    {
        if (chunk.TryGetProperty("css", out var css))
        {
            foreach (var url in css.EnumerateArray().Select(item => Url(item.GetString()!)).Where(url => !styles.Contains(url)))
            {
                styles.Add(url);
            }
        }

        if (!chunk.TryGetProperty("imports", out var imports))
        {
            return;
        }

        foreach (var import in imports.EnumerateArray().Select(item => item.GetString()!).Where(visited.Add))
        {
            if (manifest.TryGetProperty(import, out var imported))
            {
                CollectStyles(manifest, imported, styles, visited);
            }
        }
    }

    private static string Url(string file) => $"{AssetPath}/{file}";
}
