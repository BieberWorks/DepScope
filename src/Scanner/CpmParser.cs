using System.Xml.Linq;

namespace DepScope.Scanner;

/// <summary>
/// Stateless, IO-free helpers for parsing <c>Directory.Packages.props</c> (Central Package Management).
/// All methods accept raw XML text — no filesystem access.
/// </summary>
internal static class CpmParser
{
    /// <summary>
    /// Returns true when the props text declares
    /// <c>&lt;CentralPackageFloatingVersionsEnabled&gt;true&lt;/CentralPackageFloatingVersionsEnabled&gt;</c>.
    /// </summary>
    public static bool IsFloatingEnabled(string propsText)
    {
        try
        {
            var doc = XDocument.Parse(propsText);
            var value = doc.Descendants("CentralPackageFloatingVersionsEnabled").FirstOrDefault()?.Value;
            return string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>
    /// Returns true when the props text declares <c>&lt;ManagePackageVersionsCentrally&gt;true&lt;/ManagePackageVersionsCentrally&gt;</c>.
    /// </summary>
    public static bool IsCpmEnabled(string propsText)
    {
        try
        {
            var doc = XDocument.Parse(propsText);
            var value = doc.Descendants("ManagePackageVersionsCentrally").FirstOrDefault()?.Value;
            return string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>
    /// Parses all <c>&lt;PackageVersion Include="…" Version="…" /&gt;</c> entries and returns
    /// a case-insensitive map of PackageId → version string.
    /// Returns an empty dictionary when the text is not valid XML or CPM is disabled.
    /// </summary>
    public static Dictionary<string, string> ReadPackageVersions(string propsText)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (!IsCpmEnabled(propsText))
            return map;

        try
        {
            var doc = XDocument.Parse(propsText);
            foreach (var el in doc.Descendants("PackageVersion"))
            {
                var include = el.Attribute("Include")?.Value;
                var version = el.Attribute("Version")?.Value ?? el.Element("Version")?.Value;
                if (!string.IsNullOrEmpty(include) && !string.IsNullOrEmpty(version))
                    map[include] = version;
            }
        }
        catch { /* return whatever we have */ }

        return map;
    }

    /// <summary>
    /// Resolves the effective version for a single <c>&lt;PackageReference&gt;</c> element under CPM.
    /// Priority: VersionOverride attribute on the element → CPM map entry → empty string (unresolved).
    /// </summary>
    public static string ResolveCpmVersion(
        string declaredVersion,
        string packageId,
        IReadOnlyDictionary<string, string> cpmMap)
    {
        // If the csproj already has an explicit version it takes precedence over CPM.
        if (!string.IsNullOrEmpty(declaredVersion))
            return declaredVersion;

        return cpmMap.TryGetValue(packageId, out var cpmVersion) ? cpmVersion : "";
    }
}
