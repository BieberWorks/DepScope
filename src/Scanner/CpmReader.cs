using Microsoft.Extensions.Logging;

namespace DepScope.Scanner;

/// <summary>
/// Result of resolving CPM props for a given project directory.
/// </summary>
internal sealed record CpmContext(
    IReadOnlyDictionary<string, string> VersionMap,
    bool FloatingEnabled);

/// <summary>
/// IO layer for Central Package Management: walks up from a project directory to find the nearest
/// <c>Directory.Packages.props</c> and caches the resulting version map per directory.
/// </summary>
internal sealed partial class CpmReader(ILogger<CpmReader> logger)
{
    private const string PropsFileName = "Directory.Packages.props";

    // Cache: directory (absolute, normalized) → CpmContext.
    private readonly Dictionary<string, CpmContext> _cache =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Returns the CPM context applicable to the given <paramref name="projectDirectory"/>.
    /// Walks up the directory tree until <c>Directory.Packages.props</c> with CPM enabled is found.
    /// Returns an empty context when none is found.
    /// Caches results per directory to avoid repeated IO for sibling projects.
    /// </summary>
    public CpmContext GetContext(string projectDirectory)
    {
        var dir = Path.GetFullPath(projectDirectory);

        if (_cache.TryGetValue(dir, out var cached))
            return cached;

        var ctx = WalkUp(dir);
        _cache[dir] = ctx;
        return ctx;
    }

    /// <summary>
    /// Convenience accessor that returns only the version map (backwards compat).
    /// </summary>
    public IReadOnlyDictionary<string, string> GetVersionMap(string projectDirectory) =>
        GetContext(projectDirectory).VersionMap;

    private CpmContext WalkUp(string startDir)
    {
        var current = startDir;

        while (!string.IsNullOrEmpty(current))
        {
            var propsPath = Path.Combine(current, PropsFileName);
            if (File.Exists(propsPath))
            {
                var ctx = TryParse(propsPath);
                if (ctx is not null)
                    return ctx;

                // File exists but CPM disabled — stop walking, don't look further up.
                return EmptyContext;
            }

            var parent = Path.GetDirectoryName(current);
            if (parent is null || parent == current)
                break;

            current = parent;
        }

        return EmptyContext;
    }

    private CpmContext? TryParse(string propsPath)
    {
        string text;
        try { text = File.ReadAllText(propsPath); }
        catch (Exception ex)
        {
            LogReadError(propsPath, ex.Message);
            return null;
        }

        if (!CpmParser.IsCpmEnabled(text))
            return null;

        var map = CpmParser.ReadPackageVersions(text);
        var floating = CpmParser.IsFloatingEnabled(text);
        LogCpmFound(propsPath, map.Count, floating);
        return new CpmContext(map, floating);
    }

    private static readonly CpmContext EmptyContext =
        new(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), false);

    [LoggerMessage(Level = LogLevel.Debug,
        Message = "CPM props found: '{Path}' ({Count} entries, floating={Floating})")]
    private partial void LogCpmFound(string path, int count, bool floating);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Cannot read CPM props '{Path}': {Error}")]
    private partial void LogReadError(string path, string error);
}
