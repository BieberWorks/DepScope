using DepScope.Scanner.Model;
using Microsoft.Extensions.Logging;

namespace DepScope.Scanner;

/// <summary>
/// Orchestrates the full scan pipeline: resolve → parse → build → tier → findings → serialize.
/// </summary>
internal sealed partial class ScanCommand(
    CsprojReader reader,
    GraphBuilder graphBuilder,
    AssetsEnricher assetsEnricher,
    ILogger<ScanCommand> logger)
{
    private const string ToolName = "DepScope";
    private const string ToolVersion = "0.1.0";

    /// <summary>
    /// Runs a scan against the given input path and writes the snapshot JSON.
    /// </summary>
    /// <param name="inputPath">Path to .sln, .slnx, or a directory.</param>
    /// <param name="outputPath">Output file path for the JSON snapshot.</param>
    /// <param name="firstPartyPrefixes">Package prefixes treated as first-party.</param>
    /// <param name="recurse">Force recursive folder scan (ignored when input is a solution file).</param>
    public int Execute(
        string inputPath,
        string outputPath,
        IReadOnlyList<string> firstPartyPrefixes,
        bool recurse)
    {
        var absInput = Path.GetFullPath(inputPath);
        if (!File.Exists(absInput) && !Directory.Exists(absInput))
        {
            LogInputNotFound(absInput);
            return 1;
        }

        var (entries, inputMode, scanRoot) = ResolveEntries(absInput, recurse);

        if (entries.Count == 0)
        {
            LogNoCsprojFound(absInput);
            return 1;
        }

        LogScanStart(entries.Count, absInput);

        // Parse all csproj files
        var projects = new List<ParsedProject>();
        foreach (var (absPath, group) in entries)
        {
            var parsed = reader.Read(absPath, group);
            if (parsed is not null)
                projects.Add(parsed);
        }

        // Build nodes and edges
        var warnings = new List<string>();
        var (nodes, edges) = graphBuilder.Build(projects, firstPartyPrefixes, warnings);

        // Compute tiers and apply
        var tiers = DepQuery.ComputeTiers(nodes, edges);
        nodes = GraphBuilder.ApplyTiers(nodes, tiers);

        // Schicht B: enrich with resolved data from project.assets.json
        var scanRootDir = File.Exists(absInput) ? Path.GetDirectoryName(absInput) : absInput;
        var resolvedByProject = assetsEnricher.Enrich(projects, nodes, edges, firstPartyPrefixes, warnings, scanRootDir);
        var hasResolvedGraph = resolvedByProject.Count > 0;

        // Run findings (Schicht A always; Schicht B only when resolved graph available)
        var findings = FindingsEngine.Compute(nodes, edges, projects);
        if (hasResolvedGraph)
            findings.AddRange(FindingsEngineB.Compute(projects, resolvedByProject));

        // Build snapshot
        var snapshot = new DepSnapshot
        {
            Tool = new ToolInfo { Name = ToolName, Version = ToolVersion },
            GeneratedAt = DateTimeOffset.UtcNow.ToString("O"),
            InputMode = inputMode,
            ScanRoot = scanRoot,
            HasResolvedGraph = hasResolvedGraph,
            Nodes = nodes,
            Edges = edges,
            Findings = findings,
            Warnings = warnings,
        };

        SnapshotSerializer.WriteToFile(snapshot, outputPath);
        LogScanComplete(nodes.Count, edges.Count, findings.Count, outputPath);

        return 0;
    }

    private (List<(string, string?)> Entries, string InputMode, string ScanRoot) ResolveEntries(
        string absInput,
        bool recurse)
    {
        if (File.Exists(absInput))
        {
            var ext = Path.GetExtension(absInput).ToLowerInvariant();
            var scanRoot = Path.GetFileName(absInput);

            if (ext == ".slnx")
                return (SolutionResolver.ResolveFromSlnx(absInput), "solution", scanRoot);

            if (ext == ".sln")
                return (SolutionResolver.ResolveFromSln(absInput), "solution", scanRoot);

            // Single csproj
            return ([(absInput, null)], "folder", scanRoot);
        }

        // Directory
        return (SolutionResolver.ResolveFromFolder(absInput), "folder", Path.GetFileName(absInput));
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Input path not found: '{Path}'")]
    private partial void LogInputNotFound(string path);

    [LoggerMessage(Level = LogLevel.Error, Message = "No .csproj files found under '{Path}'")]
    private partial void LogNoCsprojFound(string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Scanning {Count} projects in '{Path}'")]
    private partial void LogScanStart(int count, string path);

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Done: {NodeCount} nodes, {EdgeCount} edges, {FindingCount} findings → {Output}")]
    private partial void LogScanComplete(int nodeCount, int edgeCount, int findingCount, string output);
}
