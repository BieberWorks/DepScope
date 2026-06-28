using System.CommandLine;
using DepScope.Scanner;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

// Root command
var root = new RootCommand("DepScope — .NET solution dependency graph scanner");

// scan sub-command
var pathArg = new Argument<string>("path", "Path to .sln, .slnx, or a directory containing .csproj files");
var outputOpt = new Option<string>(["--output", "-o"], () => "depscope.json", "Output JSON file path");
var firstPartyOpt = new Option<string[]>("--firstparty", () => ["BieberWorks."], "Package ID prefix(es) treated as first-party (repeatable)") { AllowMultipleArgumentsPerToken = false };
var recurseOpt = new Option<bool>("--recurse", () => false, "Force recursive folder scan (implicit when path is a directory)");
var verboseOpt = new Option<bool>(["--verbose", "-v"], () => false, "Enable verbose logging");

var scanCmd = new Command("scan", "Scan a .NET solution or folder and emit depscope.json")
{
    pathArg, outputOpt, firstPartyOpt, recurseOpt, verboseOpt
};

scanCmd.SetHandler((path, output, firstParty, recurse, verbose) =>
{
    var services = new ServiceCollection();
    services.AddLogging(b =>
    {
        b.AddConsole();
        b.SetMinimumLevel(verbose ? LogLevel.Debug : LogLevel.Information);
    });
    services.AddSingleton<CpmReader>();
    services.AddSingleton<CsprojReader>();
    services.AddSingleton<GraphBuilder>();
    services.AddSingleton<ArtifactsOutputReader>();
    services.AddSingleton<AssetsDiscoveryIndex>();
    services.AddSingleton<AssetsEnricher>();
    services.AddSingleton<ScanCommand>();

    using var sp = services.BuildServiceProvider();
    var cmd = sp.GetRequiredService<ScanCommand>();
    var exitCode = cmd.Execute(path, output, firstParty, recurse);
    Environment.Exit(exitCode);
}, pathArg, outputOpt, firstPartyOpt, recurseOpt, verboseOpt);

root.AddCommand(scanCmd);
return await root.InvokeAsync(args);
