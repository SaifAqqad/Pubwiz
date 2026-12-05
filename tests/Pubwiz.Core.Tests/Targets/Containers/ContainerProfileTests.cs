using Pubwiz.Core.Discovery;
using Pubwiz.Core.Dotnet;
using Pubwiz.Core.Infrastructure.Processes;
using Pubwiz.Core.Profiles;
using Pubwiz.Core.Publishing;
using Pubwiz.Core.Publishing.Steps;
using Pubwiz.Core.Targets;
using Pubwiz.Core.Targets.Azure;
using Pubwiz.Core.Targets.Containers;

namespace Pubwiz.Core.Tests.Targets.Containers;

public class ContainerProfileTests
{
    private static PublishProfile Profile(params (string Name, string Value)[] properties)
    {
        var profile = new PublishProfile("Container");
        profile[ProfileProperties.WebPublishMethod] = "Container";
        foreach (var (name, value) in properties)
        {
            profile[name] = value;
        }

        return profile;
    }

    [Fact]
    public void Read_UsesSdkDefaults()
    {
        var container = ContainerProfile.Read(Profile(), "MyApi");

        Assert.Equal(ContainerBuilder.Sdk, container.Builder);
        Assert.Equal("myapi", container.Repository);
        Assert.Equal(["myapi:latest"], container.ImageNames);
        Assert.Equal(PublishTargetType.LocalContainer, container.Destination);
    }

    [Theory]
    [InlineData(ProfileProperties.ContainerArchiveOutputPath, "bin/image.tar.gz", PublishTargetType.ContainerTarball)]
    [InlineData(ProfileProperties.ContainerRegistry, "ghcr.io", PublishTargetType.ContainerRegistry)]
    public void Destination_FollowsTheProfile(string property, string value, PublishTargetType expected)
    {
        Assert.Equal(expected, ContainerProfile.Read(Profile((property, value)), "app").Destination);
    }

    [Theory]
    [InlineData("AppService", PublishTargetType.AzureAppServiceContainer)]
    [InlineData("ContainerApp", PublishTargetType.AzureContainerApps)]
    public void Destination_RecognizesAzureHosts(string host, PublishTargetType expected)
    {
        var profile = Profile((ProfileProperties.ContainerRegistry, "contoso.azurecr.io"), (ProfileProperties.PubwizAzureContainerHost, host));

        Assert.Equal(expected, ContainerProfile.Read(profile, "app").Destination);
    }

    [Fact]
    public void GetAzureApp_ReadsTheDeploymentSlotFromTheResourceId()
    {
        var profile = Profile(
            (ProfileProperties.PubwizAzureContainerHost, "AppService"),
            (ProfileProperties.ResourceId, AzureResourceIds.WebApp("sub-1", "rg", "contoso", slot: "staging")));

        Assert.Equal(new AzureAppReference("sub-1", "rg", "contoso", "staging"), ContainerTarget.GetAzureApp(profile));
    }

    [Fact]
    public void GetAzureApp_ReadsContainerApps()
    {
        var profile = Profile(
            (ProfileProperties.PubwizAzureContainerHost, "ContainerApp"),
            (ProfileProperties.ResourceId, AzureResourceIds.ContainerApp("sub-1", "rg", "orders")));

        Assert.Equal(new AzureAppReference(null, "rg", "orders"), ContainerTarget.GetAzureApp(profile));
    }

    [Theory]
    [InlineData("Contoso.Api", "contoso-api")]
    [InlineData("Contoso.Shop_Api", "contoso-shop-api")]
    [InlineData("My  App", "my-app")]
    [InlineData("...", "app")]
    public void ToRepositoryName_UsesDashesForEverythingButLettersAndDigits(string projectName, string expected)
    {
        Assert.Equal(expected, ContainerProfile.ToRepositoryName(projectName));
        Assert.True(ContainerProfile.IsValidRepository(expected));
        Assert.Equal(expected, ContainerProfile.Read(Profile(), projectName).Repository);
    }

    [Theory]
    [InlineData("api", true)]
    [InlineData("contoso/shop-api", true)]
    [InlineData("shop.api__v2", true)]
    [InlineData("Shop", false)]
    [InlineData("-api", false)]
    [InlineData("api-", false)]
    [InlineData("shop//api", false)]
    [InlineData("shop api", false)]
    public void IsValidRepository_FollowsTheRegistryRules(string repository, bool expected)
    {
        Assert.Equal(expected, ContainerProfile.IsValidRepository(repository));
    }

    [Theory]
    [InlineData("latest", true)]
    [InlineData("1.2.0-preview_3", true)]
    [InlineData(".hidden", false)]
    [InlineData("-x", false)]
    [InlineData("a/b", false)]
    public void IsValidTag_FollowsTheRegistryRules(string tag, bool expected)
    {
        Assert.Equal(expected, ContainerProfile.IsValidTag(tag));
    }

    [Fact]
    public void Read_UnderstandsVisualStudioProperties()
    {
        // As Visual Studio writes an Azure Container Registry profile.
        var container = ContainerProfile.Read(Profile(
            (ProfileProperties.ContainerPublishMethod, "NetSdk"),
            (ProfileProperties.RegistryUrl, "contoso.azurecr.io"),
            (ProfileProperties.PublishImageTag, "v1")), "Shop.Api");

        Assert.Equal("contoso.azurecr.io", container.Registry);
        Assert.Equal(["contoso.azurecr.io/shop-api:v1"], container.ImageNames);
        Assert.Equal(PublishTargetType.ContainerRegistry, container.Destination);
    }

    [Fact]
    public void Read_DropsTheSchemeOfOldRegistryUrls()
    {
        var container = ContainerProfile.Read(Profile((ProfileProperties.RegistryUrl, "https://registry.hub.docker.com/contoso/")), "api");

        Assert.Equal(["registry.hub.docker.com/contoso/api:latest"], container.ImageNames);
    }

    [Fact]
    public void ImageNames_IncludeTheRegistryAndEveryTag()
    {
        var container = ContainerProfile.Read(Profile(
            (ProfileProperties.ContainerRegistry, "contoso.azurecr.io"),
            (ProfileProperties.ContainerRepository, "shop/api"),
            (ProfileProperties.ContainerImageTags, "1.2.0; latest")), "app");

        Assert.Equal(["contoso.azurecr.io/shop/api:1.2.0", "contoso.azurecr.io/shop/api:latest"], container.ImageNames);
        Assert.True(container.IsAzureRegistry);
        Assert.Equal("contoso", container.AzureRegistryName);
    }

    [Fact]
    public void Target_PicksStepsForTheBuilderAndDestination()
    {
        var target = new ContainerTarget(new DotnetCli(new ProcessRunner(), "dotnet"), new ContainerCli(new ProcessRunner()), new AzCli(new ProcessRunner()), PublishTargetType.ContainerRegistry);
        var project = new ProjectInfo { Name = "Api", FilePath = "/src/Api/Api.csproj", Kind = ProjectKind.Web };

        var sdk = target.CreateSteps(new PublishRequest(project, Profile((ProfileProperties.ContainerRegistry, "ghcr.io"))));
        var dockerfile = target.CreateSteps(new PublishRequest(project, Profile(
            (ProfileProperties.ContainerRegistry, "ghcr.io"), (ProfileProperties.PubwizContainerBuilder, "Dockerfile"), (ProfileProperties.LocalRegistry, "Podman"))));

        Assert.Equal(["Sign in to registry", "Build and publish", "Done"], sdk.Select(s => s.Name));
        var publish = Assert.IsType<DotnetPublishStep>(sdk[1]).Options;
        Assert.Equal("ghcr.io", publish.Properties[ProfileProperties.ContainerRegistry]);
        Assert.Equal("api", publish.Properties[ProfileProperties.ContainerRepository]);
        Assert.Equal(["Sign in to registry", "Build image (Dockerfile)", "Push image", "Done"], dockerfile.Select(s => s.Name));
    }

    [Fact]
    public void OverridingTags_ArePassedToTheSdkInsteadOfTheProfiles()
    {
        var target = new ContainerTarget(new DotnetCli(new ProcessRunner(), "dotnet"), new ContainerCli(new ProcessRunner()), new AzCli(new ProcessRunner()), PublishTargetType.ContainerRegistry);
        var project = new ProjectInfo { Name = "Api", FilePath = "/src/Api/Api.csproj", Kind = ProjectKind.Web };
        var profile = Profile((ProfileProperties.ContainerRegistry, "ghcr.io"), (ProfileProperties.PublishImageTag, "latest"));

        var overridden = target.CreateSteps(new PublishRequest(project, profile) { ContainerTags = ["1.4.0", "stable"] });
        var kept = target.CreateSteps(new PublishRequest(project, profile));

        var properties = Assert.IsType<DotnetPublishStep>(overridden[1]).Options.Properties;
        Assert.Equal("\"1.4.0;stable\"", properties[ProfileProperties.ContainerImageTags]);
        Assert.Equal(string.Empty, properties[ProfileProperties.ContainerImageTag]);
        Assert.Equal(string.Empty, properties[ProfileProperties.PublishImageTag]);

        Assert.False(Assert.IsType<DotnetPublishStep>(kept[1]).Options.Properties.ContainsKey(ProfileProperties.ContainerImageTags));
    }

    [Fact]
    public void RequiresPassword_OnlyForRegistriesWithAUserName()
    {
        var registry = new ContainerTarget(new DotnetCli(new ProcessRunner(), "dotnet"), new ContainerCli(new ProcessRunner()), new AzCli(new ProcessRunner()), PublishTargetType.ContainerRegistry);

        Assert.False(registry.RequiresPassword(Profile((ProfileProperties.ContainerRegistry, "contoso.azurecr.io"))));
        Assert.True(registry.RequiresPassword(Profile((ProfileProperties.ContainerRegistry, "ghcr.io"), (ProfileProperties.UserName, "saif"))));
    }

    [Theory]
    [InlineData("bin/container/", "/src/Api/bin/container/shop-api.tar.gz")]
    [InlineData("out/api.tar.gz", "/src/Api/out/api.tar.gz")]
    public void ResolveArchivePath_NamesFilesInFoldersAfterTheRepository(string archivePath, string expected)
    {
        var project = new ProjectInfo { Name = "Api", FilePath = "/src/Api/Api.csproj", Kind = ProjectKind.Web };
        var profile = Profile((ProfileProperties.ContainerArchiveOutputPath, archivePath), (ProfileProperties.ContainerRepository, "shop/api"));

        var path = ContainerTarget.ResolveArchivePath(new PublishRequest(project, profile), ContainerProfile.Read(profile, "api"));

        // GetFullPath adds the current drive on Windows ("/src" becomes "D:\src").
        Assert.Equal(Path.GetFullPath(expected), path);
    }

    [Theory]
    [InlineData("Docker", ContainerTool.Docker)]
    [InlineData("podman", ContainerTool.Podman)]
    [InlineData("Wslc", ContainerTool.Wslc)]
    [InlineData("MacOSContainer", ContainerTool.MacOSContainer)]
    [InlineData("", null)]
    [InlineData("7", null)]
    public void LocalTool_IsTheSdksLocalRegistry(string localRegistry, ContainerTool? expected)
    {
        Assert.Equal(expected, ContainerProfile.Read(Profile((ProfileProperties.LocalRegistry, localRegistry)), "app").LocalTool);
    }

    [Theory]
    [InlineData("MacOSContainer", true)]
    [InlineData("Wslc", true)]
    [InlineData("Docker", false)]
    [InlineData("", false)]
    public void LocalImages_CheckTheOsToolBeforeBuilding(string localRegistry, bool checks)
    {
        var steps = LocalTarget(new SdkRunner("11.0.100")).CreateSteps(LocalRequest(localRegistry));

        Assert.Equal(checks ? ["Check container tool", "Build and publish", "Done"] : ["Build and publish", "Done"], steps.Select(s => s.Name));
    }

    [Fact]
    public async Task TheOsTool_NeedsTheNet11Sdk()
    {
        var request = LocalRequest(OperatingSystem.IsWindows() ? "Wslc" : "MacOSContainer");
        var runner = new PublishRunner([LocalTarget(new SdkRunner("10.0.404"))]);
        var job = runner.CreateJob(request);

        await runner.RunAsync([job], 1, TestContext.Current.CancellationToken);

        Assert.Equal("Check container tool", job.FailedStep?.Name);
        Assert.Contains(OperatingSystem.IsLinux() ? "isn't available on this OS" : "needs the .NET 11 SDK or later; this project uses 10.0.404", job.Error);
    }

    [Fact]
    public void Dockerfiles_CantBeBuiltWithTheOsTool()
    {
        var target = LocalTarget(new SdkRunner("11.0.100"));
        var native = Profile((ProfileProperties.PubwizContainerBuilder, "Dockerfile"), (ProfileProperties.LocalRegistry, "MacOSContainer"));
        var podman = Profile((ProfileProperties.PubwizContainerBuilder, "Dockerfile"), (ProfileProperties.LocalRegistry, "Podman"));

        Assert.Contains("Apple container", target.GetSetupError(native));
        Assert.Null(target.GetSetupError(podman));
    }

    private static ContainerTarget LocalTarget(IProcessRunner runner) =>
        new(new DotnetCli(runner, "dotnet"), new ContainerCli(runner), new AzCli(runner), PublishTargetType.LocalContainer);

    private static PublishRequest LocalRequest(string localRegistry) => new(
        new ProjectInfo { Name = "Api", FilePath = Path.Combine(Path.GetTempPath(), "Api", "Api.csproj"), Kind = ProjectKind.Web },
        Profile((ProfileProperties.LocalRegistry, localRegistry)));

    /// <summary>Answers <c>dotnet --version</c>; every other command fails.</summary>
    private sealed class SdkRunner(string version) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(ProcessSpec spec, Action<ProcessOutputLine>? onOutput = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(spec.Arguments is ["--version"] ? new ProcessResult(0, version + Environment.NewLine, string.Empty) : new ProcessResult(1, string.Empty, string.Empty));

        public Task<int> RunInteractiveAsync(ProcessSpec spec, CancellationToken cancellationToken = default) => Task.FromResult(1);
    }
}
