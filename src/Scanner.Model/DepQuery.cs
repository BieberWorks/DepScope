namespace DepScope.Scanner.Model;

/// <summary>
/// Pure static query functions over a <see cref="DepSnapshot"/>.
/// All methods are side-effect-free and safe to call from any host (CLI, Web, tests).
/// </summary>
public static class DepQuery
{
    /// <summary>
    /// Computes the longest-path tier for every internal project node using DFS with memoisation.
    /// Tier 0 = no internal outbound project-edges; otherwise 1 + max(tier of deps).
    /// Cycle-safe: visiting-set prevents infinite recursion.
    /// </summary>
    /// <param name="nodes">All nodes from the snapshot.</param>
    /// <param name="edges">All edges from the snapshot.</param>
    /// <returns>Map from node ID to computed tier. Package nodes map to 0.</returns>
    public static Dictionary<string, int> ComputeTiers(
        IReadOnlyList<DepNode> nodes,
        IReadOnlyList<DepEdge> edges)
    {
        var internalIds = nodes
            .Where(n => n.Origin == "internal" && n.Kind == "project")
            .Select(n => n.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Build adjacency: internal project → set of internal project deps
        var adj = internalIds.ToDictionary(
            id => id,
            _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            StringComparer.OrdinalIgnoreCase);

        foreach (var edge in edges)
        {
            if (edge.Kind != "project") continue;
            if (!internalIds.Contains(edge.From) || !internalIds.Contains(edge.To)) continue;
            if (string.Equals(edge.From, edge.To, StringComparison.OrdinalIgnoreCase)) continue;
            adj[edge.From].Add(edge.To);
        }

        var memo = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        int Dfs(string id)
        {
            if (memo.TryGetValue(id, out var cached)) return cached;
            if (!visiting.Add(id)) return 0; // cycle guard

            var deps = adj.TryGetValue(id, out var set) ? set : (IEnumerable<string>)[];
            var maxDep = -1;
            foreach (var dep in deps)
            {
                var t = Dfs(dep);
                if (t > maxDep) maxDep = t;
            }

            visiting.Remove(id);
            var tier = maxDep + 1;
            memo[id] = tier;
            return tier;
        }

        foreach (var id in internalIds)
            Dfs(id);

        return memo;
    }

    /// <summary>
    /// Returns all node IDs that <paramref name="nodeId"/> transitively depends on,
    /// following only project-reference edges among internal projects.
    /// The seed node itself is NOT included.
    /// </summary>
    public static HashSet<string> TransitiveDependencies(
        DepSnapshot snapshot,
        string nodeId)
    {
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>();
        queue.Enqueue(nodeId);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var edge in snapshot.Edges)
            {
                if (!string.Equals(edge.From, current, StringComparison.OrdinalIgnoreCase)) continue;
                if (visited.Add(edge.To))
                    queue.Enqueue(edge.To);
            }
        }

        visited.Remove(nodeId);
        return visited;
    }

    /// <summary>
    /// Returns all node IDs that directly or transitively depend on <paramref name="nodeId"/>
    /// (reverse impact — what breaks on a breaking change).
    /// The seed node itself is NOT included.
    /// </summary>
    public static HashSet<string> ReverseImpact(DepSnapshot snapshot, string nodeId)
    {
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>();
        queue.Enqueue(nodeId);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var edge in snapshot.Edges)
            {
                if (!string.Equals(edge.To, current, StringComparison.OrdinalIgnoreCase)) continue;
                if (visited.Add(edge.From))
                    queue.Enqueue(edge.From);
            }
        }

        visited.Remove(nodeId);
        return visited;
    }

    /// <summary>
    /// Returns all node IDs that directly depend on <paramref name="nodeId"/> (one hop only).
    /// </summary>
    public static IEnumerable<string> DirectDependents(DepSnapshot snapshot, string nodeId)
        => snapshot.Edges
            .Where(e => string.Equals(e.To, nodeId, StringComparison.OrdinalIgnoreCase))
            .Select(e => e.From);

    /// <summary>
    /// Returns all node IDs that <paramref name="nodeId"/> directly depends on (one hop only).
    /// </summary>
    public static IEnumerable<string> DirectDependencies(DepSnapshot snapshot, string nodeId)
        => snapshot.Edges
            .Where(e => string.Equals(e.From, nodeId, StringComparison.OrdinalIgnoreCase))
            .Select(e => e.To);
}
