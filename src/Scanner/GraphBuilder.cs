using DepScope.Scanner.Model;
using Microsoft.Extensions.Logging;

namespace DepScope.Scanner;

/// <summary>
/// Builds <see cref="DepNode"/> and <see cref="DepEdge"/> lists from parsed projects.
/// </summary>
internal sealed partial class GraphBuilder(ILogger<GraphBuilder> logger)
{
    /// <summary>
    /// Classifies all projects and packages into nodes and edges.
    /// </summary>
    /// <param name="projects">All parsed projects in the scan.</param>
    /// <param name="firstPartyPrefixes">Prefixes that identify first-party packages.</param>
    /// <param name="warnings">Collector for non-fatal diagnostic messages.</param>
    public (List<DepNode> Nodes, List<DepEdge> Edges) Build(
        IReadOnlyList<ParsedProject> projects,
        IReadOnlyList<string> firstPartyPrefixes,
        List<string> warnings)
    {
        var nodes = new List<DepNode>();
        var edges = new List<DepEdge>();

        // Map normalized csproj path → assembly name for resolving ProjectReferences
        var pathToAssembly = projects.ToDictionary(
            p => CsprojParser.NormalizeCsprojKey(p.AbsPath),
            p => p.AssemblyName,
            StringComparer.OrdinalIgnoreCase);

        // Dedup package nodes by package ID
        var packageNodes = new Dictionary<string, DepNode>(StringComparer.OrdinalIgnoreCase);

        foreach (var proj in projects)
        {
            var projNode = new DepNode
            {
                Id = proj.AssemblyName,
                Label = proj.AssemblyName,
                Kind = "project",
                Origin = "internal",
                Group = proj.Group,
                TargetFrameworks = proj.TargetFrameworks,
                OutputType = proj.OutputType,
                IsTest = proj.IsTest,
                Tier = 0, // computed later by DepQuery.ComputeTiers
            };
            nodes.Add(projNode);

            // PackageReference edges
            var seenPackages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (pkgId, version, assetType) in proj.PackageRefs)
            {
                if (!seenPackages.Add(pkgId))
                {
                    // duplicate-reference: handled in FindingsEngine
                    continue;
                }

                if (!packageNodes.TryGetValue(pkgId, out var pkgNode))
                {
                    var origin = ClassifyPackage(pkgId, firstPartyPrefixes);
                    pkgNode = new DepNode
                    {
                        Id = pkgId,
                        Label = pkgId,
                        Kind = "package",
                        Origin = origin,
                        Group = origin == "firstparty" ? "First-Party" : "Third-Party",
                        Tier = 0,
                    };
                    packageNodes[pkgId] = pkgNode;
                }

                var versionRange = string.IsNullOrEmpty(version) ? null : version;
                edges.Add(new DepEdge
                {
                    From = proj.AssemblyName,
                    To = pkgId,
                    Kind = "package",
                    Relation = "direct",
                    VersionRange = versionRange,
                    AssetType = assetType,
                });
            }

            // ProjectReference edges
            foreach (var include in proj.ProjectRefIncludes)
            {
                var targetKey = include.Contains('*') || include.Contains('?')
                    ? ResolveGlobToKey(proj.AbsPath, include, pathToAssembly, warnings)
                    : CsprojParser.ResolveProjectReferencePath(proj.AbsPath, include);

                if (targetKey is null) continue;

                if (!pathToAssembly.TryGetValue(targetKey, out var targetAssembly))
                {
                    LogUnresolvedProjectRef(proj.AssemblyName, include);
                    warnings.Add($"{proj.AssemblyName}: unresolved ProjectReference '{include}'");
                    continue;
                }

                edges.Add(new DepEdge
                {
                    From = proj.AssemblyName,
                    To = targetAssembly,
                    Kind = "project",
                    Relation = "direct",
                });
            }
        }

        nodes.AddRange(packageNodes.Values);
        return (nodes, edges);
    }

    /// <summary>
    /// Applies computed tier values from <see cref="DepQuery.ComputeTiers"/> back onto nodes.
    /// Returns a new list with updated tier values (records are immutable).
    /// </summary>
    public static List<DepNode> ApplyTiers(List<DepNode> nodes, Dictionary<string, int> tiers)
    {
        var result = new List<DepNode>(nodes.Count);
        foreach (var node in nodes)
        {
            var tier = tiers.TryGetValue(node.Id, out var t) ? t : 0;
            result.Add(node with { Tier = tier });
        }
        return result;
    }

    private static string ClassifyPackage(string packageId, IReadOnlyList<string> firstPartyPrefixes)
    {
        foreach (var prefix in firstPartyPrefixes)
        {
            if (packageId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return "firstparty";
        }
        return "thirdparty";
    }

    private static string? ResolveGlobToKey(
        string ownerAbs,
        string include,
        Dictionary<string, string> pathToAssembly,
        List<string> warnings)
    {
        // For globs, expand and find first match; if multiple: emit warning, take first
        var expanded = CsprojParser.ExpandGlobProjectReference(ownerAbs, include).ToList();
        if (expanded.Count == 0) return null;
        if (expanded.Count > 1)
            warnings.Add($"{Path.GetFileName(ownerAbs)}: glob ProjectReference '{include}' matched {expanded.Count} files, using first");
        return CsprojParser.NormalizeCsprojKey(expanded[0]);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Project {Project}: unresolved ProjectReference '{Include}'")]
    private partial void LogUnresolvedProjectRef(string project, string include);
}
