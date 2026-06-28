namespace DepScope.Scanner.Tests;

public sealed class FindingsEngineBTests
{
    // ─── helpers ─────────────────────────────────────────────────────────────

    private static ParsedProject Project(
        string name,
        params (string PackageId, string Version)[] pkgRefs) =>
        Project(name, centralFloating: false, pkgRefs);

    private static ParsedProject Project(
        string name,
        bool centralFloating,
        params (string PackageId, string Version)[] pkgRefs) =>
        new(
            AbsPath: $"C:/fake/{name}/{name}.csproj",
            AssemblyName: name,
            Group: null,
            TargetFrameworks: ["net10.0"],
            OutputType: "Library",
            IsTest: false,
            PackageRefs: [.. pkgRefs.Select(r => (r.PackageId, r.Version, "compile"))],
            ProjectRefIncludes: [],
            CentralPackageFloatingEnabled: centralFloating);

    private static ResolvedAssets Assets(
        params (string Id, string Version, (string DepId, string DepRange)[] Deps)[] packages)
    {
        var dict = new Dictionary<string, ResolvedPackage>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, version, deps) in packages)
        {
            var depMap = deps.ToDictionary(
                d => d.DepId,
                d => d.DepRange,
                StringComparer.OrdinalIgnoreCase);
            dict[id] = new ResolvedPackage(id, version, depMap);
        }
        return new ResolvedAssets("net10.0", dict);
    }

    // ─── redundant-transitive ─────────────────────────────────────────────────

    [Fact]
    public void RedundantTransitive_DirectRefAlreadyCoveredByOtherDep_EmitsWarning()
    {
        // Project directly references both A and B.
        // A depends on B transitively → B is redundant as a direct ref.
        var proj = Project("MyApp", ("A", "1.0.0"), ("B", "2.0.0"));

        var resolved = new Dictionary<string, ResolvedAssets>(StringComparer.OrdinalIgnoreCase)
        {
            ["MyApp"] = Assets(
                ("A", "1.0.0", [("B", "2.0.0")]),
                ("B", "2.0.0", []))
        };

        var findings = FindingsEngineB.Compute([proj], resolved);

        findings.ShouldContain(f => f.Rule == "redundant-transitive");
        var f = findings.First(f => f.Rule == "redundant-transitive");
        f.Severity.ShouldBe("warning");
        f.Nodes.ShouldContain("B");
        f.Suggestion.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public void RedundantTransitive_NoDependencyChain_NoFinding()
    {
        var proj = Project("MyApp", ("A", "1.0.0"), ("B", "2.0.0"));

        var resolved = new Dictionary<string, ResolvedAssets>(StringComparer.OrdinalIgnoreCase)
        {
            ["MyApp"] = Assets(
                ("A", "1.0.0", []),    // A does NOT depend on B
                ("B", "2.0.0", []))
        };

        var findings = FindingsEngineB.Compute([proj], resolved);

        findings.ShouldNotContain(f => f.Rule == "redundant-transitive");
    }

    [Fact]
    public void RedundantTransitive_OnlySingleDirect_NeverRedundant()
    {
        var proj = Project("MyApp", ("A", "1.0.0"));

        var resolved = new Dictionary<string, ResolvedAssets>(StringComparer.OrdinalIgnoreCase)
        {
            ["MyApp"] = Assets(("A", "1.0.0", []))
        };

        var findings = FindingsEngineB.Compute([proj], resolved);

        findings.ShouldNotContain(f => f.Rule == "redundant-transitive");
    }

    // ─── version-override ────────────────────────────────────────────────────

    [Fact]
    public void VersionOverride_DeclaredRangeDiffersFromResolved_EmitsInfo()
    {
        var proj = Project("MyApp", ("Pkg", "9.*"));

        var resolved = new Dictionary<string, ResolvedAssets>(StringComparer.OrdinalIgnoreCase)
        {
            ["MyApp"] = Assets(("Pkg", "9.5.0", []))
        };

        var findings = FindingsEngineB.Compute([proj], resolved);

        findings.ShouldContain(f => f.Rule == "version-override");
        var f = findings.First(f => f.Rule == "version-override");
        f.Severity.ShouldBe("info");
        f.Message.ShouldContain("9.5.0");
    }

    [Fact]
    public void VersionOverride_DeclaredMatchesResolved_NoFinding()
    {
        var proj = Project("MyApp", ("Pkg", "9.5.0"));

        var resolved = new Dictionary<string, ResolvedAssets>(StringComparer.OrdinalIgnoreCase)
        {
            ["MyApp"] = Assets(("Pkg", "9.5.0", []))
        };

        var findings = FindingsEngineB.Compute([proj], resolved);

        findings.ShouldNotContain(f => f.Rule == "version-override");
    }

    // ─── downgrade-conflict ──────────────────────────────────────────────────

    [Fact]
    public void DowngradeConflict_ResolvedVersionBelowRequiredMinimum_EmitsError()
    {
        // Project directly references Pkg 1.0.0.
        // But DepX requires Pkg >= 2.0.0.
        // NuGet resolved Pkg to 1.0.0 → conflict.
        var proj = Project("MyApp", ("Pkg", "1.0.0"), ("DepX", "1.0.0"));

        var resolved = new Dictionary<string, ResolvedAssets>(StringComparer.OrdinalIgnoreCase)
        {
            ["MyApp"] = Assets(
                ("Pkg", "1.0.0", []),
                ("DepX", "1.0.0", [("Pkg", "2.0.0")]))   // DepX needs Pkg >= 2.0.0
        };

        var findings = FindingsEngineB.Compute([proj], resolved);

        findings.ShouldContain(f => f.Rule == "downgrade-conflict");
        var f = findings.First(f => f.Rule == "downgrade-conflict");
        f.Severity.ShouldBe("error");
        f.Nodes.ShouldContain("Pkg");
    }

    [Fact]
    public void DowngradeConflict_ResolvedVersionMeetsMinimum_NoFinding()
    {
        var proj = Project("MyApp", ("Pkg", "2.0.0"), ("DepX", "1.0.0"));

        var resolved = new Dictionary<string, ResolvedAssets>(StringComparer.OrdinalIgnoreCase)
        {
            ["MyApp"] = Assets(
                ("Pkg", "2.0.0", []),
                ("DepX", "1.0.0", [("Pkg", "1.0.0")]))   // DepX needs Pkg >= 1.0.0 — satisfied
        };

        var findings = FindingsEngineB.Compute([proj], resolved);

        findings.ShouldNotContain(f => f.Rule == "downgrade-conflict");
    }

    [Fact]
    public void DowngradeConflict_BracketNotation_ParsedCorrectly()
    {
        var proj = Project("MyApp", ("Pkg", "1.0.0"), ("DepX", "1.0.0"));

        var resolved = new Dictionary<string, ResolvedAssets>(StringComparer.OrdinalIgnoreCase)
        {
            ["MyApp"] = Assets(
                ("Pkg", "1.0.0", []),
                ("DepX", "1.0.0", [("Pkg", "[2.0.0,)")]))
        };

        var findings = FindingsEngineB.Compute([proj], resolved);

        findings.ShouldContain(f => f.Rule == "downgrade-conflict");
    }

    [Fact]
    public void NoResolvedData_ForProject_NoSchichtBFindings()
    {
        var proj = Project("MyApp", ("Pkg", "1.0.0"));

        // resolvedByProject is empty — assets.json was not found
        var findings = FindingsEngineB.Compute([proj], new Dictionary<string, ResolvedAssets>());

        findings.ShouldBeEmpty();
    }

    // ─── FloatingRangeSatisfied ──────────────────────────────────────────────

    [Theory]
    [InlineData("1.*", "1.2.3", true)]
    [InlineData("0.*", "0.12.0", true)]
    [InlineData("1.*", "0.21.0", false)]
    [InlineData("1.2.*", "1.2.9", true)]
    [InlineData("1.2.*", "1.3.0", false)]
    [InlineData("*", "99.99.99", true)]
    [InlineData("*", "0.0.1", true)]
    [InlineData("2.0.0", "2.0.0", true)]
    [InlineData("2.0.0", "2.1.0", false)]
    [InlineData("1.*", "1.0.0-rc.1", true)]    // pre-release with matching major
    [InlineData("2.*", "1.99.0", false)]
    public void FloatingRangeSatisfied_VariousCases(string declared, string resolved, bool expected)
    {
        FindingsEngineB.FloatingRangeSatisfied(declared, resolved).ShouldBe(expected);
    }

    // ─── version-override with central floating ──────────────────────────────

    [Fact]
    public void VersionOverride_CentralFloating_SatisfiedRange_Suppressed()
    {
        // 1.* → 1.5.0: satisfied + central floating → no finding
        var proj = Project("MyApp", centralFloating: true, ("Pkg", "1.*"));
        var resolved = new Dictionary<string, ResolvedAssets>(StringComparer.OrdinalIgnoreCase)
        {
            ["MyApp"] = Assets(("Pkg", "1.5.0", []))
        };

        var findings = FindingsEngineB.Compute([proj], resolved);

        findings.ShouldNotContain(f => f.Rule == "version-override");
    }

    [Fact]
    public void VersionOverride_CentralFloating_UnsatisfiedRange_EmitsWarning()
    {
        // 1.* → 0.21.0: range NOT satisfied → warning, even with central floating
        var proj = Project("MyApp", centralFloating: true, ("BieberWorks.SDK.Auth", "1.*"));
        var resolved = new Dictionary<string, ResolvedAssets>(StringComparer.OrdinalIgnoreCase)
        {
            ["MyApp"] = Assets(("BieberWorks.SDK.Auth", "0.21.0", []))
        };

        var findings = FindingsEngineB.Compute([proj], resolved);

        findings.ShouldContain(f => f.Rule == "version-override");
        var f = findings.First(f => f.Rule == "version-override");
        f.Severity.ShouldBe("warning");
        f.Message.ShouldContain("0.21.0");
        f.Message.ShouldContain("1.*");
    }

    [Fact]
    public void VersionOverride_NoCentralFloating_WildcardSatisfied_EmitsInfo()
    {
        // Without central floating, a satisfied wildcard still surfaces as info.
        var proj = Project("MyApp", centralFloating: false, ("Pkg", "9.*"));
        var resolved = new Dictionary<string, ResolvedAssets>(StringComparer.OrdinalIgnoreCase)
        {
            ["MyApp"] = Assets(("Pkg", "9.5.0", []))
        };

        var findings = FindingsEngineB.Compute([proj], resolved);

        findings.ShouldContain(f => f.Rule == "version-override");
        findings.First(f => f.Rule == "version-override").Severity.ShouldBe("info");
    }

    [Fact]
    public void VersionOverride_CentralFloating_ZeroStarSatisfied_Suppressed()
    {
        // 0.* → 0.12.0: satisfied + central floating → suppressed
        var proj = Project("MyApp", centralFloating: true, ("Pkg", "0.*"));
        var resolved = new Dictionary<string, ResolvedAssets>(StringComparer.OrdinalIgnoreCase)
        {
            ["MyApp"] = Assets(("Pkg", "0.12.0", []))
        };

        var findings = FindingsEngineB.Compute([proj], resolved);

        findings.ShouldNotContain(f => f.Rule == "version-override");
    }
}
