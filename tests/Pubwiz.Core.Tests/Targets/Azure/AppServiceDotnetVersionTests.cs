using Pubwiz.Core.Discovery;
using Pubwiz.Core.Profiles;
using Pubwiz.Core.Publishing;
using Pubwiz.Core.Targets;
using Pubwiz.Core.Targets.Azure;
using Pubwiz.Core.Tests.TestHelpers;
using System.Text.Json;

namespace Pubwiz.Core.Tests.Targets.Azure;

public sealed class AppServiceDotnetVersionTests : IDisposable
{
    private const string Account = """{ "id": "sub-1", "name": "Contoso", "tenantId": "tenant-1", "isDefault": true }""";

    private const string AppId = "/subscriptions/sub-1/resourceGroups/rg/providers/Microsoft.Web/sites/contoso";

    /// <summary>
    /// What <c>GET /providers/Microsoft.Web/webAppStacks</c> returns (trimmed): .NET 11, 10, a hidden .NET 12, an
    /// end-of-life .NET 6, ASP.NET 4.8, and Node. Like Azure, it lists .NET 11 on Linux as <c>dotnet|11</c>, not
    /// <c>DOTNETCORE|11.0</c>.
    /// </summary>
    private const string WebAppStacks = """
        {
          "value": [
            {
              "name": "dotnet",
              "properties": {
                "displayText": ".NET",
                "majorVersions": [
                  { "displayText": ".NET 12", "value": "12", "minorVersions": [ { "displayText": ".NET 12 (Preview)", "value": "12", "stackSettings": {
                      "linuxRuntimeSettings": { "runtimeVersion": "DOTNETCORE|12.0", "isHidden": true, "isPreview": true },
                      "windowsRuntimeSettings": { "runtimeVersion": "v12.0", "isHidden": true, "isPreview": true } } } ] },
                  { "displayText": ".NET 11", "value": "11", "minorVersions": [ { "displayText": ".NET 11 (STS)", "value": "11", "stackSettings": {
                      "linuxRuntimeSettings": { "runtimeVersion": "dotnet|11", "endOfLifeDate": "2028-11-14T00:00:00Z" },
                      "windowsRuntimeSettings": { "runtimeVersion": "v11.0", "endOfLifeDate": "2028-11-14T00:00:00Z" } } } ] },
                  { "displayText": ".NET 10", "value": "10", "minorVersions": [ { "displayText": ".NET 10 (LTS)", "value": "10", "stackSettings": {
                      "linuxRuntimeSettings": { "runtimeVersion": "DOTNETCORE|10.0", "endOfLifeDate": "2028-11-14T00:00:00Z" },
                      "windowsRuntimeSettings": { "runtimeVersion": "v10.0", "endOfLifeDate": "2028-11-14T00:00:00Z" } } } ] },
                  { "displayText": ".NET 6", "value": "6", "minorVersions": [ { "displayText": ".NET 6 (LTS)", "value": "6", "stackSettings": {
                      "linuxRuntimeSettings": { "runtimeVersion": "DOTNETCORE|6.0", "endOfLifeDate": "2024-11-12T00:00:00Z" },
                      "windowsRuntimeSettings": { "runtimeVersion": "v6.0", "isDeprecated": true } } } ] },
                  { "displayText": "ASP.NET V4", "value": "v4", "minorVersions": [ { "displayText": "ASP.NET V4.8", "value": "v4.8", "stackSettings": {
                      "windowsRuntimeSettings": { "runtimeVersion": "v4.0" } } } ] }
                ]
              }
            },
            {
              "name": "node",
              "properties": {
                "majorVersions": [ { "minorVersions": [ { "displayText": "Node 22 LTS", "stackSettings": {
                    "linuxRuntimeSettings": { "runtimeVersion": "NODE|22-lts" }, "windowsRuntimeSettings": { "runtimeVersion": "~22" } } } ] } ]
              }
            }
          ]
        }
        """;

    /// <summary>What <c>GET /providers/Microsoft.Web/functionAppStacks</c> returns (trimmed): isolated .NET 11 and 10, in-process .NET 8.</summary>
    private const string FunctionAppStacks = """
        {
          "value": [
            {
              "name": "dotnet",
              "properties": {
                "majorVersions": [
                  { "displayText": ".NET 11 Isolated", "minorVersions": [ { "displayText": ".NET 11 Isolated", "stackSettings": {
                      "linuxRuntimeSettings": { "runtimeVersion": "DOTNET-ISOLATED|11.0" }, "windowsRuntimeSettings": { "runtimeVersion": "v11.0" } } } ] },
                  { "displayText": ".NET 10 Isolated", "minorVersions": [ { "displayText": ".NET 10 Isolated", "stackSettings": {
                      "linuxRuntimeSettings": { "runtimeVersion": "DOTNET-ISOLATED|10.0" }, "windowsRuntimeSettings": { "runtimeVersion": "v10.0" } } } ] },
                  { "displayText": ".NET 8 In-process", "minorVersions": [ { "displayText": ".NET 8 In-process", "stackSettings": {
                      "linuxRuntimeSettings": { "runtimeVersion": "DOTNET|8.0" }, "windowsRuntimeSettings": { "runtimeVersion": "v8.0" } } } ] }
                ]
              }
            }
          ]
        }
        """;

    private readonly TempDirectory _temp = new();

    [Fact]
    public async Task LinuxApp_OnAnOlderDotnet_IsSwitchedToTheAppsVersion()
    {
        var az = Az("app,linux", linuxFxVersion: "DOTNETCORE|10.0");

        var (step, job) = await RunAsync(az, Framework("11.0.0"));

        Assert.Equal("dotnet|11", step.SwitchedTo?.RuntimeVersion);
        Assert.Contains(az.Commands, c => c.StartsWith("rest --method get --url /providers/Microsoft.Web/webAppStacks", StringComparison.Ordinal)
                                          && c.Contains("stackOsType=Linux"));
        Assert.Contains(az.Commands, c => c.StartsWith($"rest --method patch --url {AppId}/config/web ", StringComparison.Ordinal));
        Assert.Equal("""{"properties":{"linuxFxVersion":"dotnet|11"}}""", Assert.Single(az.RequestBodies));
        Assert.Contains(job.Log.Snapshot(), e => e.Text == "contoso now runs .NET 11 (STS)");
    }

    [Fact]
    public async Task LinuxApp_OnANewerDotnet_IsSwitchedBack()
    {
        // An app built for .NET 10 doesn't start on the .NET 11 image either.
        var az = Az("app,linux", linuxFxVersion: "dotnet|11");

        var (step, _) = await RunAsync(az, Framework("10.0.0"));

        Assert.Equal("DOTNETCORE|10.0", step.SwitchedTo?.RuntimeVersion);
    }

    [Theory]
    [InlineData("DOTNETCORE|11.0", "11.0.0")]
    [InlineData("DOTNET|10.0", "10.0.0")]
    public async Task LinuxApp_DotnetcoreAndDotnet_AreTheSameRuntime(string linuxFxVersion, string appVersion)
    {
        // App Service names .NET 11 dotnet|11 and earlier versions DOTNETCORE|x.0, so either one runs the app's version.
        var az = Az("app,linux", linuxFxVersion: linuxFxVersion);

        var (step, _) = await RunAsync(az, Framework(appVersion));

        Assert.Null(step.SwitchedTo);
        Assert.DoesNotContain(az.Commands, c => c.StartsWith("rest --method patch", StringComparison.Ordinal));
    }

    [Fact]
    public async Task App_OnTheSameDotnet_IsLeftAlone()
    {
        var az = Az("app,linux", linuxFxVersion: "dotnet|11");

        var (step, job) = await RunAsync(az, Framework("11.0.0"));

        Assert.Null(step.SwitchedTo);
        Assert.DoesNotContain(az.Commands, c => c.Contains("Stacks", StringComparison.Ordinal) || c.StartsWith("rest --method patch", StringComparison.Ordinal));
        Assert.Contains(job.Log.Snapshot(), e => e.Text == "contoso runs .NET 11 (dotnet|11), like the app");
    }

    [Fact]
    public async Task WindowsApp_IsSwitchedWithItsNetFrameworkVersion()
    {
        var az = Az("app", netFrameworkVersion: "v10.0");

        var (step, _) = await RunAsync(az, Framework("11.0.0"));

        Assert.Equal("v11.0", step.SwitchedTo?.RuntimeVersion);
        Assert.Contains(az.Commands, c => c.Contains("webAppStacks") && c.Contains("stackOsType=Windows"));
        Assert.Equal("""{"properties":{"netFrameworkVersion":"v11.0"}}""", Assert.Single(az.RequestBodies));
    }

    [Fact]
    public async Task FunctionApp_IsSwitchedToAVersionOfTheSameWorkerModel()
    {
        var az = Az("functionapp,linux", linuxFxVersion: "DOTNET-ISOLATED|10.0");

        var (step, _) = await RunAsync(az, Framework("11.0.0"));

        Assert.Equal("DOTNET-ISOLATED|11.0", step.SwitchedTo?.RuntimeVersion);
        Assert.Contains(az.Commands, c => c.StartsWith("rest --method get --url /providers/Microsoft.Web/functionAppStacks", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeploymentSlot_IsSwitchedOnItsOwn()
    {
        const string slotId = $"{AppId}/slots/staging";
        var az = Az("app,linux", linuxFxVersion: "DOTNETCORE|10.0", resourceId: slotId);

        var (step, _) = await RunAsync(az, Framework("11.0.0"), Profile(slotId));

        Assert.NotNull(step.SwitchedTo);
        Assert.Contains(az.Commands, c => c.StartsWith($"rest --method patch --url {slotId}/config/web ", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("12.0.0", "app,linux", "DOTNETCORE|10.0", null, "contoso runs .NET 10, but the app is built for .NET 12, which Azure App Service doesn't offer on Linux yet (it offers .NET 11, 10).")]
    [InlineData("6.0.0", "app", null, "v10.0", "contoso runs .NET 10, but the app is built for .NET 6, which Azure App Service doesn't offer on Windows (it offers .NET 11, 10).")]
    [InlineData("11.0.0", "functionapp,linux", "DOTNET|8.0", null, "contoso runs .NET 8, but the app is built for .NET 11, which Azure Functions doesn't offer on Linux yet (it offers .NET 8).")]
    public async Task VersionsAzureDoesntOffer_StopTheDeploy(string appVersion, string kind, string? linuxFxVersion, string? netFrameworkVersion, string expected)
    {
        // Hidden (12), deprecated or end-of-life (6) versions aren't offered, nor in-process Function Apps on .NET 11.
        var az = Az(kind, linuxFxVersion, netFrameworkVersion);

        var error = await Assert.ThrowsAsync<PublishStepException>(() => RunAsync(az, Framework(appVersion)));

        Assert.StartsWith(expected, error.Message);
        Assert.Contains("self-contained", error.Message);
        Assert.DoesNotContain(az.Commands, c => c.StartsWith("rest --method patch", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FailedSwitch_StopsTheDeploy()
    {
        var az = Az("app,linux", linuxFxVersion: "DOTNETCORE|10.0",
            patchError: "ERROR: (AuthorizationFailed) The client does not have authorization to perform action 'Microsoft.Web/sites/config/write'.");

        var error = await Assert.ThrowsAsync<PublishStepException>(() => RunAsync(az, Framework("11.0.0")));

        Assert.StartsWith("Could not switch contoso to .NET 11 (STS)", error.Message);
    }

    [Theory]
    [InlineData("app,linux", "DOCKER|contoso.azurecr.io/api:latest", null)]
    [InlineData("app,linux", "NODE|22-lts", null)]
    [InlineData("app,linux", "", null)]
    [InlineData("app", null, "v4.0")]
    public async Task AppsNotSetToDotnet_AreLeftAlone(string kind, string? linuxFxVersion, string? netFrameworkVersion)
    {
        var az = Az(kind, linuxFxVersion, netFrameworkVersion);

        var (step, _) = await RunAsync(az, Framework("11.0.0"));

        Assert.Null(step.SwitchedTo);
        Assert.DoesNotContain(az.Commands, c => c.StartsWith("rest --method patch", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FlexConsumptionApp_IsLeftAlone()
    {
        var az = Az("functionapp,linux", linuxFxVersion: "", functionAppConfig: """{ "runtime": { "name": "dotnet-isolated", "version": "10.0" } }""");

        var (step, job) = await RunAsync(az, Framework("11.0.0"));

        Assert.Null(step.SwitchedTo);
        Assert.Contains(job.Log.Snapshot(), e => e.Text.Contains("Flex Consumption", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SelfContainedApp_IsntChecked()
    {
        var az = Az("app,linux", linuxFxVersion: "DOTNETCORE|10.0");

        var (step, _) = await RunAsync(az, """{ "runtimeOptions": { "includedFrameworks": [ { "name": "Microsoft.NETCore.App", "version": "11.0.0" } ] } }""");

        Assert.Null(step.SwitchedTo);
        Assert.Empty(az.Commands);
    }

    [Fact]
    public async Task WithoutAzSignIn_TheAppIsDeployedAsItIs()
    {
        var az = new FakeAzRunner().FailOnce("account show", "Please run 'az login' to setup account.");

        var (step, job) = await RunAsync(az, Framework("11.0.0"));

        Assert.Null(step.SwitchedTo);
        Assert.Contains(job.Log.Snapshot(), e => e.Text == "The Azure app's .NET version isn't checked: az isn't signed in (run 'az login')");
    }

    [Fact]
    public async Task UnreadableSettings_LeaveTheAppAsItIs()
    {
        var az = new FakeAzRunner()
            .Answer("account show", Account)
            .Answer("account list", $"[{Account}]")
            .FailOnce("rest --method get", "ERROR: (AuthorizationFailed) The client does not have authorization to perform action 'Microsoft.Web/sites/read'.");

        var (step, _) = await RunAsync(az, Framework("11.0.0"));

        Assert.Null(step.SwitchedTo);
    }

    [Fact]
    public async Task RuntimeVersions_AreReadOncePerAppTypeAndOs()
    {
        var az = Az("app,linux", linuxFxVersion: "DOTNETCORE|10.0");
        var dotnetVersion = new AppServiceDotnetVersion(az.CreateAzCli());

        await RunAsync(az, Framework("11.0.0"), dotnetVersion: dotnetVersion);
        await RunAsync(az, Framework("11.0.0"), dotnetVersion: dotnetVersion);

        Assert.Single(az.Commands, c => c.Contains("webAppStacks", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("DOTNETCORE|10.0", true, "DOTNETCORE", 10)]
    [InlineData("dotnet-isolated|11.0", true, "dotnet-isolated", 11)]
    [InlineData("DOTNET|8.0", true, "DOTNET", 8)]
    [InlineData("dotnet|11", true, "dotnet", 11)]
    [InlineData("DOTNETCORE|LTS", true, "DOTNETCORE", null)]
    [InlineData("v10.0", false, "v", 10)]
    [InlineData("v5.0", false, "v", 5)]
    public void DotnetVersionSetting_ReadsDotnetStacks(string value, bool linux, string family, int? major)
    {
        Assert.Equal(new DotnetVersionSetting(value, linux, family, major), DotnetVersionSetting.TryParse(value, linux));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("NODE|22-lts", true)]
    [InlineData("DOCKER|nginx", true)]
    [InlineData("v10.0", true)]
    [InlineData("v4.0", false)]
    [InlineData("v2.0", false)]
    [InlineData("DOTNETCORE|10.0", false)]
    public void DotnetVersionSetting_IgnoresOtherStacks(string? value, bool linux)
    {
        Assert.Null(DotnetVersionSetting.TryParse(value, linux));
    }

    [Fact]
    public void GetRuntimeVersions_MarksHiddenDeprecatedAndEndOfLifeVersions()
    {
        var stacks = AzCli.Deserialize<AppServiceRest.StackCollection>(WebAppStacks)!;
        var now = new DateTimeOffset(2026, 12, 7, 0, 0, 0, TimeSpan.Zero);

        var linux = AppServiceRest.GetRuntimeVersions(stacks, linux: true, now);
        var windows = AppServiceRest.GetRuntimeVersions(stacks, linux: false, now);

        Assert.Equal(["dotnet|11", "DOTNETCORE|10.0", "NODE|22-lts"], linux.Where(s => s.IsSupported).Select(s => s.RuntimeVersion));
        Assert.Equal(["DOTNETCORE|12.0", "DOTNETCORE|6.0"], linux.Where(s => !s.IsSupported).Select(s => s.RuntimeVersion));
        Assert.Equal(["v11.0", "v10.0", "v4.0", "~22"], windows.Where(s => s.IsSupported).Select(s => s.RuntimeVersion));
        Assert.Equal(".NET 11 (STS)", linux[1].DisplayText);
    }

    /// <summary>
    /// Answers az like a signed-in account with the app <c>contoso</c> (or <paramref name="resourceId"/>), and the stack lists.
    /// </summary>
    /// <param name="patchError">Makes the change fail with this error.</param>
    private static FakeAzRunner Az(string kind, string? linuxFxVersion = null, string? netFrameworkVersion = null, string resourceId = AppId,
        string functionAppConfig = "null", string? patchError = null)
    {
        var az = new FakeAzRunner();
        if (patchError is not null)
        {
            // Answers are matched in order, so the failure goes before the answer that succeeds.
            az.FailOnce("rest --method patch ", patchError);
        }

        var config = JsonSerializer.Serialize(new { properties = new { linuxFxVersion, netFrameworkVersion, alwaysOn = true } });
        return az
            .Answer("account show", Account)
            .Answer("account list", $"[{Account}]")
            .Answer($"rest --method get --url {resourceId}/config/web ", config)
            .Answer($"rest --method get --url {resourceId} ", $$"""{ "id": "{{resourceId}}", "kind": "{{kind}}", "properties": { "functionAppConfig": {{functionAppConfig}} } }""")
            .Answer("rest --method get --url /providers/Microsoft.Web/webAppStacks ", WebAppStacks)
            .Answer("rest --method get --url /providers/Microsoft.Web/functionAppStacks ", FunctionAppStacks)
            .Answer("rest --method patch ", string.Empty);
    }

    /// <summary>A Visual Studio Zip Deploy profile of the app (or slot) with this resource ID.</summary>
    private static PublishProfile Profile(string resourceId = AppId)
    {
        var profile = new PublishProfile("contoso - Zip Deploy");
        profile[ProfileProperties.WebPublishMethod] = "ZipDeploy";
        profile[ProfileProperties.PublishUrl] = "https://contoso.scm.azurewebsites.net/";
        profile[ProfileProperties.ResourceId] = resourceId;
        return profile;
    }

    /// <summary>The runtime config of a framework-dependent web app on this .NET version.</summary>
    private static string Framework(string version) => $$"""
        { "runtimeOptions": { "frameworks": [ { "name": "Microsoft.NETCore.App", "version": "{{version}}" }, { "name": "Microsoft.AspNetCore.App", "version": "{{version}}" } ] } }
        """;

    /// <summary>Runs the step on a publish folder with this runtime config.</summary>
    private async Task<(CheckDotnetVersionStep Step, PublishJob Job)> RunAsync(FakeAzRunner az, string runtimeConfig, PublishProfile? profile = null,
        AppServiceDotnetVersion? dotnetVersion = null)
    {
        var folder = Path.Combine(_temp.Path, "publish");
        _temp.CreateFile("publish/App.runtimeconfig.json", runtimeConfig);

        var step = (dotnetVersion ?? new AppServiceDotnetVersion(az.CreateAzCli())).CreateStep();
        var project = new ProjectInfo { Name = "App", FilePath = Path.Combine(_temp.Path, "App", "App.csproj"), Kind = ProjectKind.Web };
        var job = new PublishJob(new PublishRequest(project, profile ?? Profile()), PublishTargetType.AzureAppService, [step], setupError: null);

        await step.ExecuteAsync(new PublishContext(job) { OutputDirectory = folder }, TestContext.Current.CancellationToken);
        return (step, job);
    }

    public void Dispose() => _temp.Dispose();
}
