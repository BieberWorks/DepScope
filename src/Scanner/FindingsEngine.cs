using DepScope.Scanner.Model;

namespace DepScope.Scanner;

/// <summary>
/// Schicht-A findings engine. Computes all rule-based findings from declared csproj data.
/// No filesystem access — works purely on nodes and edges.
/// </summary>
internal static class FindingsEngine
{
    /// <summary>
    /// Runs all Schicht-A rules and returns the full finding list.
    /// </summary>
    public static List<Finding> Compute(
        IReadOnlyList<DepNode> nodes,
        IReadOnlyList<DepEdge> edges,
        IReadOnlyList<ParsedProject> projects)
    {
        var findings = new List<Finding>();

        findings.AddRange(FindCycles(nodes, edges));
        findings.AddRange(FindVersionDivergence(edges));
        findings.AddRange(FindMixedReferences(nodes, edges));
        findings.AddRange(FindTestRefInProduction(nodes, edges));
        findings.AddRange(FindFloatingVersions(edges, projects));
        findings.AddRange(FindDuplicateReferences(projects));

        return findings;
    }

    // ─── cycle ───────────────────────────────────────────────────────────────

    private static IEnumerable<Finding> FindCycles(
        IReadOnlyList<DepNode> nodes,
        IReadOnlyList<DepEdge> edges)
    {
        // Build adjacency over internal project edges only
        var internalIds = nodes
            .Where(n => n.Kind == "project" && n.Origin == "internal")
            .Select(n => n.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var adj = internalIds.ToDictionary(
            id => id,
            _ => new List<string>(),
            StringComparer.OrdinalIgnoreCase);

        foreach (var e in edges)
        {
            if (e.Kind != "project") continue;
            if (!internalIds.Contains(e.From) || !internalIds.Contains(e.To)) continue;
            adj[e.From].Add(e.To);
        }

        // Tarjan SCC — only report SCCs with size > 1 (actual cycles)
        var sccs = TarjanScc(internalIds, adj);
        var reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var scc in sccs)
        {
            if (scc.Count < 2) continue;
            var key = string.Join(",", scc.OrderBy(s => s, StringComparer.OrdinalIgnoreCase));
            if (!reported.Add(key)) continue;

            var cycleEdges = scc
                .SelectMany(from => adj[from]
                    .Where(to => scc.Contains(to))
                    .Select(to => $"{from}->{to}"))
                .ToList();

            yield return new Finding
            {
                Rule = "cycle",
                Severity = "error",
                Title = "Circular project reference",
                Message = $"Cycle detected among: {string.Join(", ", scc.OrderBy(s => s))}",
                Nodes = [.. scc.OrderBy(s => s)],
                Edges = cycleEdges,
                Suggestion = "Break the cycle by extracting shared code into a separate project.",
            };
        }
    }

    // ─── version-divergence ──────────────────────────────────────────────────

    private static IEnumerable<Finding> FindVersionDivergence(IReadOnlyList<DepEdge> edges)
    {
        var packageEdges = edges.Where(e => e.Kind == "package" && e.Relation == "direct" && e.VersionRange is not null);
        var grouped = packageEdges
            .GroupBy(e => e.To, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Select(e => e.VersionRange).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1);

        foreach (var g in grouped)
        {
            var versions = g
                .GroupBy(e => e.VersionRange, StringComparer.OrdinalIgnoreCase)
                .Select(vg => $"{vg.Key} (in {string.Join(", ", vg.Select(e => e.From))})")
                .ToList();

            yield return new Finding
            {
                Rule = "version-divergence",
                Severity = "warning",
                Title = $"Package '{g.Key}' referenced with inconsistent versions",
                Message = $"'{g.Key}' is referenced with {versions.Count} different version ranges: {string.Join("; ", versions)}",
                Nodes = [g.Key],
                Edges = [.. g.Select(e => $"{e.From}->{e.To}")],
                Suggestion = "Align all version ranges, or use a central Directory.Packages.props.",
            };
        }
    }

    // ─── mixed-reference ─────────────────────────────────────────────────────

    private static IEnumerable<Finding> FindMixedReferences(
        IReadOnlyList<DepNode> nodes,
        IReadOnlyList<DepEdge> edges)
    {
        var internalIds = nodes
            .Where(n => n.Kind == "project" && n.Origin == "internal")
            .Select(n => n.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Package IDs that share a name (case-insensitive) with an internal project
        var mixedTargets = nodes
            .Where(n => n.Kind == "package" && internalIds.Contains(n.Id))
            .Select(n => n.Id)
            .ToList();

        foreach (var target in mixedTargets)
        {
            var projEdges = edges.Where(e => e.Kind == "project" && string.Equals(e.To, target, StringComparison.OrdinalIgnoreCase)).ToList();
            var pkgEdges = edges.Where(e => e.Kind == "package" && string.Equals(e.To, target, StringComparison.OrdinalIgnoreCase)).ToList();

            if (projEdges.Count == 0 || pkgEdges.Count == 0) continue;

            yield return new Finding
            {
                Rule = "mixed-reference",
                Severity = "warning",
                Title = $"'{target}' referenced both as project and package",
                Message = $"'{target}' is used as ProjectReference by [{string.Join(", ", projEdges.Select(e => e.From))}] and as PackageReference by [{string.Join(", ", pkgEdges.Select(e => e.From))}].",
                Nodes = [target],
                Edges = [.. projEdges.Concat(pkgEdges).Select(e => $"{e.From}->{e.To}")],
                Suggestion = "Use only ProjectReference within the same solution to avoid version drift.",
            };
        }
    }

    // ─── test-ref-in-production ──────────────────────────────────────────────

    private static IEnumerable<Finding> FindTestRefInProduction(
        IReadOnlyList<DepNode> nodes,
        IReadOnlyList<DepEdge> edges)
    {
        // Use last-wins dedup: if a node ID appears as both project and package, keep both
        // but we look up by Id — take the first match per ID for IsTest lookup
        var nodeMap = new Dictionary<string, DepNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in nodes)
            nodeMap.TryAdd(n.Id, n);

        foreach (var edge in edges.Where(e => e.Kind == "project"))
        {
            if (!nodeMap.TryGetValue(edge.From, out var fromNode)) continue;
            if (!nodeMap.TryGetValue(edge.To, out var toNode)) continue;
            if (fromNode.IsTest || !toNode.IsTest) continue;

            yield return new Finding
            {
                Rule = "test-ref-in-production",
                Severity = "warning",
                Title = $"Production project '{edge.From}' references test project '{edge.To}'",
                Message = $"Non-test project '{edge.From}' has a ProjectReference to test project '{edge.To}'. This pulls test infrastructure into production assemblies.",
                Nodes = [edge.From, edge.To],
                Edges = [$"{edge.From}->{edge.To}"],
                Suggestion = "Remove the reference or move shared code to a non-test project.",
            };
        }
    }

    // ─── floating-version ────────────────────────────────────────────────────

    private static IEnumerable<Finding> FindFloatingVersions(
        IReadOnlyList<DepEdge> edges,
        IReadOnlyList<ParsedProject> projects)
    {
        var projectMap = projects.ToDictionary(p => p.AssemblyName, StringComparer.OrdinalIgnoreCase);

        // Only DIRECT references can be "floating" — transitive edges (Schicht B) carry no
        // declared range (resolvedVersion only) and must not be flagged.
        foreach (var edge in edges.Where(e => e.Kind == "package" && e.Relation == "direct"))
        {
            var version = edge.VersionRange;
            var isWildcard = !string.IsNullOrEmpty(version) && version.Contains('*');
            var isMissing = string.IsNullOrEmpty(version);

            if (!isWildcard && !isMissing)
                continue;

            // Suppress CPM wildcards when the project has CentralPackageFloatingVersionsEnabled=true.
            // Missing versions (no version at all) are always reported.
            if (isWildcard && projectMap.TryGetValue(edge.From, out var proj) && proj.CentralPackageFloatingEnabled)
                continue;

            yield return new Finding
            {
                Rule = "floating-version",
                Severity = "info",
                Title = $"Floating version for '{edge.To}' in '{edge.From}'",
                Message = isMissing
                    ? $"PackageReference '{edge.To}' in '{edge.From}' has no version specified."
                    : $"PackageReference '{edge.To}' in '{edge.From}' uses wildcard version '{version}'.",
                Nodes = [edge.From, edge.To],
                Edges = [$"{edge.From}->{edge.To}"],
                Suggestion = "Pin to an explicit version range for reproducible builds.",
            };
        }
    }

    // ─── duplicate-reference ─────────────────────────────────────────────────

    private static IEnumerable<Finding> FindDuplicateReferences(IReadOnlyList<ParsedProject> projects)
    {
        foreach (var proj in projects)
        {
            var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var (pkgId, _, _) in proj.PackageRefs)
            {
                seen[pkgId] = seen.TryGetValue(pkgId, out var c) ? c + 1 : 1;
            }

            foreach (var (pkgId, count) in seen.Where(kv => kv.Value > 1))
            {
                yield return new Finding
                {
                    Rule = "duplicate-reference",
                    Severity = "info",
                    Title = $"Package '{pkgId}' listed {count}x in '{proj.AssemblyName}'",
                    Message = $"'{proj.AssemblyName}' declares PackageReference '{pkgId}' {count} times (possibly via conditions).",
                    Nodes = [proj.AssemblyName, pkgId],
                    Edges = [$"{proj.AssemblyName}->{pkgId}"],
                    Suggestion = "Consolidate into a single PackageReference, using conditions on child elements if needed.",
                };
            }
        }
    }

    // ─── Tarjan SCC ──────────────────────────────────────────────────────────

    private static List<List<string>> TarjanScc(
        HashSet<string> nodes,
        Dictionary<string, List<string>> adj)
    {
        var index = 0;
        var stack = new Stack<string>();
        var onStack = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var indices = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var lowlinks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var sccs = new List<List<string>>();

        void StrongConnect(string v)
        {
            indices[v] = lowlinks[v] = index++;
            stack.Push(v);
            onStack.Add(v);

            foreach (var w in adj.TryGetValue(v, out var neighbors) ? neighbors : [])
            {
                if (!indices.ContainsKey(w))
                {
                    StrongConnect(w);
                    lowlinks[v] = Math.Min(lowlinks[v], lowlinks[w]);
                }
                else if (onStack.Contains(w))
                {
                    lowlinks[v] = Math.Min(lowlinks[v], indices[w]);
                }
            }

            if (lowlinks[v] == indices[v])
            {
                var scc = new List<string>();
                string w;
                do
                {
                    w = stack.Pop();
                    onStack.Remove(w);
                    scc.Add(w);
                } while (!string.Equals(w, v, StringComparison.OrdinalIgnoreCase));
                sccs.Add(scc);
            }
        }

        foreach (var n in nodes)
            if (!indices.ContainsKey(n))
                StrongConnect(n);

        return sccs;
    }
}
