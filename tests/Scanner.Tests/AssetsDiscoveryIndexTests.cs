namespace DepScope.Scanner.Tests;

public sealed class AssetsDiscoveryIndexDeriveKeyTests
{
    // ── DeriveKey: Layout A (artifacts: obj/<ProjName>/project.assets.json) ──

    [Fact]
    public void DeriveKey_ArtifactsLayout_ReturnsProjectName()
    {
        var path = @"C:\repos\myapp\artifacts\obj\Legal\project.assets.json";
        AssetsDiscoveryIndex.DeriveKey(path).ShouldBe("Legal");
    }

    [Fact]
    public void DeriveKey_ArtifactsLayout_LongProjectName()
    {
        var path = @"C:\repos\myapp\custombuild\obj\SkylineNord.WebApp.Host\project.assets.json";
        AssetsDiscoveryIndex.DeriveKey(path).ShouldBe("SkylineNord.WebApp.Host");
    }

    // ── DeriveKey: Layout B (classic: <ProjDir>/obj/project.assets.json) ────

    [Fact]
    public void DeriveKey_ClassicLayout_ReturnsProjectDirName()
    {
        var path = @"C:\repos\myapp\src\Legal\obj\project.assets.json";
        AssetsDiscoveryIndex.DeriveKey(path).ShouldBe("Legal");
    }

    [Fact]
    public void DeriveKey_ClassicLayout_NestedProject()
    {
        var path = @"C:\repos\myapp\src\SkylineNord.WebApp.Host\obj\project.assets.json";
        AssetsDiscoveryIndex.DeriveKey(path).ShouldBe("SkylineNord.WebApp.Host");
    }

    // ── DeriveKey: POSIX paths ────────────────────────────────────────────────

    [Fact]
    public void DeriveKey_PosixArtifactsLayout_ReturnsProjectName()
    {
        var path = "/home/runner/work/myapp/artifacts/obj/Legal/project.assets.json";
        AssetsDiscoveryIndex.DeriveKey(path).ShouldBe("Legal");
    }

    [Fact]
    public void DeriveKey_PosixClassicLayout_ReturnsProjectDirName()
    {
        var path = "/home/runner/work/myapp/src/Legal/obj/project.assets.json";
        AssetsDiscoveryIndex.DeriveKey(path).ShouldBe("Legal");
    }
}

public sealed class AssetsDiscoveryIndexLookupTests : IDisposable
{
    private readonly string _root;

    public AssetsDiscoveryIndexLookupTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "depscope-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* best effort */ }
    }

    [Fact]
    public void Lookup_FindsArtifactsLayoutAssets()
    {
        // Custom artifacts folder: "custombuild/obj/<ProjName>/project.assets.json"
        var assetsPath = Path.Combine(_root, "custombuild", "obj", "MyProject", "project.assets.json");
        Directory.CreateDirectory(Path.GetDirectoryName(assetsPath)!);
        File.WriteAllText(assetsPath, "{}");

        var sut = CreateSut();
        var warnings = new List<string>();

        var result = sut.Lookup("MyProject", _root, warnings);

        result.ShouldBe(assetsPath);
        warnings.ShouldBeEmpty();
    }

    [Fact]
    public void Lookup_FindsClassicLayoutAssets()
    {
        // Classic: src/<ProjDir>/obj/project.assets.json
        var assetsPath = Path.Combine(_root, "src", "AnotherProject", "obj", "project.assets.json");
        Directory.CreateDirectory(Path.GetDirectoryName(assetsPath)!);
        File.WriteAllText(assetsPath, "{}");

        var sut = CreateSut();
        var warnings = new List<string>();

        var result = sut.Lookup("AnotherProject", _root, warnings);

        result.ShouldBe(assetsPath);
        warnings.ShouldBeEmpty();
    }

    [Fact]
    public void Lookup_ReturnsNullWhenNotFound()
    {
        var sut = CreateSut();
        var warnings = new List<string>();

        var result = sut.Lookup("NonExistentProject", _root, warnings);

        result.ShouldBeNull();
    }

    [Fact]
    public void Lookup_ExcludesBinFolder()
    {
        // Place an assets.json under bin/ — it should be excluded from the index
        var excluded = Path.Combine(_root, "bin", "obj", "BinProject", "project.assets.json");
        Directory.CreateDirectory(Path.GetDirectoryName(excluded)!);
        File.WriteAllText(excluded, "{}");

        var sut = CreateSut();
        var warnings = new List<string>();

        var result = sut.Lookup("BinProject", _root, warnings);

        result.ShouldBeNull();
    }

    [Fact]
    public void Lookup_DuplicateKey_KeepsFirstAndAddsWarning()
    {
        // Two different paths map to the same key "Dup"
        var path1 = Path.Combine(_root, "a", "obj", "Dup", "project.assets.json");
        var path2 = Path.Combine(_root, "b", "obj", "Dup", "project.assets.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path1)!);
        Directory.CreateDirectory(Path.GetDirectoryName(path2)!);
        File.WriteAllText(path1, "{}");
        File.WriteAllText(path2, "{}");

        var sut = CreateSut();
        var warnings = new List<string>();

        var result = sut.Lookup("Dup", _root, warnings);

        result.ShouldNotBeNull();
        warnings.Count.ShouldBe(1);
        warnings[0].ShouldContain("Dup");
    }

    private static AssetsDiscoveryIndex CreateSut()
    {
        var logger = Microsoft.Extensions.Logging.Abstractions.NullLogger<AssetsDiscoveryIndex>.Instance;
        return new AssetsDiscoveryIndex(logger);
    }
}
