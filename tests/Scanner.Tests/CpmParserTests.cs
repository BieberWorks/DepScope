namespace DepScope.Scanner.Tests;

public sealed class CpmParserTests
{
    private const string CpmPropsEnabled = """
        <Project>
          <PropertyGroup>
            <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
          </PropertyGroup>
          <ItemGroup>
            <PackageVersion Include="Serilog" Version="4.0.0" />
            <PackageVersion Include="MudBlazor" Version="9.*" />
            <PackageVersion Include="BieberWorks.SDK.Auth" Version="1.*" />
          </ItemGroup>
        </Project>
        """;

    private const string CpmPropsDisabled = """
        <Project>
          <PropertyGroup>
            <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>
          </PropertyGroup>
          <ItemGroup>
            <PackageVersion Include="Serilog" Version="4.0.0" />
          </ItemGroup>
        </Project>
        """;

    // ── IsCpmEnabled ─────────────────────────────────────────────────────────

    [Fact]
    public void IsCpmEnabled_ReturnsTrueWhenEnabled()
        => CpmParser.IsCpmEnabled(CpmPropsEnabled).ShouldBeTrue();

    [Fact]
    public void IsCpmEnabled_ReturnsFalseWhenDisabled()
        => CpmParser.IsCpmEnabled(CpmPropsDisabled).ShouldBeFalse();

    [Fact]
    public void IsCpmEnabled_ReturnsFalseForEmptyXml()
        => CpmParser.IsCpmEnabled("<Project />").ShouldBeFalse();

    // ── ReadPackageVersions ───────────────────────────────────────────────────

    [Fact]
    public void ReadPackageVersions_ParsesAllEntries()
    {
        var map = CpmParser.ReadPackageVersions(CpmPropsEnabled);
        map.Count.ShouldBe(3);
        map["Serilog"].ShouldBe("4.0.0");
        map["MudBlazor"].ShouldBe("9.*");
        map["BieberWorks.SDK.Auth"].ShouldBe("1.*");
    }

    [Fact]
    public void ReadPackageVersions_ReturnsEmptyWhenCpmDisabled()
    {
        var map = CpmParser.ReadPackageVersions(CpmPropsDisabled);
        map.ShouldBeEmpty();
    }

    [Fact]
    public void ReadPackageVersions_IsCaseInsensitive()
    {
        var map = CpmParser.ReadPackageVersions(CpmPropsEnabled);
        map["serilog"].ShouldBe("4.0.0");
        map["MUDBLAZOR"].ShouldBe("9.*");
    }

    // ── ResolveCpmVersion ─────────────────────────────────────────────────────

    [Fact]
    public void ResolveCpmVersion_ReturnsInlineVersionWhenPresent()
    {
        var map = CpmParser.ReadPackageVersions(CpmPropsEnabled);
        var result = CpmParser.ResolveCpmVersion("3.0.0", "Serilog", map);
        result.ShouldBe("3.0.0");
    }

    [Fact]
    public void ResolveCpmVersion_ResolvesFromCpmWhenVersionAbsent()
    {
        var map = CpmParser.ReadPackageVersions(CpmPropsEnabled);
        var result = CpmParser.ResolveCpmVersion("", "Serilog", map);
        result.ShouldBe("4.0.0");
    }

    [Fact]
    public void ResolveCpmVersion_ReturnsEmptyWhenNotInMap()
    {
        var map = CpmParser.ReadPackageVersions(CpmPropsEnabled);
        var result = CpmParser.ResolveCpmVersion("", "SomeUnknownPackage", map);
        result.ShouldBe("");
    }

    // ── ReadPackageReferencesWithOverride ─────────────────────────────────────

    [Fact]
    public void ReadPackageReferencesWithOverride_PrefersVersionOverride()
    {
        const string csproj = """
            <Project>
              <ItemGroup>
                <PackageReference Include="Serilog" VersionOverride="3.5.0" />
              </ItemGroup>
            </Project>
            """;

        var refs = CsprojParser.ReadPackageReferencesWithOverride(csproj).ToList();
        refs.ShouldHaveSingleItem();
        refs[0].Version.ShouldBe("3.5.0");
    }

    [Fact]
    public void ReadPackageReferencesWithOverride_ReturnsEmptyVersionWhenNeitherSet()
    {
        const string csproj = """
            <Project>
              <ItemGroup>
                <PackageReference Include="Serilog" />
              </ItemGroup>
            </Project>
            """;

        var refs = CsprojParser.ReadPackageReferencesWithOverride(csproj).ToList();
        refs.ShouldHaveSingleItem();
        refs[0].Version.ShouldBe("");
    }

    // ── Integration: CPM map fills in version for versionless PackageReference ──

    [Fact]
    public void ResolveCpmVersion_WildcardVersionPassedThrough()
    {
        var map = CpmParser.ReadPackageVersions(CpmPropsEnabled);
        var result = CpmParser.ResolveCpmVersion("", "MudBlazor", map);
        result.ShouldBe("9.*");
    }
}
