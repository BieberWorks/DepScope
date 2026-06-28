using Microsoft.Extensions.Logging;

namespace DepScope.Scanner;

/// <summary>
/// Reads csproj files from disk and produces <see cref="ParsedProject"/> records.
/// IO-layer wrapper over the pure <see cref="CsprojParser"/>.
/// </summary>
internal sealed partial class CsprojReader(ILogger<CsprojReader> logger, CpmReader cpmReader)
{
    /// <summary>
    /// Parses a single csproj file into a <see cref="ParsedProject"/>.
    /// Returns null if the file cannot be read or parsed.
    /// </summary>
    public ParsedProject? Read(string absPath, string? group)
    {
        string text;
        try { text = File.ReadAllText(absPath); }
        catch (Exception ex)
        {
            LogReadError(absPath, ex.Message);
            return null;
        }

        var name = Path.GetFileNameWithoutExtension(absPath);
        var assemblyName = CsprojParser.ReadAssemblyName(text, name);
        var outputType = CsprojParser.ReadOutputType(text);
        var targetFrameworks = CsprojParser.ReadTargetFrameworks(text);
        var isTest = CsprojParser.IsTestProject(text, absPath);

        // Resolve CPM context (version map + floating flag) for this project's directory.
        var projectDir = Path.GetDirectoryName(absPath) ?? "";
        var cpmCtx = cpmReader.GetContext(projectDir);

        // Collect all PackageReferences including duplicates for duplicate-reference finding.
        // Each entry carries (PackageId, Version, AssetType).
        // When CPM is active, a PackageReference without a Version is resolved from the CPM map.
        // A VersionOverride attribute on the element takes priority and is treated as the declared version.
        var rawRefs = CsprojParser.ReadPackageReferencesWithOverride(text).ToList();
        var pkgRefs = rawRefs
            .Select(r => (
                r.PackageId,
                Version: CpmParser.ResolveCpmVersion(r.Version, r.PackageId, cpmCtx.VersionMap),
                r.AssetType))
            .ToList();

        var projRefs = CsprojParser.ReadProjectReferences(text).ToList();

        return new ParsedProject(
            AbsPath: absPath,
            AssemblyName: assemblyName,
            Group: group,
            TargetFrameworks: targetFrameworks,
            OutputType: outputType,
            IsTest: isTest,
            PackageRefs: pkgRefs,
            ProjectRefIncludes: projRefs,
            CentralPackageFloatingEnabled: cpmCtx.FloatingEnabled);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Cannot read csproj '{Path}': {Error}")]
    private partial void LogReadError(string path, string error);
}
