using Pubwiz.Core.Dotnet;
using Pubwiz.Core.Infrastructure;
using Pubwiz.Core.Profiles;
using Pubwiz.Core.Publishing;
using Pubwiz.Core.Publishing.Steps;
using Pubwiz.Core.Targets.Azure.Kudu;

namespace Pubwiz.Core.Targets.Azure;

/// <summary>
/// Deploys to an App Service app or Function App through Kudu's zip ("one deploy") API.
/// </summary>
/// <remarks>
/// Also handles Web Deploy profiles of App Service apps (e.g. imported .publishsettings): their SCM site and
/// publishing credentials accept zip deploys too, which works on every OS, unlike msdeploy. Before deploying, the Azure
/// app is switched to the .NET version the app is built for when it runs another one (see <see cref="AppServiceDotnetVersion"/>).
/// </remarks>
public sealed class AzureAppServiceTarget(DotnetCli dotnet, KuduClient kudu, KuduCredentialsProvider credentials, AppServiceDotnetVersion dotnetVersion) : IPublishTarget
{
    public PublishTargetType Type => PublishTargetType.AzureAppService;

    public bool CanPublish(PublishProfile profile) => AzureProfile.IsAppService(profile) && !AzureProfile.IsWebJob(profile);

    public bool RequiresPassword(PublishProfile profile) => !AzureProfile.UsesAzCli(profile);

    public TargetPlatform GetPlatform(PublishProfile profile) => AzureProfile.GetPlatform(profile);

    public IReadOnlyList<PublishStep> CreateSteps(PublishRequest request)
    {
        var zipPath = StagingPublish.GetStagingDirectory(request) + ".zip";
        var checkDotnetVersion = dotnetVersion.CreateStep();
        return
        [
            StagingPublish.CreateStep(dotnet, request),
            new PackageZipStep(zipPath),
            checkDotnetVersion,
            new ZipDeployStep(kudu, credentials, AzureProfile.GetScmUrl(request.Profile), checkDotnetVersion),
            new SetDestinationStep(AzureProfile.GetSiteUrl(request.Profile))
        ];
    }

    /// <summary>Uploads the package and waits until Kudu has deployed it.</summary>
    /// <param name="checkDotnetVersion">The step before, which may have switched the app to another .NET version.</param>
    private sealed class ZipDeployStep(KuduClient kudu, KuduCredentialsProvider credentialsProvider, Uri scmUrl, CheckDotnetVersionStep checkDotnetVersion)
        : PublishStep("Deploy to App Service")
    {
        public override bool IsDeploy => true;

        public override async Task ExecuteAsync(PublishContext context, CancellationToken cancellationToken)
        {
            var credentials = await credentialsProvider.GetAsync(context, cancellationToken);

            // Switching the .NET version restarts the app and its Kudu site, so the upload waits longer for Kudu to be back.
            var client = checkDotnetVersion.SwitchedTo is null ? kudu : kudu.WithRetry(Retry.Restart);

            context.ReportDetail($"uploading to {scmUrl.Host}");
            try
            {
                var deployment = await client.PublishZipAsync(scmUrl, context.PackagePath!, credentials,
                    onUploadProgress: progress => context.ReportProgress(progress),
                    onStatus: status =>
                    {
                        context.ReportDetail(status.Status.ToString().ToLowerInvariant());
                        context.Log.Info($"Deployment {status.Id}: {status.Status} {status.StatusText}".TrimEnd());
                    },
                    onRetry: retry => context.ReportRetry("The upload", retry),
                    cancellationToken);

                context.Log.Info($"Deployment {deployment.Id} succeeded");
            }
            catch (KuduException ex)
            {
                throw new PublishStepException(ex.Message, ex);
            }
        }
    }
}
