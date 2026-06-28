namespace DepScope.Scanner.Tests;

public sealed class AssetsJsonParserTests
{
    private const string MinimalAssets = """
        {
          "version": 3,
          "targets": {
            "net10.0": {
              "Newtonsoft.Json/13.0.3": {
                "type": "package",
                "dependencies": {
                  "SomeDep": "1.0.0"
                }
              },
              "SomeDep/1.0.0": {
                "type": "package",
                "dependencies": {}
              }
            }
          },
          "libraries": {}
        }
        """;

    [Fact]
    public void Parse_ValidAssets_ReturnsParsedPackages()
    {
        var result = AssetsJsonParser.Parse(MinimalAssets);

        result.ShouldNotBeNull();
        result.TargetFramework.ShouldBe("net10.0");
        result.Packages.ShouldContainKey("Newtonsoft.Json");
        result.Packages["Newtonsoft.Json"].ResolvedVersion.ShouldBe("13.0.3");
    }

    [Fact]
    public void Parse_PackageDependencies_AreLoaded()
    {
        var result = AssetsJsonParser.Parse(MinimalAssets);

        result.ShouldNotBeNull();
        result.Packages["Newtonsoft.Json"].Dependencies.ShouldContainKey("SomeDep");
    }

    [Fact]
    public void Parse_NullOrEmpty_ReturnsNull()
    {
        AssetsJsonParser.Parse(null!).ShouldBeNull();
        AssetsJsonParser.Parse("").ShouldBeNull();
        AssetsJsonParser.Parse("   ").ShouldBeNull();
    }

    [Fact]
    public void Parse_InvalidJson_ReturnsNull()
    {
        AssetsJsonParser.Parse("not json at all").ShouldBeNull();
    }

    [Fact]
    public void Parse_SelectsFirstTfm()
    {
        const string multiTfm = """
            {
              "targets": {
                "net8.0": {
                  "Pkg/1.0.0": { "type": "package" }
                },
                "net10.0": {
                  "Pkg/2.0.0": { "type": "package" }
                }
              }
            }
            """;

        var result = AssetsJsonParser.Parse(multiTfm);

        result.ShouldNotBeNull();
        // First TFM in JSON object order is net8.0
        result.TargetFramework.ShouldBe("net8.0");
        result.Packages["Pkg"].ResolvedVersion.ShouldBe("1.0.0");
    }

    [Fact]
    public void Parse_SkipsNonPackageEntries()
    {
        const string withProject = """
            {
              "targets": {
                "net10.0": {
                  "MyProject/1.0.0": { "type": "project" },
                  "Pkg/2.0.0": { "type": "package" }
                }
              }
            }
            """;

        var result = AssetsJsonParser.Parse(withProject);

        result.ShouldNotBeNull();
        result.Packages.ShouldNotContainKey("MyProject");
        result.Packages.ShouldContainKey("Pkg");
    }
}
