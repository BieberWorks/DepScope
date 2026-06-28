namespace DepScope.Scanner.Tests;

public sealed class ArtifactsOutputParserTests
{
    // ── IsArtifactsOutputEnabled ──────────────────────────────────────────────

    [Fact]
    public void IsArtifactsOutputEnabled_ReturnsTrueWhenEnabled()
    {
        const string props = """
            <Project>
              <PropertyGroup>
                <UseArtifactsOutput>true</UseArtifactsOutput>
                <ArtifactsPath>$(MSBuildThisFileDirectory)artifacts</ArtifactsPath>
              </PropertyGroup>
            </Project>
            """;

        ArtifactsOutputParser.IsArtifactsOutputEnabled(props).ShouldBeTrue();
    }

    [Fact]
    public void IsArtifactsOutputEnabled_ReturnsFalseWhenAbsent()
    {
        const string props = "<Project><PropertyGroup /></Project>";
        ArtifactsOutputParser.IsArtifactsOutputEnabled(props).ShouldBeFalse();
    }

    [Fact]
    public void IsArtifactsOutputEnabled_ReturnsFalseWhenSetToFalse()
    {
        const string props = """
            <Project>
              <PropertyGroup>
                <UseArtifactsOutput>false</UseArtifactsOutput>
              </PropertyGroup>
            </Project>
            """;

        ArtifactsOutputParser.IsArtifactsOutputEnabled(props).ShouldBeFalse();
    }

    // ── ReadRawArtifactsPath ──────────────────────────────────────────────────

    [Fact]
    public void ReadRawArtifactsPath_ReturnsValueWhenPresent()
    {
        const string props = """
            <Project>
              <PropertyGroup>
                <ArtifactsPath>$(MSBuildThisFileDirectory)artifacts</ArtifactsPath>
              </PropertyGroup>
            </Project>
            """;

        ArtifactsOutputParser.ReadRawArtifactsPath(props)
            .ShouldBe("$(MSBuildThisFileDirectory)artifacts");
    }

    [Fact]
    public void ReadRawArtifactsPath_ReturnsNullWhenAbsent()
    {
        const string props = "<Project><PropertyGroup /></Project>";
        ArtifactsOutputParser.ReadRawArtifactsPath(props).ShouldBeNull();
    }

    [Fact]
    public void ReadRawArtifactsPath_ReturnsNullWhenEmpty()
    {
        const string props = """
            <Project>
              <PropertyGroup>
                <ArtifactsPath></ArtifactsPath>
              </PropertyGroup>
            </Project>
            """;

        ArtifactsOutputParser.ReadRawArtifactsPath(props).ShouldBeNull();
    }

    // ── ResolveArtifactsPath ──────────────────────────────────────────────────

    [Fact]
    public void ResolveArtifactsPath_SubstitutesMsBuildThisFileDirectory()
    {
        var propsDir = @"C:\repos\myapp";
        var raw = @"$(MSBuildThisFileDirectory)artifacts";

        var result = ArtifactsOutputParser.ResolveArtifactsPath(raw, propsDir);

        result.ShouldBe(Path.GetFullPath(Path.Combine(propsDir, "artifacts")));
    }

    [Fact]
    public void ResolveArtifactsPath_UsesDefaultWhenRawIsNull()
    {
        var propsDir = @"C:\repos\myapp";

        var result = ArtifactsOutputParser.ResolveArtifactsPath(null, propsDir);

        result.ShouldBe(Path.Combine(propsDir, "artifacts"));
    }

    [Fact]
    public void ResolveArtifactsPath_UsesDefaultWhenRawIsEmpty()
    {
        var propsDir = @"C:\repos\myapp";

        var result = ArtifactsOutputParser.ResolveArtifactsPath("", propsDir);

        result.ShouldBe(Path.Combine(propsDir, "artifacts"));
    }

    [Fact]
    public void ResolveArtifactsPath_IsCaseInsensitiveForVariable()
    {
        var propsDir = @"C:\repos\myapp";
        var raw = @"$(msbuildthisfiledirectory)artifacts";

        var result = ArtifactsOutputParser.ResolveArtifactsPath(raw, propsDir);

        result.ShouldBe(Path.GetFullPath(Path.Combine(propsDir, "artifacts")));
    }

    // ── BuildArtifactsAssetsPath ──────────────────────────────────────────────

    [Fact]
    public void BuildArtifactsAssetsPath_BuildsCorrectPath()
    {
        var artifactsPath = @"C:\repos\myapp\artifacts";
        var projectName = "SkylineNord.WebApp.Host";

        var result = ArtifactsOutputParser.BuildArtifactsAssetsPath(artifactsPath, projectName);

        result.ShouldBe(Path.Combine(artifactsPath, "obj", projectName, "project.assets.json"));
    }

    [Fact]
    public void BuildArtifactsAssetsPath_UsesShortProjectName()
    {
        var artifactsPath = @"C:\repos\webapp\artifacts";
        var projectName = "Legal";

        var result = ArtifactsOutputParser.BuildArtifactsAssetsPath(artifactsPath, projectName);

        result.ShouldBe(Path.Combine(artifactsPath, "obj", "Legal", "project.assets.json"));
    }
}
