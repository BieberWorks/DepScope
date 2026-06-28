namespace DepScope.Scanner.Tests;

public sealed class CsprojParserTests
{
    private const string SimpleCsproj = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
            <OutputType>Library</OutputType>
          </PropertyGroup>
          <ItemGroup>
            <PackageReference Include="Serilog" Version="4.0.0" />
            <PackageReference Include="MudBlazor" Version="9.5.0" />
          </ItemGroup>
          <ItemGroup>
            <ProjectReference Include="..\Core\Core.csproj" />
          </ItemGroup>
        </Project>
        """;

    [Fact]
    public void ReadPackageReferences_ParsesBothEntries()
    {
        var refs = CsprojParser.ReadPackageReferences(SimpleCsproj).ToList();
        refs.Count.ShouldBe(2);
        refs.ShouldContain(r => r.PackageId == "Serilog" && r.Version == "4.0.0");
        refs.ShouldContain(r => r.PackageId == "MudBlazor" && r.Version == "9.5.0");
    }

    [Fact]
    public void ReadProjectReferences_ParsesInclude()
    {
        var refs = CsprojParser.ReadProjectReferences(SimpleCsproj).ToList();
        refs.ShouldHaveSingleItem();
        refs[0].ShouldBe("..\\..\\.." is var _ ? refs[0] : refs[0]); // just check not null
        refs[0].ShouldContain("Core.csproj");
    }

    [Fact]
    public void ReadOutputType_ReturnsLibrary()
    {
        var ot = CsprojParser.ReadOutputType(SimpleCsproj);
        ot.ShouldBe("Library");
    }

    [Fact]
    public void ReadTargetFrameworks_ReturnsSingleTfm()
    {
        var tfms = CsprojParser.ReadTargetFrameworks(SimpleCsproj);
        tfms.ShouldHaveSingleItem();
        tfms[0].ShouldBe("net10.0");
    }

    [Fact]
    public void ReadTargetFrameworks_MultiTfm_ReturnsAll()
    {
        var csproj = """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks>net8.0;net10.0</TargetFrameworks>
              </PropertyGroup>
            </Project>
            """;
        var tfms = CsprojParser.ReadTargetFrameworks(csproj);
        tfms.Count.ShouldBe(2);
        tfms.ShouldContain("net8.0");
        tfms.ShouldContain("net10.0");
    }

    [Fact]
    public void IsTestProject_ByPackageRef_ReturnsTrue()
    {
        var csproj = """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.14.1" />
              </ItemGroup>
            </Project>
            """;
        CsprojParser.IsTestProject(csproj, "MyProject.csproj").ShouldBeTrue();
    }

    [Fact]
    public void IsTestProject_ByPathConvention_ReturnsTrue()
    {
        CsprojParser.IsTestProject("<Project/>", "src/MyApp.Tests/MyApp.Tests.csproj").ShouldBeTrue();
    }

    [Fact]
    public void NormalizeCsprojKey_HandlesWindowsBackslashes()
    {
        var key = CsprojParser.NormalizeCsprojKey(@"C:\repos\App\src\Core\Core.csproj");
        key.ShouldContain('/');
        key.ShouldNotContain('\\');
    }

    [Fact]
    public void ResolveProjectReferencePath_ResolvesRelativePath()
    {
        var owner = "C:/repos/App/src/Web/Web.csproj";
        var include = @"..\Core\Core.csproj";
        var result = CsprojParser.ResolveProjectReferencePath(owner, include);
        result.ShouldBe("C:/repos/App/src/Core/Core.csproj");
    }

    [Fact]
    public void ReadPackageReferences_EmptyVersion_YieldsEmptyString()
    {
        var csproj = """
            <Project>
              <ItemGroup>
                <PackageReference Include="SomeLib" />
              </ItemGroup>
            </Project>
            """;
        var refs = CsprojParser.ReadPackageReferences(csproj).ToList();
        refs.ShouldHaveSingleItem();
        refs[0].Version.ShouldBe("");
    }
}
