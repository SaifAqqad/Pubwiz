using Pubwiz.Core.Discovery;
using Pubwiz.Core.Dotnet;
using Pubwiz.Core.Infrastructure.Processes;
using Pubwiz.Core.Profiles;
using Pubwiz.Core.Publishing;
using Pubwiz.Core.Targets;
using Pubwiz.Core.Targets.Azure;
using Pubwiz.Core.Targets.Azure.Kudu;
using Pubwiz.Core.Targets.FileTransfer;
using Pubwiz.Core.Targets.Folder;
using Pubwiz.Core.Targets.ServerLogins;
using Pubwiz.Core.Tests.TestHelpers;
using System.Net;
using System.Xml.Linq;

namespace Pubwiz.Core.Tests.Targets.Azure;

public sealed class AzureTargetTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly FakeHttpHandler _kudu = new();
    private readonly DotnetCli _dotnet = new(new ProcessRunner(), DotnetLocator.Find()!);

    private PublishRunner CreateRunner(AzCli? az = null)
    {
        var kudu = new KuduClient(new HttpClient(_kudu)) { PollInterval = TimeSpan.Zero };
        az ??= new AzCli(new ProcessRunner());
        var credentials = new KuduCredentialsProvider(az);
        return new PublishRunner(
        [
            new FolderTarget(_dotnet),
            // No logins are saved, so the servers file is never created.
            new FileTransferTarget(_dotnet, new ServerCredentialStore(new MemorySecretStore(), Path.Combine(Path.GetTempPath(), $"pubwiz-{Guid.NewGuid():N}", "servers.json")), sftp: false),
            new AzureWebJobTarget(_dotnet, kudu, credentials),
            new AzureAppServiceTarget(_dotnet, kudu, credentials, new AppServiceDotnetVersion(az))
        ]);
    }

    private static PublishProfile Profile(string method, string? publishUrl = null, string? serviceUrl = null, string? webJob = null)
    {
        var profile = new PublishProfile("Azure");
        profile[ProfileProperties.WebPublishMethod] = method;
        profile[ProfileProperties.PublishUrl] = publishUrl;
        profile[ProfileProperties.MSDeployServiceURL] = serviceUrl;
        profile[ProfileProperties.DeployIisAppPath] = serviceUrl is null ? null : "contoso";
        profile[ProfileProperties.WebJobName] = webJob;
        profile[ProfileProperties.UserName] = "$contoso";
        return profile;
    }

    [Theory]
    [InlineData("https://contoso.scm.azurewebsites.net/")]
    [InlineData("contoso.scm.azurewebsites.net:443")]
    public void GetScmUrl_AcceptsBothUrlForms(string publishUrl)
    {
        Assert.Equal("https://contoso.scm.azurewebsites.net/", AzureProfile.GetScmUrl(Profile("ZipDeploy", publishUrl)).AbsoluteUri);
    }

    [Fact]
    public void GetSiteUrl_FallsBackToTheHostWithoutScm()
    {
        Assert.Equal("https://contoso.azurewebsites.net", AzureProfile.GetSiteUrl(Profile("ZipDeploy", "https://contoso.scm.azurewebsites.net/")));
    }

    [Fact]
    public void FindTarget_SendsEachProfileToTheRightTarget()
    {
        var runner = CreateRunner();

        Assert.Equal(PublishTargetType.AzureAppService, runner.FindTarget(Profile("ZipDeploy", "https://contoso.scm.azurewebsites.net/"))?.Type);
        Assert.Equal(PublishTargetType.AzureWebJob, runner.FindTarget(Profile("ZipDeploy", "https://contoso.scm.azurewebsites.net/", webJob: "job"))?.Type);
        Assert.Equal(PublishTargetType.AzureAppService, runner.FindTarget(Profile("MSDeploy", serviceUrl: "contoso.scm.azurewebsites.net:443"))?.Type);
        Assert.Null(runner.FindTarget(Profile("MSDeploy", serviceUrl: "iis.contoso.local")));
    }

    [Fact]
    public void ImportedPublishSettings_AreAllPublishable()
    {
        var settings = XDocument.Parse("""
            <publishData>
              <publishProfile profileName="contoso - Web Deploy" publishMethod="MSDeploy" publishUrl="contoso.scm.azurewebsites.net:443" msdeploySite="contoso" userName="$contoso" userPWD="x" destinationAppUrl="https://contoso.azurewebsites.net" />
              <publishProfile profileName="contoso - FTP" publishMethod="FTP" publishUrl="ftps://waws.ftp.azurewebsites.windows.net/site/wwwroot" userName="contoso\$contoso" userPWD="x" />
              <publishProfile profileName="contoso - Zip Deploy" publishMethod="ZipDeploy" publishUrl="contoso.scm.azurewebsites.net:443" userName="$contoso" userPWD="x" />
            </publishData>
            """);
        var runner = CreateRunner();

        var targets = PublishSettingsImporter.Parse(settings)
            .Select(e => runner.FindTarget(PublishSettingsImporter.ToProfile(e).Profile)?.Type)
            .ToList();

        Assert.Equal([PublishTargetType.AzureAppService, PublishTargetType.Ftp, PublishTargetType.AzureAppService], targets);
    }

    [Fact]
    public void GetDeploymentSlot_ReadsTheResourceIdOrTheSlotSiteName()
    {
        var profile = Profile("ZipDeploy", "https://contoso-staging.scm.azurewebsites.net/");
        Assert.Null(AzureProfile.GetDeploymentSlot(profile));

        profile[ProfileProperties.UserName] = "$contoso__staging";
        Assert.Equal("staging", AzureProfile.GetDeploymentSlot(profile));

        // The ResourceId wins: here it's the production slot.
        profile[ProfileProperties.ResourceId] = AzureResourceIds.WebApp("sub-1", "rg", "contoso");
        Assert.Null(AzureProfile.GetDeploymentSlot(profile));

        profile[ProfileProperties.ResourceId] = AzureResourceIds.WebApp("sub-1", "rg", "contoso", slot: "qa");
        Assert.Equal("qa", AzureProfile.GetDeploymentSlot(profile));
    }

    [Fact]
    public void UsesAzCli_WhenThereAreNoPublishingCredentials()
    {
        var profile = Profile("ZipDeploy", "https://contoso.scm.azurewebsites.net/");
        Assert.False(AzureProfile.UsesAzCli(profile));

        profile[ProfileProperties.UserName] = null;
        Assert.True(AzureProfile.UsesAzCli(profile));
    }

    [Fact]
    public async Task AppServiceJob_PublishesZipsAndDeploysThroughKudu()
    {
        _kudu.Respond(HttpStatusCode.Accepted, location: new Uri("/api/deployments/1", UriKind.Relative))
            .Respond(HttpStatusCode.OK, """{"id":"1","status":4}""");

        var job = await RunAsync(Profile("ZipDeploy", "https://contoso.scm.azurewebsites.net/"));

        Assert.Null(job.Error);
        Assert.Equal(["Build and publish", "Package", "Check .NET version", "Deploy to App Service", "Done"], job.Steps.Select(s => s.Name));
        Assert.Equal("https://contoso.azurewebsites.net", job.Destination);
        Assert.Equal("https://contoso.scm.azurewebsites.net/api/publish?type=zip", _kudu.Requests[0].Url.AbsoluteUri);
        Assert.StartsWith("Basic ", _kudu.Requests[0].Authorization);
    }

    [Fact]
    public async Task AppServiceJob_SignsInWithAzWhenThereIsNoPassword()
    {
        // The password lookup gives none for apps with basic authentication turned off.
        _kudu.Respond(HttpStatusCode.Accepted, location: new Uri("/api/deployments/1", UriKind.Relative))
            .Respond(HttpStatusCode.OK, """{"id":"1","status":4}""");
        var az = new FakeAzRunner().Answer("account get-access-token", "az-token");

        var job = await RunAsync(Profile("ZipDeploy", "https://contoso.scm.azurewebsites.net/"), password: null, az.CreateAzCli());

        Assert.Null(job.Error);
        Assert.Equal("Bearer az-token", _kudu.Requests[0].Authorization);
    }

    [Fact]
    public async Task AppServiceJob_SwitchesTheAppToTheProjectsDotnetVersionBeforeDeploying()
    {
        // The project is built for .NET 10, and the Linux app runs .NET 9.
        _kudu.Respond(HttpStatusCode.Accepted, location: new Uri("/api/deployments/1", UriKind.Relative))
            .Respond(HttpStatusCode.OK, """{"id":"1","status":4}""");
        const string account = """{ "id": "sub-1", "name": "Contoso", "tenantId": "tenant-1", "isDefault": true }""";
        const string appId = "/subscriptions/sub-1/resourceGroups/rg/providers/Microsoft.Web/sites/contoso";
        var az = new FakeAzRunner()
            .Answer("account show", account)
            .Answer("account list", $"[{account}]")
            .Answer($"rest --method get --url {appId}/config/web ", """{ "properties": { "linuxFxVersion": "DOTNETCORE|9.0" } }""")
            .Answer($"rest --method get --url {appId} ", """{ "kind": "app,linux", "properties": {} }""")
            .Answer("rest --method get --url /providers/Microsoft.Web/webAppStacks ", """
                { "value": [ { "name": "dotnet", "properties": { "majorVersions": [ { "minorVersions": [
                  { "displayText": ".NET 10 (LTS)", "stackSettings": { "linuxRuntimeSettings": { "runtimeVersion": "DOTNETCORE|10.0" } } },
                  { "displayText": ".NET 9 (STS)", "stackSettings": { "linuxRuntimeSettings": { "runtimeVersion": "DOTNETCORE|9.0" } } } ] } ] } } ] }
                """)
            .Answer("rest --method patch ", string.Empty);
        var profile = Profile("ZipDeploy", "https://contoso.scm.azurewebsites.net/");
        profile[ProfileProperties.ResourceId] = appId;

        var job = await RunAsync(profile, az: az.CreateAzCli());

        Assert.Null(job.Error);
        Assert.Equal("""{"properties":{"linuxFxVersion":"DOTNETCORE|10.0"}}""", Assert.Single(az.RequestBodies));
        Assert.Contains(job.Log.Snapshot(), e => e.Step == "Check .NET version" && e.Text == "contoso now runs .NET 10 (LTS)");
        Assert.Equal("https://contoso.scm.azurewebsites.net/api/publish?type=zip", _kudu.Requests[0].Url.AbsoluteUri);
    }

    [Fact]
    public async Task WebJobJob_AddsARunScriptAndUploadsToTheWebJobsApi()
    {
        _kudu.Respond(HttpStatusCode.OK, "{}");
        var profile = Profile("ZipDeploy", "https://contoso.scm.azurewebsites.net/", webJob: "nightly");
        profile[ProfileProperties.WebJobType] = "Triggered";
        profile[ProfileProperties.PubwizAzureLinux] = "true";
        profile[ProfileProperties.PubwizWebJobSchedule] = "0 0 2 * * *";

        var job = await RunAsync(profile);

        Assert.Null(job.Error);
        Assert.Equal(HttpMethod.Put, _kudu.Requests[0].Method);
        Assert.Equal("https://contoso.scm.azurewebsites.net/api/triggeredwebjobs/nightly", _kudu.Requests[0].Url.AbsoluteUri);
        Assert.Equal("#!/bin/bash\ndotnet App.dll\n", File.ReadAllText(Path.Combine(job.OutputDirectory!, "run.sh")));
        Assert.Contains("0 0 2 * * *", File.ReadAllText(Path.Combine(job.OutputDirectory!, "settings.job")));
    }

    private async Task<PublishJob> RunAsync(PublishProfile profile, string? password = "secret", AzCli? az = null)
    {
        var projectPath = _temp.CreateProject("App/App.csproj", properties: "<TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType>");
        _temp.CreateFile("App/Program.cs", """System.Console.WriteLine("hi");""");
        var saved = PublishProfileStore.Save(Path.GetDirectoryName(projectPath)!, profile);

        var project = new ProjectInfo { Name = "App", FilePath = projectPath, Kind = ProjectKind.Console, TargetFrameworks = ["net10.0"] };
        var runner = CreateRunner(az);
        var job = runner.CreateJob(new PublishRequest(project, saved) { Password = password });
        await runner.RunAsync([job], 1, TestContext.Current.CancellationToken);
        return job;
    }

    public void Dispose() => _temp.Dispose();
}
