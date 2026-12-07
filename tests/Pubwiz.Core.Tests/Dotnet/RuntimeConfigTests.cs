using Pubwiz.Core.Dotnet;
using Pubwiz.Core.Tests.TestHelpers;

namespace Pubwiz.Core.Tests.Dotnet;

public sealed class RuntimeConfigTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    [Fact]
    public void Parse_ReadsTheFrameworkOfAConsoleApp()
    {
        const string json = """
            {
              "runtimeOptions": {
                "tfm": "net11.0",
                "framework": { "name": "Microsoft.NETCore.App", "version": "11.0.0" }
              }
            }
            """;

        Assert.Equal(new RuntimeConfig(11, IsSelfContained: false), RuntimeConfig.Parse(json));
    }

    [Fact]
    public void Parse_ReadsTheFrameworksOfAWebApp()
    {
        // ASP.NET Core apps reference both shared frameworks; Windows-specific ones may add a third.
        const string json = """
            {
              "runtimeOptions": {
                "tfm": "net10.0",
                "frameworks": [
                  { "name": "Microsoft.NETCore.App", "version": "10.0.0" },
                  { "name": "Microsoft.AspNetCore.App", "version": "10.0.0" }
                ],
                "configProperties": { "System.GC.Server": true }
              }
            }
            """;

        Assert.Equal(new RuntimeConfig(10, IsSelfContained: false), RuntimeConfig.Parse(json));
    }

    [Fact]
    public void Parse_ReadsTheIncludedFrameworksOfASelfContainedApp()
    {
        const string json = """
            {
              "runtimeOptions": {
                "tfm": "net11.0",
                "includedFrameworks": [
                  { "name": "Microsoft.NETCore.App", "version": "11.0.1" },
                  { "name": "Microsoft.AspNetCore.App", "version": "11.0.1" }
                ]
              }
            }
            """;

        Assert.Equal(new RuntimeConfig(11, IsSelfContained: true), RuntimeConfig.Parse(json));
    }

    [Theory]
    [InlineData("net11.0", 11)]
    [InlineData("net8.0-windows", 8)]
    [InlineData("netcoreapp3.1", 3)]
    public void Parse_FallsBackToTheTargetFramework(string tfm, int expected)
    {
        Assert.Equal(expected, RuntimeConfig.Parse($$"""{ "runtimeOptions": { "tfm": "{{tfm}}" } }""")?.MajorVersion);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{ "runtimeOptions": {} }""")]
    [InlineData("""{ "runtimeOptions": { "framework": { "name": "Microsoft.NETCore.App", "version": "preview" } } }""")]
    public void Parse_ReturnsNullWithoutAVersion(string json)
    {
        Assert.Null(RuntimeConfig.Parse(json));
    }

    [Fact]
    public void FindInFolder_TakesTheNewestVersionOfTheFolder()
    {
        _temp.CreateFile("publish/App.runtimeconfig.json", """{ "runtimeOptions": { "framework": { "version": "11.0.0" } } }""");
        _temp.CreateFile("publish/Tool.runtimeconfig.json", """{ "runtimeOptions": { "framework": { "version": "10.0.0" } } }""");
        // A WebJob in a subfolder isn't the app.
        _temp.CreateFile("publish/App_Data/jobs/triggered/job/Job.runtimeconfig.json", """{ "runtimeOptions": { "framework": { "version": "12.0.0" } } }""");

        Assert.Equal(11, RuntimeConfig.FindInFolder(Path.Combine(_temp.Path, "publish"))?.MajorVersion);
    }

    [Fact]
    public void FindInFolder_ReturnsNullWithoutARuntimeConfig()
    {
        _temp.CreateFile("publish/App.dll");

        Assert.Null(RuntimeConfig.FindInFolder(Path.Combine(_temp.Path, "publish")));
        Assert.Null(RuntimeConfig.FindInFolder(Path.Combine(_temp.Path, "missing")));
    }

    public void Dispose() => _temp.Dispose();
}
