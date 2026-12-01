namespace Pubwiz.Core.Profiles;

/// <summary>
/// Names of the well-known publish profile properties (as used by Visual Studio and the Web SDK).
/// </summary>
/// <seealso href="https://github.com/dotnet/sdk/tree/main/src/WebSdk#microsoftnetsdkpublish"/>
public static class ProfileProperties
{
    // Common
    public const string WebPublishMethod = nameof(WebPublishMethod);

    /// <summary>Used instead of <see cref="WebPublishMethod"/> by Visual Studio profiles of non-web projects.</summary>
    public const string PublishProtocol = nameof(PublishProtocol);

    public const string PublishProvider = nameof(PublishProvider);
    public const string LastUsedBuildConfiguration = nameof(LastUsedBuildConfiguration);
    public const string LastUsedPlatform = nameof(LastUsedPlatform);

    /// <summary>
    /// Used instead of <see cref="LastUsedBuildConfiguration"/> and <see cref="LastUsedPlatform"/> by Visual Studio
    /// folder profiles of non-web projects.
    /// </summary>
    public const string Configuration = nameof(Configuration);

    /// <inheritdoc cref="Configuration"/>
    public const string Platform = nameof(Platform);

    public const string TargetFramework = nameof(TargetFramework);
    public const string RuntimeIdentifier = nameof(RuntimeIdentifier);
    public const string SelfContained = nameof(SelfContained);
    public const string SiteUrlToLaunchAfterPublish = nameof(SiteUrlToLaunchAfterPublish);
    public const string LaunchSiteAfterPublish = nameof(LaunchSiteAfterPublish);
    public const string ExcludeAppData = "ExcludeApp_Data";
    public const string UserName = nameof(UserName);

    /// <summary>
    /// Which Visual Studio publish target the profile belongs to, e.g. <c>Folder</c>; VS uses it to open the profile
    /// with the right settings page. Values are in <see cref="VisualStudioTargetIds"/>.
    /// </summary>
    public const string TargetId = "_TargetId";

    // Folder, Zip deploy, FTP
    public const string PublishUrl = nameof(PublishUrl);

    /// <summary>The publish folder of non-web projects (web projects use <see cref="PublishUrl"/>).</summary>
    public const string PublishDir = nameof(PublishDir);

    public const string DeleteExistingFiles = nameof(DeleteExistingFiles);
    public const string FtpPassiveMode = nameof(FtpPassiveMode);

    /// <summary>Folder on the FTP server, added to the <see cref="PublishUrl"/> path (Visual Studio FTP profiles).</summary>
    public const string FtpSitePath = nameof(FtpSitePath);

    // Web Deploy
    public const string MSDeployServiceURL = nameof(MSDeployServiceURL);
    public const string DeployIisAppPath = nameof(DeployIisAppPath);
    public const string MSDeployPublishMethod = nameof(MSDeployPublishMethod);
    public const string EnableMSDeployBackup = nameof(EnableMSDeployBackup);
    public const string SkipExtraFilesOnServer = nameof(SkipExtraFilesOnServer);
    public const string AllowUntrustedCertificate = nameof(AllowUntrustedCertificate);
    public const string AuthType = nameof(AuthType);

    /// <summary>Take the app offline (<c>app_offline.htm</c>) while Web Deploy copies files.</summary>
    public const string EnableMSDeployAppOffline = nameof(EnableMSDeployAppOffline);

    /// <summary>Compare files by checksum instead of size and date (Web Deploy's <c>-useCheckSum</c>).</summary>
    public const string MSDeployUseChecksum = nameof(MSDeployUseChecksum);

    /// <summary>
    /// The item type of Web Deploy skip rules (Visual Studio's <c>MsDeploySkipRules</c>), with <c>ObjectName</c>
    /// (<c>filePath</c> or <c>dirPath</c>), <c>AbsolutePath</c> (a regex) and an optional <c>SkipAction</c> metadata.
    /// </summary>
    public const string MsDeploySkipRules = nameof(MsDeploySkipRules);

    /// <summary>The value of <see cref="PublishProvider"/> for Azure App Service.</summary>
    public const string AzureWebSiteProvider = "AzureWebSite";

    /// <summary>
    /// The app's Azure resource ID, written by Visual Studio, e.g.
    /// <c>/subscriptions/{id}/resourceGroups/{group}/providers/Microsoft.Web/sites/{app}</c> (or <c>.../slots/{slot}</c>).
    /// </summary>
    public const string ResourceId = nameof(ResourceId);

    /// <summary>The app's resource group, written by Visual Studio.</summary>
    public const string ResourceGroup = nameof(ResourceGroup);

    /// <summary>The name of the <see cref="ResourceId"/> resource, written by Visual Studio for container registries.</summary>
    public const string ResourceName = nameof(ResourceName);

    /// <summary><c>true</c> when the App Service runs on Linux, written by Visual Studio.</summary>
    public const string IsLinux = nameof(IsLinux);

    // Azure WebJobs (same names as the Web SDK's OneDeploy task)

    /// <summary>The WebJob's name; when set, a Zip/One deploy profile deploys a WebJob instead of the app.</summary>
    public const string WebJobName = nameof(WebJobName);

    /// <summary><c>Continuous</c> or <c>Triggered</c>.</summary>
    public const string WebJobType = nameof(WebJobType);

    // SDK container publishing (https://learn.microsoft.com/dotnet/core/containers/publish-configuration)

    /// <summary>Where to push the image; empty means the local container tool.</summary>
    public const string ContainerRegistry = nameof(ContainerRegistry);

    /// <summary>
    /// The registry as Visual Studio writes it (e.g. <c>contoso.azurecr.io</c>, or <c>https://registry.hub.docker.com/contoso</c>
    /// in older profiles). The SDK uses it as <see cref="ContainerRegistry"/>.
    /// </summary>
    public const string RegistryUrl = nameof(RegistryUrl);

    /// <summary>How Visual Studio builds the image: <c>NetSdk</c> for the SDK's container support.</summary>
    public const string ContainerPublishMethod = nameof(ContainerPublishMethod);

    /// <summary>The value of <see cref="PublishProvider"/> for container registry profiles (Visual Studio).</summary>
    public const string ContainerRegistryProvider = "ContainerRegistry";

    /// <summary>
    /// The registry of an Azure app's image (Visual Studio writes <see cref="ResourceId"/> for the app itself), e.g.
    /// <c>/subscriptions/{id}/resourceGroups/{group}/providers/Microsoft.ContainerRegistry/registries/{name}</c>.
    /// </summary>
    public const string ContainerResourceId = nameof(ContainerResourceId);

    public const string ContainerResourceName = nameof(ContainerResourceName);

    /// <summary>The image name, e.g. <c>contoso/api</c>.</summary>
    public const string ContainerRepository = nameof(ContainerRepository);

    /// <summary>Semicolon-separated tags, e.g. <c>1.2.0;latest</c>.</summary>
    public const string ContainerImageTags = nameof(ContainerImageTags);

    /// <summary>A single tag (the SDK's other tag property).</summary>
    public const string ContainerImageTag = nameof(ContainerImageTag);

    /// <summary>A single tag as Visual Studio writes it. The SDK uses it as <see cref="ContainerImageTag"/>.</summary>
    public const string PublishImageTag = nameof(PublishImageTag);

    /// <summary>Write the image to this .tar.gz file (or folder) instead of pushing it.</summary>
    public const string ContainerArchiveOutputPath = nameof(ContainerArchiveOutputPath);

    /// <summary>The tool local images are loaded into: <c>Docker</c>, <c>Podman</c>, <c>Wslc</c> or <c>MacOSContainer</c>; empty lets the SDK choose.</summary>
    public const string LocalRegistry = nameof(LocalRegistry);

    // .NET MAUI (https://learn.microsoft.com/dotnet/maui/android/deployment/publish-cli)

    /// <summary><c>aab</c> (Google Play), <c>apk</c> (ad-hoc installs) or <c>aab;apk</c>.</summary>
    public const string AndroidPackageFormats = nameof(AndroidPackageFormats);

    /// <summary><c>true</c> to sign with <see cref="AndroidSigningKeyStore"/>.</summary>
    public const string AndroidKeyStore = nameof(AndroidKeyStore);

    public const string AndroidSigningKeyStore = nameof(AndroidSigningKeyStore);

    public const string AndroidSigningKeyAlias = nameof(AndroidSigningKeyAlias);

    public const string AndroidSigningKeyPass = nameof(AndroidSigningKeyPass);

    public const string AndroidSigningStorePass = nameof(AndroidSigningStorePass);

    /// <summary>The iOS signing identity, e.g. <c>Apple Distribution: Contoso (TEAMID)</c>.</summary>
    public const string CodesignKey = nameof(CodesignKey);

    /// <summary>The iOS provisioning profile name.</summary>
    public const string CodesignProvision = nameof(CodesignProvision);

    /// <summary><c>true</c> to produce the .ipa on iOS.</summary>
    public const string ArchiveOnBuild = nameof(ArchiveOnBuild);

    /// <summary>The user-visible version, e.g. <c>1.2.0</c>.</summary>
    public const string ApplicationDisplayVersion = nameof(ApplicationDisplayVersion);

    /// <summary>The build number (Android versionCode / iOS CFBundleVersion).</summary>
    public const string ApplicationVersion = nameof(ApplicationVersion);

    /// <summary>The value of <see cref="PublishProvider"/> for MAUI Android profiles (with <c>WebPublishMethod=Custom</c>).</summary>
    public const string MauiAndroidProvider = "MauiAndroid";

    /// <summary>The value of <see cref="PublishProvider"/> for MAUI iOS profiles (with <c>WebPublishMethod=Custom</c>).</summary>
    public const string MauiIosProvider = "MauiIos";

    // Pubwiz-only settings (Visual Studio ignores unknown properties)

    /// <summary>The value of <see cref="PublishProvider"/> for SFTP profiles (with <c>WebPublishMethod=Custom</c>).</summary>
    public const string SftpProvider = "Sftp";

    /// <summary>FTP security override: Auto, None, Explicit or Implicit. By default it follows the URL scheme.</summary>
    public const string PubwizFtpSecurity = nameof(PubwizFtpSecurity);

    /// <summary>
    /// Zip the published app into this file (relative to the project folder). Set on <c>FileSystem</c> profiles,
    /// so Visual Studio still opens them as folder profiles.
    /// </summary>
    public const string PubwizZipFile = nameof(PubwizZipFile);

    /// <summary>Upload app_offline.htm while uploading (true/false).</summary>
    public const string PubwizUseAppOffline = nameof(PubwizUseAppOffline);

    /// <summary>Private key file for SFTP; the password is then used as the key's passphrase, if any.</summary>
    public const string PubwizSshPrivateKeyFile = nameof(PubwizSshPrivateKeyFile);

    /// <summary>
    /// A command to run on the server over SSH before uploading (SFTP profiles), e.g. <c>sudo systemctl stop shop</c>.
    /// It runs in the server's shell (bash, cmd or PowerShell); <c>$(ProjectName)</c> and the other
    /// <see cref="Publishing.ProfileVariables"/> are filled in first.
    /// </summary>
    public const string PubwizSshPreDeployCommand = nameof(PubwizSshPreDeployCommand);

    /// <summary>A command to run on the server over SSH after uploading (SFTP profiles), e.g. <c>sudo systemctl restart shop</c>.</summary>
    public const string PubwizSshPostDeployCommand = nameof(PubwizSshPostDeployCommand);

    /// <summary><c>AzCli</c> to sign in with an az token instead of publishing credentials (the default when there's no user name).</summary>
    public const string PubwizAzureAuthentication = nameof(PubwizAzureAuthentication);

    /// <summary>The Azure subscription of the app, for <c>az</c> commands.</summary>
    public const string PubwizAzureSubscriptionId = nameof(PubwizAzureSubscriptionId);

    public const string PubwizAzureResourceGroup = nameof(PubwizAzureResourceGroup);

    public const string PubwizAzureAppName = nameof(PubwizAzureAppName);

    /// <summary>
    /// <c>true</c> when the App Service runs on Linux (WebJobs then get a run.sh instead of run.cmd). Written by
    /// earlier Pubwiz versions; new profiles use <see cref="IsLinux"/>.
    /// </summary>
    public const string PubwizAzureLinux = nameof(PubwizAzureLinux);

    /// <summary>A CRON schedule for triggered WebJobs, written to settings.job, e.g. <c>0 */15 * * * *</c>.</summary>
    public const string PubwizWebJobSchedule = nameof(PubwizWebJobSchedule);

    /// <summary><c>Sdk</c> (default, dotnet publish -t:PublishContainer) or <c>Dockerfile</c> (docker/podman build).</summary>
    public const string PubwizContainerBuilder = nameof(PubwizContainerBuilder);

    /// <summary>The Dockerfile, relative to the project folder.</summary>
    public const string PubwizDockerfile = nameof(PubwizDockerfile);

    /// <summary>The docker build context, relative to the project folder (often the solution folder: <c>..</c>).</summary>
    public const string PubwizDockerContext = nameof(PubwizDockerContext);

    /// <summary>After pushing, point an Azure app at the image: <c>AppService</c> or <c>ContainerApp</c>.</summary>
    public const string PubwizAzureContainerHost = nameof(PubwizAzureContainerHost);

    /// <summary>The value of <see cref="PublishProvider"/> for Azure Static Web Apps profiles (with <c>WebPublishMethod=Custom</c>).</summary>
    public const string AzureStaticWebAppProvider = "AzureStaticWebApp";

    /// <summary>A Static Web Apps preview environment to deploy to, e.g. <c>staging</c>; empty means production.</summary>
    public const string PubwizStaticWebAppEnvironment = nameof(PubwizStaticWebAppEnvironment);
}
