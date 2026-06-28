using Microsoft.Extensions.Logging;

namespace DepScope.Scanner;

/// <summary>
/// Builds a lazy, cached index of all <c>project.assets.json</c> files found under a scan root,
/// keyed by project name. Used as a last-resort fallback when configured or classic paths fail.
/// </summary>
internal sealed partial class AssetsDiscoveryIndex(ILogger<AssetsDiscoveryIndex> logger)
{
    private static readonly HashSet<string> ExcludedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", ".git", "node_modules", ".vs",
    };

    private Dictionary<string, string>? _index;
    private string? _indexRoot;

    /// <summary>
    /// Derives the project-name key from an assets.json path, IO-free.
    /// <list type="bullet">
    ///   <item>Layout A (artifacts): <c>…/obj/&lt;ProjName&gt;/project.assets.json</c> → <c>&lt;ProjName&gt;</c></item>
    ///   <item>Layout B (classic):   <c>…/&lt;ProjDir&gt;/obj/project.assets.json</c>   → <c>&lt;ProjDir&gt;</c></item>
    /// </list>
    /// Rule: if the immediate parent folder of the file is <c>obj</c> → key is the grandparent folder name;
    /// otherwise → key is the immediate parent folder name (which sits under <c>obj</c>).
    /// </summary>
    public static string DeriveKey(string assetsJsonPath)
    {
        var parent = Path.GetDirectoryName(assetsJsonPath)
            ?? throw new ArgumentException("Path has no parent directory.", nameof(assetsJsonPath));

        var parentName = Path.GetFileName(parent);

        if (string.Equals(parentName, "obj", StringComparison.OrdinalIgnoreCase))
        {
            // Layout B: …/ProjDir/obj/project.assets.json  → key = ProjDir name
            var grandParent = Path.GetDirectoryName(parent);
            return string.IsNullOrEmpty(grandParent)
                ? parentName
                : Path.GetFileName(grandParent) ?? parentName;
        }

        // Layout A: …/obj/ProjName/project.assets.json → key = ProjName
        return parentName;
    }

    /// <summary>
    /// Looks up an assets.json path by <paramref name="projectName"/> within <paramref name="scanRoot"/>.
    /// Builds the index lazily on the first call that actually needs it.
    /// Returns <c>null</c> when nothing is found.
    /// </summary>
    public string? Lookup(string projectName, string scanRoot, List<string> warnings)
    {
        EnsureIndex(scanRoot, warnings);
        return _index!.TryGetValue(projectName, out var path) ? path : null;
    }

    // ─── private ─────────────────────────────────────────────────────────────

    private void EnsureIndex(string scanRoot, List<string> warnings)
    {
        var root = Path.GetFullPath(scanRoot);

        if (_index is not null && string.Equals(_indexRoot, root, StringComparison.OrdinalIgnoreCase))
            return;

        _indexRoot = root;
        _index = BuildIndex(root, warnings);
        LogIndexBuilt(root, _index.Count);
    }

    private Dictionary<string, string> BuildIndex(string root, List<string> warnings)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (!Directory.Exists(root))
            return map;

        foreach (var path in EnumerateAssetsFiles(root))
        {
            var key = DeriveKey(path);

            if (map.TryGetValue(key, out var existing))
            {
                var msg = $"Discovery index: duplicate key '{key}' — keeping '{existing}', ignoring '{path}'.";
                warnings.Add(msg);
                LogDuplicateKey(key, existing, path);
                continue;
            }

            map[key] = path;
        }

        return map;
    }

    private IEnumerable<string> EnumerateAssetsFiles(string root)
    {
        var queue = new Queue<string>();
        queue.Enqueue(root);

        while (queue.Count > 0)
        {
            var dir = queue.Dequeue();

            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir, "project.assets.json"); }
            catch (Exception ex) { LogEnumerateError(dir, ex.Message); continue; }

            foreach (var f in files)
                yield return f;

            IEnumerable<string> subDirs;
            try { subDirs = Directory.EnumerateDirectories(dir); }
            catch (Exception ex) { LogEnumerateError(dir, ex.Message); continue; }

            foreach (var sub in subDirs)
            {
                var name = Path.GetFileName(sub);
                if (!ExcludedFolders.Contains(name))
                    queue.Enqueue(sub);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Debug,
        Message = "AssetsDiscoveryIndex built for '{Root}': {Count} entries.")]
    private partial void LogIndexBuilt(string root, int count);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "AssetsDiscoveryIndex duplicate key '{Key}': keeping '{Kept}', ignoring '{Ignored}'.")]
    private partial void LogDuplicateKey(string key, string kept, string ignored);

    [LoggerMessage(Level = LogLevel.Debug,
        Message = "AssetsDiscoveryIndex: cannot enumerate '{Directory}': {Error}")]
    private partial void LogEnumerateError(string directory, string error);
}
