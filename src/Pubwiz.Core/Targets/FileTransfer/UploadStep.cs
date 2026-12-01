using Pubwiz.Core.Infrastructure;
using Pubwiz.Core.Publishing;

namespace Pubwiz.Core.Targets.FileTransfer;

/// <summary>
/// Uploads the publish folder with an <see cref="IFileUploader"/> (FTP, SFTP, ...), reporting progress per file.
/// </summary>
/// <param name="name">Step name, e.g. "Upload (FTP)".</param>
/// <param name="createUploader">
/// Creates the uploader; called when the step runs, so connections aren't opened early and a saved server login is
/// only read when it's needed.
/// </param>
/// <param name="remoteDirectory">The folder on the server.</param>
/// <param name="options">Mirror and app_offline.htm options.</param>
public sealed class UploadStep(string name, Func<PublishContext, CancellationToken, Task<IFileUploader>> createUploader, string remoteDirectory, UploadOptions options)
    : PublishStep(name)
{
    public override bool IsDeploy => true;

    internal Retry Retry { get; init; } = Retry.Network;

    /// <summary>
    /// Uploads, again with a new connection when it's lost. Uploading the same files twice does no harm, so a retry
    /// starts over.
    /// </summary>
    public override async Task ExecuteAsync(PublishContext context, CancellationToken cancellationToken)
    {
        try
        {
            await Retry.RunAsync(() => UploadAsync(context, cancellationToken), ex => ex is UploadException { IsTransient: true },
                retry => context.ReportRetry("The upload", retry), cancellationToken);
        }
        catch (UploadException ex)
        {
            throw new PublishStepException(ex.Message, ex);
        }
    }

    private async Task UploadAsync(PublishContext context, CancellationToken cancellationToken)
    {
        var localDirectory = context.OutputDirectory ?? throw new InvalidOperationException("Nothing was published to upload.");

        await using var uploader = await createUploader(context, cancellationToken);
        context.ReportDetail("connecting...");
        await uploader.ConnectAsync(cancellationToken);

        var lastLogged = -1;
        await uploader.UploadDirectoryAsync(localDirectory, remoteDirectory, options, progress =>
        {
            context.ReportProgress(progress.Fraction);
            context.ReportDetail(progress.CurrentFile);

            // One log line per file is plenty; progress callbacks can fire many times per file.
            if (progress.CurrentFile is not null && progress.FilesDone != lastLogged)
            {
                lastLogged = progress.FilesDone;
                context.Log.Info($"[{progress.FilesDone + 1}/{progress.FileCount}] {progress.CurrentFile}");
            }
        }, cancellationToken);

        context.Log.Info($"Uploaded {localDirectory} to {remoteDirectory}");
    }
}
