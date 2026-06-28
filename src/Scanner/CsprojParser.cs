using System.Xml.Linq;

namespace DepScope.Scanner;

/// <summary>
/// Stateless, IO-free helpers for parsing csproj and solution XML/text.
/// All methods accept raw text and return structured data.
/// No filesystem access — callers supply file content.
/// </summary>
internal static class CsprojParser
{
    // ──────────────────────────────────────────────────────────────────────────
    // Package references
    // ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Enumerates all <c>&lt;PackageReference&gt;</c> entries from csproj XML text.
    /// Version is the empty string when not specified (floating reference).
    /// AssetType is "analyzer" when PrivateAssets="all", "build" when IncludeAssets="build",
    /// otherwise "compile".
    /// </summary>
    public static IEnumerable<(string PackageId, string Version, string AssetType)> ReadPackageReferences(string csprojText)
        => ReadPackageReferencesWithOverride(csprojText)
            .Select(r => (r.PackageId, r.Version, r.AssetType));

    /// <summary>
    /// Like <see cref="ReadPackageReferences"/> but also promotes <c>VersionOverride</c> as the
    /// effective version so the CPM resolution layer can distinguish override from absent.
    /// <c>VersionOverride</c> (CPM per-project override) takes precedence over both the central
    /// <c>Directory.Packages.props</c> and any inline <c>Version</c>.
    /// </summary>
    public static IEnumerable<(string PackageId, string Version, string AssetType)> ReadPackageReferencesWithOverride(string csprojText)
    {
        XDocument doc;
        try { doc = XDocument.Parse(csprojText); }
        catch { yield break; }

        foreach (var el in doc.Descendants("PackageReference"))
        {
            var include = el.Attribute("Include")?.Value;
            if (string.IsNullOrEmpty(include)) continue;

            // VersionOverride wins (CPM per-project override) → treated as declared version.
            var versionOverride = el.Attribute("VersionOverride")?.Value ?? el.Element("VersionOverride")?.Value;
            var version = !string.IsNullOrEmpty(versionOverride)
                ? versionOverride
                : el.Attribute("Version")?.Value ?? el.Element("Version")?.Value ?? "";

            var assetType = ResolveAssetType(el);
            yield return (include, version, assetType);
        }
    }

    /// <summary>
    /// Determines the effective asset type from PrivateAssets/IncludeAssets attributes.
    /// Returns "analyzer", "build", or "compile".
    /// </summary>
    public static string ResolveAssetType(XElement packageReferenceElement)
    {
        // PrivateAssets="all" → analyzer or build-only, not available at compile time
        var privateAssets =
            packageReferenceElement.Attribute("PrivateAssets")?.Value
            ?? packageReferenceElement.Element("PrivateAssets")?.Value;

        if (string.Equals(privateAssets, "all", StringComparison.OrdinalIgnoreCase))
        {
            // Distinguish analyzers from pure build tools via IncludeAssets
            var includeAssets =
                packageReferenceElement.Attribute("IncludeAssets")?.Value
                ?? packageReferenceElement.Element("IncludeAssets")?.Value ?? string.Empty;

            return includeAssets.Contains("analyzers", StringComparison.OrdinalIgnoreCase)
                ? "analyzer"
                : "build";
        }

        return "compile";
    }

    /// <summary>
    /// Enumerates the <c>Include</c> values of all <c>&lt;ProjectReference&gt;</c> entries
    /// from csproj XML text (relative paths to sibling .csproj files).
    /// </summary>
    public static IEnumerable<string> ReadProjectReferences(string csprojText)
    {
        XDocument doc;
        try { doc = XDocument.Parse(csprojText); }
        catch { yield break; }

        foreach (var el in doc.Descendants("ProjectReference"))
        {
            var include = el.Attribute("Include")?.Value;
            if (!string.IsNullOrEmpty(include))
                yield return include;
        }
    }

    // ──────────────────────────────────────────────────────────────────────────
    // Project metadata
    // ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns the assembly name: explicit <c>&lt;AssemblyName&gt;</c> if present,
    /// otherwise the project file name without extension.
    /// </summary>
    public static string ReadAssemblyName(string csprojText, string projectFileNameWithoutExt)
    {
        try
        {
            var doc = XDocument.Parse(csprojText);
            var name = doc.Descendants("AssemblyName").FirstOrDefault()?.Value;
            if (!string.IsNullOrEmpty(name)) return name;
        }
        catch { /* fall through */ }
        return projectFileNameWithoutExt;
    }

    /// <summary>
    /// Returns the output type ("Exe", "Library", etc.) or null when not declared.
    /// </summary>
    public static string? ReadOutputType(string csprojText)
    {
        try
        {
            var doc = XDocument.Parse(csprojText);
            return doc.Descendants("OutputType").FirstOrDefault()?.Value;
        }
        catch { return null; }
    }

    /// <summary>
    /// Returns target frameworks as a list.
    /// Checks <c>&lt;TargetFramework&gt;</c> (single) then <c>&lt;TargetFrameworks&gt;</c>
    /// (semicolon-delimited multi-TFM).
    /// </summary>
    public static List<string> ReadTargetFrameworks(string csprojText)
    {
        try
        {
            var doc = XDocument.Parse(csprojText);
            var single = doc.Descendants("TargetFramework").FirstOrDefault()?.Value;
            if (!string.IsNullOrEmpty(single)) return [single];

            var multi = doc.Descendants("TargetFrameworks").FirstOrDefault()?.Value;
            if (!string.IsNullOrEmpty(multi))
            {
                return [.. multi.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
            }
        }
        catch { /* fall through */ }
        return [];
    }

    /// <summary>
    /// Heuristic: returns true when the csproj is a test project.
    /// Checks IsTestProject property, Microsoft.NET.Test.Sdk reference, and path conventions.
    /// </summary>
    public static bool IsTestProject(string csprojText, string csprojPathOrName)
    {
        // Path/name heuristic first (cheap)
        if (ContainsTestSegment(csprojPathOrName)) return true;

        try
        {
            var doc = XDocument.Parse(csprojText);

            // Explicit <IsTestProject>true</IsTestProject>
            var isTest = doc.Descendants("IsTestProject").FirstOrDefault()?.Value;
            if (string.Equals(isTest, "true", StringComparison.OrdinalIgnoreCase)) return true;

            // Reference to test SDK
            var hasSdk = doc.Descendants("PackageReference")
                .Any(el => string.Equals(
                    el.Attribute("Include")?.Value,
                    "Microsoft.NET.Test.Sdk",
                    StringComparison.OrdinalIgnoreCase));
            if (hasSdk) return true;
        }
        catch { /* fall through */ }

        return false;
    }

    // ──────────────────────────────────────────────────────────────────────────
    // Path helpers (pure, no filesystem)
    // ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Normalizes a csproj path to a stable, separator- and dot-segment-resolved key
    /// for case-insensitive comparison. Works for both Windows and POSIX paths.
    /// </summary>
    public static string NormalizeCsprojKey(string path)
        => NormalizePath(path.Replace('\\', '/'));

    /// <summary>
    /// Resolves a <c>ProjectReference</c> <paramref name="include"/> (a relative path)
    /// against the owning csproj path, returning a normalized <c>/</c>-separated path
    /// comparable to <see cref="NormalizeCsprojKey"/>.
    /// </summary>
    public static string ResolveProjectReferencePath(string ownerCsprojPath, string include)
    {
        var owner = ownerCsprojPath.Replace('\\', '/');
        var lastSlash = owner.LastIndexOf('/');
        var ownerDir = lastSlash >= 0 ? owner[..lastSlash] : "";
        var combined = ownerDir.Length == 0
            ? include.Replace('\\', '/')
            : ownerDir + "/" + include.Replace('\\', '/');
        return NormalizePath(combined);
    }

    // ──────────────────────────────────────────────────────────────────────────
    // Solution file parsers (.sln and .slnx)
    // ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Extracts (relativeCsprojPath, solutionFolder) pairs from a classic .sln text.
    /// </summary>
    public static IEnumerable<(string RelativePath, string? SolutionFolder)> ReadSlnProjects(string slnText)
    {
        // Track solution folders: GUID → name
        var folders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var projects = new List<(string Guid, string RelativePath)>();

        foreach (var line in slnText.Split('\n'))
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith("Project(", StringComparison.OrdinalIgnoreCase)) continue;

            // Project("{TYPE-GUID}") = "Name", "RelPath", "{PROJECT-GUID}"
            var parts = trimmed.Split('"');
            if (parts.Length < 7) continue;

            var typeGuid = parts[1];
            var name = parts[3];
            var path = parts[5];
            var projGuid = parts[7];

            // Solution folder type GUID
            if (string.Equals(typeGuid, "{2150E333-8FDC-42A3-9474-1A3956D46DE8}", StringComparison.OrdinalIgnoreCase))
            {
                folders[projGuid] = name;
                continue;
            }

            if (path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                projects.Add((projGuid, path.Replace('\\', '/')));
        }

        // Parse nested projects section for folder assignment
        var nestedMap = ReadSlnNestedProjects(slnText);

        foreach (var (guid, path) in projects)
        {
            string? folder = null;
            if (nestedMap.TryGetValue(guid, out var parentGuid) && folders.TryGetValue(parentGuid, out var folderName))
                folder = folderName;
            yield return (path, folder);
        }
    }

    /// <summary>
    /// Extracts (relativeCsprojPath, solutionFolder) pairs from an XML .slnx text.
    /// </summary>
    public static IEnumerable<(string RelativePath, string? SolutionFolder)> ReadSlnxProjects(string slnxText)
    {
        XDocument doc;
        try { doc = XDocument.Parse(slnxText); }
        catch { yield break; }

        foreach (var folder in doc.Descendants("Folder"))
        {
            var folderName = folder.Attribute("Name")?.Value;
            foreach (var proj in folder.Elements("Project"))
            {
                var path = proj.Attribute("Path")?.Value;
                if (!string.IsNullOrEmpty(path) && path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                    yield return (path.Replace('\\', '/'), folderName);
            }
        }

        // Projects at root level (not in any folder)
        var root = doc.Root;
        if (root is null) yield break;
        foreach (var proj in root.Elements("Project"))
        {
            var path = proj.Attribute("Path")?.Value;
            if (!string.IsNullOrEmpty(path) && path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                yield return (path.Replace('\\', '/'), null);
        }
    }

    // ──────────────────────────────────────────────────────────────────────────
    // Glob expansion helpers
    // ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Expands a glob-style ProjectReference Include (e.g. <c>..\*.Contracts\*.csproj</c>)
    /// into absolute paths by walking segments recursively.
    /// Returns absolute csproj paths; non-matching globs yield an empty enumerable.
    /// </summary>
    public static IEnumerable<string> ExpandGlobProjectReference(string ownerCsprojAbsPath, string include)
    {
        var ownerDir = Path.GetDirectoryName(Path.GetFullPath(ownerCsprojAbsPath)) ?? "";
        var segments = include.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return ExpandSegmented(ownerDir, segments);
    }

    // ──────────────────────────────────────────────────────────────────────────
    // Private helpers
    // ──────────────────────────────────────────────────────────────────────────

    private static bool ContainsTestSegment(string pathOrName)
        => pathOrName.Contains("test", StringComparison.OrdinalIgnoreCase)
        || pathOrName.Contains("tests", StringComparison.OrdinalIgnoreCase)
        || pathOrName.Contains(".Tests", StringComparison.OrdinalIgnoreCase)
        || pathOrName.Contains(".Specs", StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, string> ReadSlnNestedProjects(string slnText)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var inSection = false;

        foreach (var line in slnText.Split('\n'))
        {
            var t = line.Trim();
            if (t.StartsWith("GlobalSection(NestedProjects)", StringComparison.OrdinalIgnoreCase)) { inSection = true; continue; }
            if (inSection && t.StartsWith("EndGlobalSection", StringComparison.OrdinalIgnoreCase)) break;
            if (!inSection) continue;

            // {child} = {parent}
            var parts = t.Split('=');
            if (parts.Length != 2) continue;
            map[parts[0].Trim()] = parts[1].Trim();
        }

        return map;
    }

    private static string NormalizePath(string path)
    {
        var stack = new List<string>();
        foreach (var seg in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (seg == ".") continue;
            if (seg == "..")
            {
                if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
            }
            else
            {
                stack.Add(seg);
            }
        }
        return string.Join('/', stack);
    }

    private static IEnumerable<string> ExpandSegmented(string baseDir, string[] segments)
    {
        if (segments.Length == 0) yield break;

        var head = segments[0];
        var rest = segments[1..];

        if (rest.Length == 0)
        {
            foreach (var f in SafeGetFiles(baseDir, head))
                yield return f;
            yield break;
        }

        if (head == "..")
        {
            var parent = Path.GetDirectoryName(baseDir);
            if (parent is not null)
                foreach (var r in ExpandSegmented(parent, rest)) yield return r;
        }
        else if (head.Contains('*') || head.Contains('?'))
        {
            foreach (var d in SafeGetDirectories(baseDir, head))
                foreach (var r in ExpandSegmented(d, rest)) yield return r;
        }
        else
        {
            var next = Path.Combine(baseDir, head);
            foreach (var r in ExpandSegmented(next, rest)) yield return r;
        }
    }

    private static IEnumerable<string> SafeGetFiles(string dir, string pattern)
    {
        try { return Directory.Exists(dir) ? Directory.GetFiles(dir, pattern) : []; }
        catch { return []; }
    }

    private static IEnumerable<string> SafeGetDirectories(string dir, string pattern)
    {
        try { return Directory.Exists(dir) ? Directory.GetDirectories(dir, pattern) : []; }
        catch { return []; }
    }
}
