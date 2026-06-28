namespace DepScope.Scanner.Tests;

public sealed class FindingsEngineTests
{
    // ──────────────────────────────────────────────────────────────────────────
    // Helpers
    // ──────────────────────────────────────────────────────────────────────────

    private static DepNode ProjNode(string id, bool isTest = false) => new()
    {
        Id = id, Label = id, Kind = "project", Origin = "internal", IsTest = isTest, Tier = 0
    };

    private static DepNode PkgNode(string id, string origin = "thirdparty") => new()
    {
        Id = id, Label = id, Kind = "package", Origin = origin, Tier = 0
    };

    private static DepEdge ProjEdge(string from, string to) => new()
    {
        From = from, To = to, Kind = "project"
    };

    private static DepEdge PkgEdge(string from, string to, string? version = "1.0.0") => new()
    {
        From = from, To = to, Kind = "package", VersionRange = version
    };

    private static ParsedProject Project(string name, List<(string, string, string)>? pkgRefs = null) =>
        new(
            AbsPath: $"C:/fake/{name}/{name}.csproj",
            AssemblyName: name,
            Group: null,
            TargetFrameworks: ["net10.0"],
            OutputType: "Library",
            IsTest: false,
            PackageRefs: pkgRefs ?? [],
            ProjectRefIncludes: []);

    // ──────────────────────────────────────────────────────────────────────────
    // cycle
    // ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void DirectCycle_Between_TwoProjects_EmitsCycleError()
    {
        var nodes = new List<DepNode> { ProjNode("A"), ProjNode("B") };
        var edges = new List<DepEdge> { ProjEdge("A", "B"), ProjEdge("B", "A") };

        var findings = FindingsEngine.Compute(nodes, edges, []);

        findings.ShouldContain(f => f.Rule == "cycle");
        var cycleFinding = findings.First(f => f.Rule == "cycle");
        cycleFinding.Severity.ShouldBe("error");
        cycleFinding.Nodes.ShouldContain("A");
        cycleFinding.Nodes.ShouldContain("B");
    }

    [Fact]
    public void NoCycle_NoFinding()
    {
        var nodes = new List<DepNode> { ProjNode("A"), ProjNode("B"), ProjNode("C") };
        var edges = new List<DepEdge> { ProjEdge("A", "B"), ProjEdge("B", "C") };

        var findings = FindingsEngine.Compute(nodes, edges, []);

        findings.ShouldNotContain(f => f.Rule == "cycle");
    }

    [Fact]
    public void ThreeNodeCycle_EmitsOneCycleError()
    {
        var nodes = new List<DepNode> { ProjNode("X"), ProjNode("Y"), ProjNode("Z") };
        var edges = new List<DepEdge>
        {
            ProjEdge("X", "Y"), ProjEdge("Y", "Z"), ProjEdge("Z", "X")
        };

        var findings = FindingsEngine.Compute(nodes, edges, []);

        findings.Count(f => f.Rule == "cycle").ShouldBe(1);
    }

    // ──────────────────────────────────────────────────────────────────────────
    // version-divergence
    // ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void SamePackageDifferentVersions_EmitsVersionDivergenceWarning()
    {
        var nodes = new List<DepNode> { ProjNode("A"), ProjNode("B"), PkgNode("Serilog") };
        var edges = new List<DepEdge>
        {
            PkgEdge("A", "Serilog", "3.0.0"),
            PkgEdge("B", "Serilog", "4.0.0"),
        };

        var findings = FindingsEngine.Compute(nodes, edges, []);

        findings.ShouldContain(f => f.Rule == "version-divergence");
        var f = findings.First(f => f.Rule == "version-divergence");
        f.Severity.ShouldBe("warning");
        f.Nodes.ShouldContain("Serilog");
    }

    [Fact]
    public void SamePackageSameVersion_NoVersionDivergence()
    {
        var nodes = new List<DepNode> { ProjNode("A"), ProjNode("B"), PkgNode("Serilog") };
        var edges = new List<DepEdge>
        {
            PkgEdge("A", "Serilog", "3.0.0"),
            PkgEdge("B", "Serilog", "3.0.0"),
        };

        var findings = FindingsEngine.Compute(nodes, edges, []);
        findings.ShouldNotContain(f => f.Rule == "version-divergence");
    }

    // ──────────────────────────────────────────────────────────────────────────
    // test-ref-in-production
    // ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void ProductionRefToTestProject_EmitsWarning()
    {
        var nodes = new List<DepNode> { ProjNode("Prod"), ProjNode("TestHelpers", isTest: true) };
        var edges = new List<DepEdge> { ProjEdge("Prod", "TestHelpers") };

        var findings = FindingsEngine.Compute(nodes, edges, []);

        findings.ShouldContain(f => f.Rule == "test-ref-in-production");
        findings.First(f => f.Rule == "test-ref-in-production").Severity.ShouldBe("warning");
    }

    [Fact]
    public void TestRefToTestProject_NoWarning()
    {
        var nodes = new List<DepNode> { ProjNode("TestA", isTest: true), ProjNode("TestB", isTest: true) };
        var edges = new List<DepEdge> { ProjEdge("TestA", "TestB") };

        var findings = FindingsEngine.Compute(nodes, edges, []);
        findings.ShouldNotContain(f => f.Rule == "test-ref-in-production");
    }

    // ──────────────────────────────────────────────────────────────────────────
    // floating-version
    // ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void PackageWithNoVersion_EmitsFloatingVersionInfo()
    {
        var nodes = new List<DepNode> { ProjNode("A"), PkgNode("SomeLib") };
        var edges = new List<DepEdge> { PkgEdge("A", "SomeLib", "") };

        var findings = FindingsEngine.Compute(nodes, edges, []);

        findings.ShouldContain(f => f.Rule == "floating-version");
        findings.First(f => f.Rule == "floating-version").Severity.ShouldBe("info");
    }

    [Fact]
    public void PackageWithWildcard_EmitsFloatingVersionInfo()
    {
        var nodes = new List<DepNode> { ProjNode("A"), PkgNode("SomeLib") };
        var edges = new List<DepEdge> { PkgEdge("A", "SomeLib", "1.*") };

        var findings = FindingsEngine.Compute(nodes, edges, []);
        findings.ShouldContain(f => f.Rule == "floating-version");
    }

    // ──────────────────────────────────────────────────────────────────────────
    // duplicate-reference
    // ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void DuplicatePackageInSameCsproj_EmitsDuplicateReferenceInfo()
    {
        var projects = new List<ParsedProject>
        {
            Project("MyApp", pkgRefs:
            [
                ("Newtonsoft.Json", "13.0.0", "compile"),
                ("Newtonsoft.Json", "13.0.0", "compile"),
            ])
        };

        var findings = FindingsEngine.Compute([], [], projects);

        findings.ShouldContain(f => f.Rule == "duplicate-reference");
        var f = findings.First(f => f.Rule == "duplicate-reference");
        f.Severity.ShouldBe("info");
        f.Nodes.ShouldContain("Newtonsoft.Json");
    }

    // ──────────────────────────────────────────────────────────────────────────
    // mixed-reference
    // ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void AssemblyReferencedBothAsProjectAndPackage_EmitsMixedReferenceWarning()
    {
        var nodes = new List<DepNode>
        {
            ProjNode("App"),
            ProjNode("SharedLib"),   // internal project
            PkgNode("SharedLib"),    // also exists as package node (same name)
        };
        var edges = new List<DepEdge>
        {
            ProjEdge("App", "SharedLib"),  // project reference
            new() { From = "AnotherApp", To = "SharedLib", Kind = "package", VersionRange = "1.0.0" },
        };

        var findings = FindingsEngine.Compute(nodes, edges, []);

        findings.ShouldContain(f => f.Rule == "mixed-reference");
    }
}
