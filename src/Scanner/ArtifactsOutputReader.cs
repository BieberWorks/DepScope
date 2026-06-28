using Microsoft.Extensions.Logging;

namespace DepScope.Scanner;

/// <summary>
/// IO layer for Artifacts Output Layout detection: walks up from a project directory to find
/// the nearest <c>Directory.Build.props</c> that enables <c>UseArtifactsOutput</c>,
/// and resolves the effective <c>ArtifactsPath</c>. Results are cached per directory.
/// </summary>
internal sealed partial class ArtifactsOutputReader(ILogger<ArtifactsOutputReader> logger)
{
    private const string PropsFileName = "Directory.Build.props";

    // Cache: project directory → resolved ArtifactsPath, or null when not using artifacts output.
    private readonly Dictionary<string, string?> _cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Returns the resolved <c>ArtifactsPath</c> for the given <paramref name="projectDirectory"/>,
    /// or <c>null</c> when Artifacts Output Layout is not active.
    /// </summary>
    public string? GetArtifactsPath(string projectDirectory)
    {
        var dir = Path.GetFullPath(projectDirectory);

        if (_cache.TryGetValue(dir, out var cached))
            return cached;

        var result = WalkUp(dir);
        _cache[dir] = result;
        return result;
    }

    private string? WalkUp(string startDir)
    {
        var current = startDir;

        while (!string.IsNullOrEmpty(current))
        {
            var propsPath = Path.Combine(current, PropsFileName);
            if (File.Exists(propsPath))
            {
                var resolved = TryResolve(propsPath, current);
                if (resolved is not null)
                    return resolved;

                // Props found but UseArtifactsOutput not enabled — stop walking.
                return null;
            }

            var parent = Path.GetDirectoryName(current);
            if (parent is null || parent == current)
                break;

            current = parent;
        }

        return null;
    }

    private string? TryResolve(string propsPath, string propsDirectory)
    {
        string text;
        try { text = File.ReadAllText(propsPath); }
        catch (Exception ex)
        {
            LogReadError(propsPath, ex.Message);
            return null;
        }

        if (!ArtifactsOutputParser.IsArtifactsOutputEnabled(text))
            return null;

        var raw = ArtifactsOutputParser.ReadRawArtifactsPath(text);
        var resolved = ArtifactsOutputParser.ResolveArtifactsPath(raw, propsDirectory);
        LogArtifactsPathResolved(propsPath, resolved);
        return resolved;
    }

    [LoggerMessage(Level = LogLevel.Debug,
        Message = "ArtifactsOutput enabled via '{PropsPath}'; resolved ArtifactsPath='{ArtifactsPath}'")]
    private partial void LogArtifactsPathResolved(string propsPath, string artifactsPath);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Cannot read Directory.Build.props '{Path}': {Error}")]
    private partial void LogReadError(string path, string error);
}
