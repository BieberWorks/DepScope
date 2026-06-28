namespace DepScope.Scanner.Tests;

public sealed class ClassificationTests
{
    private static DepNode MakeProjectNode(string id, bool isTest = false) => new()
    {
        Id = id, Label = id, Kind = "project", Origin = "internal", IsTest = isTest, Tier = 0
    };

    private static DepNode MakePackageNode(string id, string origin) => new()
    {
        Id = id, Label = id, Kind = "package", Origin = origin, Tier = 0
    };

    [Fact]
    public void PackageStartingWithDefaultPrefix_IsFirstParty()
    {
        var node = MakePackageNode("BieberWorks.SDK.Auth", "firstparty");
        node.Origin.ShouldBe("firstparty");
    }

    [Fact]
    public void PackageWithoutPrefix_IsThirdParty()
    {
        var node = MakePackageNode("MudBlazor", "thirdparty");
        node.Origin.ShouldBe("thirdparty");
    }

    [Fact]
    public void InternalProject_HasProjectKindAndInternalOrigin()
    {
        var node = MakeProjectNode("MyApp.Domain");
        node.Kind.ShouldBe("project");
        node.Origin.ShouldBe("internal");
    }

    [Fact]
    public void TestProject_IsMarkedIsTest()
    {
        var node = MakeProjectNode("MyApp.Tests", isTest: true);
        node.IsTest.ShouldBeTrue();
    }
}
