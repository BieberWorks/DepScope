namespace DepScope.Scanner.Tests;

public sealed class DepQueryTests
{
    private static DepNode ProjNode(string id) => new()
    {
        Id = id, Label = id, Kind = "project", Origin = "internal", Tier = 0
    };

    private static DepEdge ProjEdge(string from, string to) => new()
    {
        From = from, To = to, Kind = "project"
    };

    private DepSnapshot MakeSnapshot(List<DepNode> nodes, List<DepEdge> edges) => new()
    {
        Tool = new ToolInfo { Name = "Test", Version = "0.0.1" },
        GeneratedAt = "2026-01-01T00:00:00Z",
        InputMode = "folder",
        ScanRoot = "test",
        Nodes = nodes,
        Edges = edges,
    };

    [Fact]
    public void ComputeTiers_LinearChain_AssignsTiersCorrectly()
    {
        // A→B→C: A depends on B, B depends on C
        // C tier=0, B tier=1, A tier=2
        var nodes = new List<DepNode> { ProjNode("A"), ProjNode("B"), ProjNode("C") };
        var edges = new List<DepEdge> { ProjEdge("A", "B"), ProjEdge("B", "C") };

        var tiers = DepQuery.ComputeTiers(nodes, edges);

        tiers["C"].ShouldBe(0);
        tiers["B"].ShouldBe(1);
        tiers["A"].ShouldBe(2);
    }

    [Fact]
    public void ComputeTiers_CycleSafe_DoesNotThrow()
    {
        var nodes = new List<DepNode> { ProjNode("X"), ProjNode("Y") };
        var edges = new List<DepEdge> { ProjEdge("X", "Y"), ProjEdge("Y", "X") };

        Should.NotThrow(() => DepQuery.ComputeTiers(nodes, edges));
    }

    [Fact]
    public void ReverseImpact_ReturnsAllDependents()
    {
        var nodes = new List<DepNode> { ProjNode("Core"), ProjNode("App"), ProjNode("Api") };
        var edges = new List<DepEdge> { ProjEdge("App", "Core"), ProjEdge("Api", "Core") };
        var snapshot = MakeSnapshot(nodes, edges);

        var impact = DepQuery.ReverseImpact(snapshot, "Core");

        impact.ShouldContain("App");
        impact.ShouldContain("Api");
        impact.ShouldNotContain("Core");
    }

    [Fact]
    public void DirectDependencies_ReturnsOnlyDirectOuts()
    {
        var nodes = new List<DepNode> { ProjNode("A"), ProjNode("B"), ProjNode("C") };
        var edges = new List<DepEdge> { ProjEdge("A", "B"), ProjEdge("A", "C") };
        var snapshot = MakeSnapshot(nodes, edges);

        var deps = DepQuery.DirectDependencies(snapshot, "A").ToList();

        deps.ShouldContain("B");
        deps.ShouldContain("C");
        deps.Count.ShouldBe(2);
    }
}
