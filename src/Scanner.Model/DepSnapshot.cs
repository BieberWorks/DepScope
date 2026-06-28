namespace DepScope.Scanner.Model;

/// <summary>
/// Root snapshot written to depscope.json.
/// POCO: only string/int/bool/lists — no enums (WASM serialization safety).
/// </summary>
public sealed record DepSnapshot
{
    /// <summary>JSON schema version. Viewer rejects incompatible versions.</summary>
    public int SchemaVersion { get; init; } = 1;

    /// <summary>Tool identity and version.</summary>
    public required ToolInfo Tool { get; init; }

    /// <summary>ISO-8601 UTC timestamp stamped by the CLI.</summary>
    public required string GeneratedAt { get; init; }

    /// <summary>"solution" or "folder".</summary>
    public required string InputMode { get; init; }

    /// <summary>Filename only (no absolute path) for privacy.</summary>
    public required string ScanRoot { get; init; }

    /// <summary>Always false in Phase 1 (assets.json not parsed yet).</summary>
    public bool HasResolvedGraph { get; init; }

    /// <summary>All project and package nodes found in the scan.</summary>
    public List<DepNode> Nodes { get; init; } = [];

    /// <summary>All dependency edges between nodes.</summary>
    public List<DepEdge> Edges { get; init; } = [];

    /// <summary>Schicht-A findings emitted by the rule engine.</summary>
    public List<Finding> Findings { get; init; } = [];

    /// <summary>Non-fatal diagnostic messages (missing versions, unresolved refs, etc.).</summary>
    public List<string> Warnings { get; init; } = [];
}

/// <summary>Tool name and version metadata.</summary>
public sealed record ToolInfo
{
    /// <summary>Tool name, always "DepScope".</summary>
    public required string Name { get; init; }

    /// <summary>Semantic version string.</summary>
    public required string Version { get; init; }
}

/// <summary>
/// A single node in the dependency graph — either an internal project or an external package.
/// </summary>
public sealed record DepNode
{
    /// <summary>
    /// Stable identifier: project assembly name for projects, package ID for packages.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>Human-readable display label (may be shortened for packages).</summary>
    public required string Label { get; init; }

    /// <summary>"project" | "package"</summary>
    public required string Kind { get; init; }

    /// <summary>"internal" | "firstparty" | "thirdparty"</summary>
    public required string Origin { get; init; }

    /// <summary>
    /// Cluster group: Solution-Folder for solution mode, relative directory for folder mode.
    /// </summary>
    public string? Group { get; init; }

    /// <summary>Target framework monikers declared in the csproj. Empty for packages.</summary>
    public List<string> TargetFrameworks { get; init; } = [];

    /// <summary>"Exe" | "Library" | null. Only set for project nodes.</summary>
    public string? OutputType { get; init; }

    /// <summary>True when the project is identified as a test project.</summary>
    public bool IsTest { get; init; }

    /// <summary>
    /// Longest-path tier computed over internal project-reference edges only.
    /// Packages always have tier 0.
    /// </summary>
    public int Tier { get; init; }
}

/// <summary>A directed dependency edge between two nodes.</summary>
public sealed record DepEdge
{
    /// <summary>Source node ID.</summary>
    public required string From { get; init; }

    /// <summary>Target node ID.</summary>
    public required string To { get; init; }

    /// <summary>"project" | "package"</summary>
    public required string Kind { get; init; }

    /// <summary>"direct" (Phase 1 always direct; transitive added in Phase 2).</summary>
    public string Relation { get; init; } = "direct";

    /// <summary>Version range as declared in csproj. Null for project edges.</summary>
    public string? VersionRange { get; init; }

    /// <summary>Resolved version from assets.json. Null in Phase 1.</summary>
    public string? ResolvedVersion { get; init; }

    /// <summary>"compile" | "analyzer" | "build". Null in Phase 1.</summary>
    public string? AssetType { get; init; }
}

/// <summary>A diagnostic finding produced by a rule in the findings engine.</summary>
public sealed record Finding
{
    /// <summary>Machine-readable rule identifier (e.g. "cycle", "version-divergence").</summary>
    public required string Rule { get; init; }

    /// <summary>"error" | "warning" | "info"</summary>
    public required string Severity { get; init; }

    /// <summary>Short human-readable title.</summary>
    public required string Title { get; init; }

    /// <summary>Detailed description of the finding.</summary>
    public required string Message { get; init; }

    /// <summary>Node IDs involved in this finding.</summary>
    public List<string> Nodes { get; init; } = [];

    /// <summary>Edge keys ("from->to") involved in this finding.</summary>
    public List<string> Edges { get; init; } = [];

    /// <summary>Optional actionable suggestion for the developer.</summary>
    public string? Suggestion { get; init; }
}
