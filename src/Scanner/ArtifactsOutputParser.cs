using System.Xml.Linq;

namespace DepScope.Scanner;

/// <summary>
/// Stateless, IO-free helpers for reading Artifacts Output Layout settings from
/// <c>Directory.Build.props</c> files (<c>UseArtifactsOutput</c> / <c>ArtifactsPath</c>).
/// </summary>
internal static class ArtifactsOutputParser
{
    private const string UseArtifactsOutputElement = "UseArtifactsOutput";
    private const string ArtifactsPathElement = "ArtifactsPath";
    private const string MsBuildThisFileDirectory = "$(MSBuildThisFileDirectory)";

    /// <summary>
    /// Returns <c>true</c> when <c>UseArtifactsOutput</c> is set to <c>true</c> in the given props text.
    /// </summary>
    public static bool IsArtifactsOutputEnabled(string propsText)
    {
        try
        {
            var doc = XDocument.Parse(propsText);
            var value = doc.Descendants(UseArtifactsOutputElement).FirstOrDefault()?.Value;
            return string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>
    /// Reads the raw <c>ArtifactsPath</c> value from the props text (may contain MSBuild variables).
    /// Returns <c>null</c> when the element is absent or empty.
    /// </summary>
    public static string? ReadRawArtifactsPath(string propsText)
    {
        try
        {
            var doc = XDocument.Parse(propsText);
            var value = doc.Descendants(ArtifactsPathElement).FirstOrDefault()?.Value;
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        catch { return null; }
    }

    /// <summary>
    /// Resolves the effective <c>ArtifactsPath</c> for a given props file.
    /// Substitutes <c>$(MSBuildThisFileDirectory)</c> with <paramref name="propsDirectory"/>
    /// (which should include a trailing separator). Falls back to <c>&lt;propsDirectory&gt;artifacts</c>
    /// when <paramref name="rawArtifactsPath"/> is null or empty.
    /// </summary>
    public static string ResolveArtifactsPath(string? rawArtifactsPath, string propsDirectory)
    {
        if (string.IsNullOrWhiteSpace(rawArtifactsPath))
            return Path.Combine(propsDirectory, "artifacts");

        var dirWithSep = propsDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        var resolved = rawArtifactsPath.Replace(
            MsBuildThisFileDirectory, dirWithSep, StringComparison.OrdinalIgnoreCase);

        return Path.GetFullPath(resolved);
    }

    /// <summary>
    /// Builds the expected <c>project.assets.json</c> path under the Artifacts Output Layout.
    /// </summary>
    public static string BuildArtifactsAssetsPath(string artifactsPath, string projectName)
        => Path.Combine(artifactsPath, "obj", projectName, "project.assets.json");
}
