using DepScope.Scanner.Model;
using Microsoft.Extensions.Logging;

namespace DepScope.Scanner;

/// <summary>
/// Enriches an existing node/edge graph with data from <c>project.assets.json</c> files.
/// Adds <c>resolvedVersion</c> to direct package edges and appends transitive edges.
/// </summary>
internal sealed partial class AssetsEnricher(
    ILogger<AssetsEnricher> logger,
    ArtifactsOutputReader artifactsOutputReader,
    AssetsDiscoveryIndex discoveryIndex)
{
    /// <summary>
    /// Enriches nodes and edges in-place and returns whether at least one assets file was found.
    /// </summary>
    /// <param name="projects">All parsed projects (provides AbsPath for locating assets.json).</param>
    /// <param name="nodes">Current node list; new package nodes are appended.</param>
    /// <param name="edges">Current edge list; resolved versions are set and transitive edges appended.</param>
    /// <param name="firstPartyPrefixes">Used to classify newly discovered transitive packages.</param>
    /// <param name="warnings">Collector for non-fatal diagnostic messages.</param>
    /// <param name="scanRoot">
    /// The directory from which the scan originates (parent of the .sln/.slnx, or the scanned folder).
    /// Used to build the discovery index lazily when the primary paths fail.
    /// </param>
    /// <returns>
    /// A map of projectAssemblyName → <see cref="ResolvedAssets"/> for use by the findings engine.
    /// </returns>
    public Dictionary<string, ResolvedAssets> Enrich(
        IReadOnlyList<ParsedProject> projects,
        List<DepNode> nodes,
        List<DepEdge> edges,
        IReadOnlyList<string> firstPartyPrefixes,
        List<string> warnings,
        string? scanRoot = null)
    {
        var resolvedByProject = new Dictionary<string, ResolvedAssets>(StringComparer.OrdinalIgnoreCase);

        // Index existing package nodes for dedup
        var packageNodes = nodes
            .Where(n => n.Kind == "package")
            .ToDictionary(n => n.Id, n => n, StringComparer.OrdinalIgnoreCase);

        // Index existing direct edges: (from, to) → edge index for mutation
        var directEdgeIndex = BuildDirectEdgeIndex(edges);

        foreach (var proj in projects)
        {
            var assetsPath = ResolveAssetsPath(proj, scanRoot, warnings);

            if (!File.Exists(assetsPath))
            {
                LogAssetsNotFound(proj.AssemblyName, assetsPath);
                continue;
            }

            string assetsJson;
            try { assetsJson = File.ReadAllText(assetsPath); }
            catch (Exception ex)
            {
                LogAssetsReadError(proj.AssemblyName, ex.Message);
                warnings.Add($"{proj.AssemblyName}: could not read project.assets.json — {ex.Message}");
                continue;
            }

            var assets = AssetsJsonParser.Parse(assetsJson);
            if (assets is null)
            {
                warnings.Add($"{proj.AssemblyName}: project.assets.json could not be parsed.");
                continue;
            }

            resolvedByProject[proj.AssemblyName] = assets;
            LogAssetsLoaded(proj.AssemblyName, assets.TargetFramework, assets.Packages.Count);

            // Set resolvedVersion on existing direct package edges
            EnrichDirectEdges(proj, assets, edges, directEdgeIndex);

            // Determine which packages are declared direct in the csproj
            var directPackageIds = proj.PackageRefs
                .Select(r => r.PackageId)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            // Add transitive edges: project → package for each transitive package
            AppendTransitiveEdges(proj.AssemblyName, assets, directPackageIds, edges, nodes, packageNodes, firstPartyPrefixes);
        }

        return resolvedByProject;
    }

    // ─── private helpers ──────────────────────────────────────────────────────

    private string ResolveAssetsPath(ParsedProject proj, string? scanRoot, List<string> warnings)
    {
        var projDir = Path.GetDirectoryName(proj.AbsPath)!;
        var projName = Path.GetFileNameWithoutExtension(proj.AbsPath);

        // (1) Props-derived artifacts path
        var artifactsPath = artifactsOutputReader.GetArtifactsPath(projDir);
        if (artifactsPath is not null)
        {
            var artifactsAssets = ArtifactsOutputParser.BuildArtifactsAssetsPath(artifactsPath, projName);
            if (File.Exists(artifactsAssets))
                return artifactsAssets;

            // (2) Classic obj/ path (fallback within artifacts-configured projects)
            var classicPath = Path.Combine(projDir, "obj", "project.assets.json");
            if (File.Exists(classicPath))
            {
                LogFallbackToClassicAssets(proj.AssemblyName, classicPath);
                return classicPath;
            }

            // (3) Discovery index fallback
            var discovered = TryDiscovery(projName, scanRoot, warnings);
            if (discovered is not null)
            {
                LogFallbackToDiscovery(proj.AssemblyName, discovered);
                return discovered;
            }

            return artifactsAssets; // return preferred path so "not found" log is meaningful
        }

        // (2) Classic obj/ path
        var classic = Path.Combine(projDir, "obj", "project.assets.json");
        if (File.Exists(classic))
            return classic;

        // (3) Discovery index fallback (replaces hard-coded 'artifacts' fallback)
        var discoveredFallback = TryDiscovery(projName, scanRoot, warnings);
        if (discoveredFallback is not null)
        {
            LogFallbackToDiscovery(proj.AssemblyName, discoveredFallback);
            return discoveredFallback;
        }

        return classic; // return classic so "not found" log is meaningful
    }

    private string? TryDiscovery(string projName, string? scanRoot, List<string> warnings)
    {
        if (string.IsNullOrEmpty(scanRoot))
            return null;

        return discoveryIndex.Lookup(projName, scanRoot, warnings);
    }

    private static Dictionary<(string From, string To), int> BuildDirectEdgeIndex(List<DepEdge> edges)
    {
        var index = new Dictionary<(string, string), int>(
            EqualityComparer<(string, string)>.Create(
                (a, b) => string.Equals(a.Item1, b.Item1, StringComparison.OrdinalIgnoreCase)
                       && string.Equals(a.Item2, b.Item2, StringComparison.OrdinalIgnoreCase),
                x => StringComparer.OrdinalIgnoreCase.GetHashCode(x.Item1)
                   ^ StringComparer.OrdinalIgnoreCase.GetHashCode(x.Item2)));

        for (var i = 0; i < edges.Count; i++)
        {
            var e = edges[i];
            if (e.Kind == "package" && e.Relation == "direct")
                index.TryAdd((e.From, e.To), i);
        }

        return index;
    }

    private static void EnrichDirectEdges(
        ParsedProject proj,
        ResolvedAssets assets,
        List<DepEdge> edges,
        Dictionary<(string From, string To), int> directEdgeIndex)
    {
        foreach (var pkg in assets.Packages)
        {
            var key = (proj.AssemblyName, pkg.Key);
            if (!directEdgeIndex.TryGetValue(key, out var idx)) continue;

            var existing = edges[idx];
            if (existing.ResolvedVersion is not null) continue; // already set

            edges[idx] = existing with { ResolvedVersion = pkg.Value.ResolvedVersion };
        }
    }

    private static void AppendTransitiveEdges(
        string projectId,
        ResolvedAssets assets,
        HashSet<string> directPackageIds,
        List<DepEdge> edges,
        List<DepNode> nodes,
        Dictionary<string, DepNode> packageNodes,
        IReadOnlyList<string> firstPartyPrefixes)
    {
        // Track which transitive edges already exist for this project to avoid dups
        var existingTo = edges
            .Where(e => string.Equals(e.From, projectId, StringComparison.OrdinalIgnoreCase)
                     && e.Kind == "package" && e.Relation == "transitive")
            .Select(e => e.To)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var pkg in assets.Packages.Values)
        {
            if (directPackageIds.Contains(pkg.Id)) continue; // direct, not transitive
            if (existingTo.Contains(pkg.Id)) continue;

            EnsurePackageNode(pkg.Id, nodes, packageNodes, firstPartyPrefixes);

            edges.Add(new DepEdge
            {
                From = projectId,
                To = pkg.Id,
                Kind = "package",
                Relation = "transitive",
                ResolvedVersion = pkg.ResolvedVersion,
            });

            existingTo.Add(pkg.Id);
        }
    }

    private static void EnsurePackageNode(
        string packageId,
        List<DepNode> nodes,
        Dictionary<string, DepNode> packageNodes,
        IReadOnlyList<string> firstPartyPrefixes)
    {
        if (packageNodes.ContainsKey(packageId)) return;

        var origin = packageId.StartsWith("BieberWorks.", StringComparison.OrdinalIgnoreCase)
            ? "firstparty" : "thirdparty";

        foreach (var prefix in firstPartyPrefixes)
        {
            if (packageId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                origin = "firstparty";
                break;
            }
        }

        var node = new DepNode
        {
            Id = packageId,
            Label = packageId,
            Kind = "package",
            Origin = origin,
            Group = origin == "firstparty" ? "First-Party" : "Third-Party",
            Tier = 0,
        };

        packageNodes[packageId] = node;
        nodes.Add(node);
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Project '{Project}': no assets.json at '{Path}'")]
    private partial void LogAssetsNotFound(string project, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Project '{Project}': failed to read assets.json — {Error}")]
    private partial void LogAssetsReadError(string project, string error);

    [LoggerMessage(Level = LogLevel.Debug,
        Message = "Project '{Project}': loaded assets.json for TFM '{Tfm}' ({Count} packages in closure)")]
    private partial void LogAssetsLoaded(string project, string tfm, int count);

    [LoggerMessage(Level = LogLevel.Debug,
        Message = "Project '{Project}': artifacts layout active but assets missing; fell back to classic '{Path}'")]
    private partial void LogFallbackToClassicAssets(string project, string path);

    [LoggerMessage(Level = LogLevel.Debug,
        Message = "Project '{Project}': primary paths not found; discovery index resolved assets at '{Path}'")]
    private partial void LogFallbackToDiscovery(string project, string path);
}
