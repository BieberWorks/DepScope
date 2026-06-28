namespace DepScope.Scanner;

/// <summary>
/// Intermediate representation of a parsed csproj — all data needed to build nodes and edges.
/// </summary>
internal sealed record ParsedProject(
    string AbsPath,
    string AssemblyName,
    string? Group,
    List<string> TargetFrameworks,
    string? OutputType,
    bool IsTest,
    List<(string PackageId, string Version, string AssetType)> PackageRefs,
    List<string> ProjectRefIncludes,
    bool CentralPackageFloatingEnabled = false);
