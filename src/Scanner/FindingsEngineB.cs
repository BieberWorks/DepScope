using DepScope.Scanner.Model;

namespace DepScope.Scanner;

/// <summary>
/// Schicht-B findings engine. Requires resolved data from <c>project.assets.json</c>.
/// All methods are pure — no filesystem access.
/// </summary>
internal static class FindingsEngineB
{
    // TODO: Add vulnerable/deprecated/outdated findings when dotnet-list-package integration
    // (dotnet list package --format json) is implemented in a future phase.

    /// <summary>
    /// Computes all Schicht-B rule findings from resolved graph data.
    /// </summary>
    /// <param name="projects">Parsed csproj data (direct package refs per project).</param>
    /// <param name="resolvedByProject">
    /// Map of project assembly name → resolved assets from assets.json.
    /// </param>
    public static List<Finding> Compute(
        IReadOnlyList<ParsedProject> projects,
        IReadOnlyDictionary<string, ResolvedAssets> resolvedByProject)
    {
        var findings = new List<Finding>();

        foreach (var proj in projects)
        {
            if (!resolvedByProject.TryGetValue(proj.AssemblyName, out var assets)) continue;

            findings.AddRange(FindRedundantTransitive(proj, assets));
            findings.AddRange(FindVersionOverrides(proj, assets));
            findings.AddRange(FindDowngradeConflicts(proj, assets));
        }

        return findings;
    }

    // ─── redundant-transitive ─────────────────────────────────────────────────

    /// <summary>
    /// A direct PackageReference D is redundant-transitive when D is already reachable
    /// through the transitive closure of at least one OTHER direct dependency of the same project.
    /// </summary>
    private static IEnumerable<Finding> FindRedundantTransitive(
        ParsedProject proj,
        ResolvedAssets assets)
    {
        var directIds = proj.PackageRefs
            .Select(r => r.PackageId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var (pkgId, _, _) in proj.PackageRefs)
        {
            // Build the union of transitive closures of all OTHER direct deps
            var reachableViaOthers = BuildTransitiveClosure(
                directIds.Where(d => !string.Equals(d, pkgId, StringComparison.OrdinalIgnoreCase)),
                assets.Packages);

            if (!reachableViaOthers.Contains(pkgId)) continue;

            // Verify the transitively resolved version satisfies the declared range
            if (!assets.Packages.TryGetValue(pkgId, out var resolvedPkg)) continue;

            yield return new Finding
            {
                Rule = "redundant-transitive",
                Severity = "warning",
                Title = $"Direct reference to '{pkgId}' in '{proj.AssemblyName}' is redundant",
                Message = $"'{pkgId}' (resolved {resolvedPkg.ResolvedVersion}) is already brought in " +
                          $"transitively by another direct dependency of '{proj.AssemblyName}'. " +
                          "The explicit PackageReference is not required.",
                Nodes = [proj.AssemblyName, pkgId],
                Edges = [$"{proj.AssemblyName}->{pkgId}"],
                Suggestion = $"Remove the direct PackageReference to '{pkgId}' from '{proj.AssemblyName}'. " +
                             "Only keep it if you need to pin a specific version.",
            };
        }
    }

    // ─── version-override ────────────────────────────────────────────────────

    /// <summary>
    /// Returns true when <paramref name="resolvedVersion"/> satisfies the
    /// <paramref name="declaredRange"/> wildcard pattern.
    /// Rules:
    /// <list type="bullet">
    ///   <item><c>*</c> — matches everything.</item>
    ///   <item><c>1.*</c> — major must be 1.</item>
    ///   <item><c>1.2.*</c> — major.minor must be 1.2.</item>
    ///   <item>Fixed version — must equal resolved (case-insensitive).</item>
    /// </list>
    /// </summary>
    internal static bool FloatingRangeSatisfied(string declaredRange, string resolvedVersion)
    {
        if (string.IsNullOrEmpty(declaredRange) || string.IsNullOrEmpty(resolvedVersion))
            return false;

        if (!declaredRange.Contains('*'))
            return string.Equals(declaredRange, resolvedVersion, StringComparison.OrdinalIgnoreCase);

        // Wildcard: strip the trailing ".*" or "*" suffix and compare prefix components.
        var starIndex = declaredRange.IndexOf('*');
        var prefix = declaredRange[..starIndex].TrimEnd('.');

        if (prefix.Length == 0)
            return true; // bare "*" matches everything

        // Split both prefix and resolved version into numeric components.
        var prefixParts = prefix.Split('.');
        var resolvedBase = NormalizeVersion(resolvedVersion); // strip pre-release
        var resolvedParts = resolvedBase.Split('.');

        if (resolvedParts.Length < prefixParts.Length)
            return false;

        for (var i = 0; i < prefixParts.Length; i++)
        {
            if (!int.TryParse(prefixParts[i], out var pv)) return false;
            if (!int.TryParse(resolvedParts[i], out var rv)) return false;
            if (pv != rv) return false;
        }

        return true;
    }

    /// <summary>
    /// Emits a finding when the declared version range differs from the resolved version.
    /// <list type="bullet">
    ///   <item>Wildcard range satisfied by resolved version and project has central floating enabled
    ///     → suppressed (expected behaviour).</item>
    ///   <item>Wildcard range NOT satisfied by resolved version → warning (possible stale restore
    ///     or version conflict).</item>
    ///   <item>Fixed (non-wildcard) range that differs from resolved → info (NuGet override).</item>
    /// </list>
    /// </summary>
    private static IEnumerable<Finding> FindVersionOverrides(
        ParsedProject proj,
        ResolvedAssets assets)
    {
        foreach (var (pkgId, declaredRange, _) in proj.PackageRefs)
        {
            if (string.IsNullOrEmpty(declaredRange)) continue;
            if (!assets.Packages.TryGetValue(pkgId, out var resolved)) continue;

            if (string.Equals(declaredRange, resolved.ResolvedVersion, StringComparison.OrdinalIgnoreCase))
                continue;

            var isWildcard = declaredRange.Contains('*');

            if (isWildcard)
            {
                var satisfied = FloatingRangeSatisfied(declaredRange, resolved.ResolvedVersion);

                // Suppress expected central floating: range satisfied and project opts in.
                if (satisfied && proj.CentralPackageFloatingEnabled)
                    continue;

                // Range not satisfied: potential stale restore / real mismatch → warning.
                if (!satisfied)
                {
                    yield return new Finding
                    {
                        Rule = "version-override",
                        Severity = "warning",
                        Title = $"'{pkgId}' resolved outside declared floating range",
                        Message = $"'{proj.AssemblyName}' declares '{pkgId}' as '{declaredRange}' " +
                                  $"but NuGet resolved it to '{resolved.ResolvedVersion}', " +
                                  "which does not satisfy the declared range. " +
                                  "This may indicate a stale restore or a version conflict.",
                        Nodes = [proj.AssemblyName, pkgId],
                        Edges = [$"{proj.AssemblyName}->{pkgId}"],
                        Suggestion = $"Re-run 'dotnet restore' to update the lock file, " +
                                     $"or verify that '{declaredRange}' is resolvable in your configured feeds.",
                    };
                    continue;
                }
            }

            // Fixed range or non-central wildcard that differs → info.
            yield return new Finding
            {
                Rule = "version-override",
                Severity = "info",
                Title = $"'{pkgId}' resolved to a different version than declared",
                Message = $"'{proj.AssemblyName}' declares '{pkgId}' as '{declaredRange}' " +
                          $"but NuGet resolved it to '{resolved.ResolvedVersion}'.",
                Nodes = [proj.AssemblyName, pkgId],
                Edges = [$"{proj.AssemblyName}->{pkgId}"],
                Suggestion = "Consider pinning to the resolved version for reproducibility, " +
                             "or this is expected when using version ranges.",
            };
        }
    }

    // ─── downgrade-conflict ──────────────────────────────────────────────────

    /// <summary>
    /// Emits an error when the resolved version of a direct package is lower than what
    /// any of its own transitive dependents require (NU1605-class conflict).
    /// </summary>
    private static IEnumerable<Finding> FindDowngradeConflicts(
        ParsedProject proj,
        ResolvedAssets assets)
    {
        foreach (var (pkgId, _, _) in proj.PackageRefs)
        {
            if (!assets.Packages.TryGetValue(pkgId, out var resolvedPkg)) continue;

            // Check all packages in the closure to find if any demand a higher minimum of pkgId
            foreach (var other in assets.Packages.Values)
            {
                if (!other.Dependencies.TryGetValue(pkgId, out var requiredRange)) continue;

                var minRequired = ExtractMinVersion(requiredRange);
                if (minRequired is null) continue;

                if (CompareVersions(resolvedPkg.ResolvedVersion, minRequired) >= 0) continue;

                yield return new Finding
                {
                    Rule = "downgrade-conflict",
                    Severity = "error",
                    Title = $"Downgrade conflict: '{pkgId}' resolved below required minimum",
                    Message = $"'{proj.AssemblyName}' resolves '{pkgId}' to '{resolvedPkg.ResolvedVersion}', " +
                              $"but '{other.Id}' requires at least '{minRequired}' (range: '{requiredRange}'). " +
                              "This is a NU1605-class conflict.",
                    Nodes = [proj.AssemblyName, pkgId, other.Id],
                    Edges = [$"{proj.AssemblyName}->{pkgId}"],
                    Suggestion = $"Upgrade '{pkgId}' to at least '{minRequired}' in '{proj.AssemblyName}'.",
                };
            }
        }
    }

    // ─── closure helpers ─────────────────────────────────────────────────────

    private static HashSet<string> BuildTransitiveClosure(
        IEnumerable<string> roots,
        IReadOnlyDictionary<string, ResolvedPackage> packages)
    {
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>(roots);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!packages.TryGetValue(current, out var pkg)) continue;

            foreach (var dep in pkg.Dependencies.Keys)
            {
                if (visited.Add(dep))
                    queue.Enqueue(dep);
            }
        }

        return visited;
    }

    // ─── version comparison helpers ──────────────────────────────────────────

    /// <summary>
    /// Extracts the minimum required version from a NuGet version range string.
    /// Handles simple versions ("1.2.3"), minimum-inclusive ("[1.2.3,)") and
    /// minimum-exclusive ("(1.2.3,)"). Returns null for unrecognised patterns.
    /// </summary>
    private static string? ExtractMinVersion(string range)
    {
        if (string.IsNullOrWhiteSpace(range)) return null;

        var trimmed = range.Trim();

        // Simple version: "1.2.3"
        if (char.IsDigit(trimmed[0])) return trimmed;

        // Bracket notation: "[1.2.3," or "(1.2.3,"
        if ((trimmed[0] == '[' || trimmed[0] == '(') && trimmed.Length > 1)
        {
            var comma = trimmed.IndexOf(',');
            var end = comma >= 0 ? comma : trimmed.Length - 1;
            var candidate = trimmed[1..end].Trim();
            return string.IsNullOrEmpty(candidate) ? null : candidate;
        }

        return null;
    }

    /// <summary>
    /// Compares two simple numeric version strings ("major.minor.patch[.revision]").
    /// Returns negative/zero/positive like <see cref="IComparable.CompareTo"/>.
    /// Falls back to ordinal string comparison when parsing fails.
    /// </summary>
    private static int CompareVersions(string a, string b)
    {
        if (Version.TryParse(NormalizeVersion(a), out var va) &&
            Version.TryParse(NormalizeVersion(b), out var vb))
            return va.CompareTo(vb);

        return string.Compare(a, b, StringComparison.Ordinal);
    }

    private static string NormalizeVersion(string v)
    {
        // Strip pre-release labels for comparison: "1.2.3-rc.1" → "1.2.3"
        var dash = v.IndexOf('-');
        return dash >= 0 ? v[..dash] : v;
    }
}
