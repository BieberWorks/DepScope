using System.Text.Json;

namespace DepScope.Scanner;

/// <summary>
/// Pure, IO-free parser for <c>project.assets.json</c> (produced by <c>dotnet restore</c>).
/// Accepts raw JSON text — callers supply the content, making this fully unit-testable.
/// </summary>
internal static class AssetsJsonParser
{
    /// <summary>
    /// Parses the assets JSON and returns a <see cref="ResolvedAssets"/> instance.
    /// Returns null when the JSON is missing, empty, or structurally invalid.
    /// </summary>
    public static ResolvedAssets? Parse(string assetsJson)
    {
        if (string.IsNullOrWhiteSpace(assetsJson)) return null;

        try
        {
            using var doc = JsonDocument.Parse(assetsJson);
            var root = doc.RootElement;

            var tfm = ReadFirstTfm(root);
            if (tfm is null) return null;

            var packages = ReadPackages(root, tfm);
            return new ResolvedAssets(tfm, packages);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // ─── private helpers ──────────────────────────────────────────────────────

    private static string? ReadFirstTfm(JsonElement root)
    {
        if (!root.TryGetProperty("targets", out var targets)) return null;

        foreach (var prop in targets.EnumerateObject())
            return prop.Name;

        return null;
    }

    private static Dictionary<string, ResolvedPackage> ReadPackages(JsonElement root, string tfm)
    {
        var result = new Dictionary<string, ResolvedPackage>(StringComparer.OrdinalIgnoreCase);

        if (!root.TryGetProperty("targets", out var targets)) return result;
        if (!targets.TryGetProperty(tfm, out var tfmTarget)) return result;

        foreach (var entry in tfmTarget.EnumerateObject())
        {
            // Key format: "PackageId/Version"
            var slash = entry.Name.IndexOf('/');
            if (slash < 0) continue;

            var packageId = entry.Name[..slash];
            var version = entry.Name[(slash + 1)..];

            if (!entry.Value.TryGetProperty("type", out var typeEl)) continue;
            if (!string.Equals(typeEl.GetString(), "package", StringComparison.OrdinalIgnoreCase)) continue;

            var dependencies = ReadDependencies(entry.Value);
            result[packageId] = new ResolvedPackage(packageId, version, dependencies);
        }

        return result;
    }

    private static Dictionary<string, string> ReadDependencies(JsonElement packageElement)
    {
        var deps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (!packageElement.TryGetProperty("dependencies", out var depsEl)) return deps;

        foreach (var dep in depsEl.EnumerateObject())
            deps[dep.Name] = dep.Value.GetString() ?? string.Empty;

        return deps;
    }
}

/// <summary>Resolved dependency information extracted from a single <c>project.assets.json</c>.</summary>
internal sealed record ResolvedAssets(
    /// <summary>The target framework moniker (TFM) that was selected for parsing.</summary>
    string TargetFramework,
    /// <summary>All packages in the resolved closure, keyed by package ID (case-insensitive).</summary>
    Dictionary<string, ResolvedPackage> Packages);

/// <summary>A single package entry in the resolved closure.</summary>
internal sealed record ResolvedPackage(
    /// <summary>Package identifier (e.g. "MudBlazor").</summary>
    string Id,
    /// <summary>Exact version string chosen by NuGet (e.g. "9.5.0").</summary>
    string ResolvedVersion,
    /// <summary>Direct dependencies of this package, keyed by ID, value is the requested range.</summary>
    Dictionary<string, string> Dependencies);
