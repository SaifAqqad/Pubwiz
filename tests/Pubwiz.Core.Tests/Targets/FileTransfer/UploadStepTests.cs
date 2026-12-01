using Pubwiz.Core.Infrastructure;
using Pubwiz.Core.Publishing;
using Pubwiz.Core.Targets.FileTransfer;
using Pubwiz.Core.Tests.TestHelpers;

namespace Pubwiz.Core.Tests.Targets.FileTransfer;

public class UploadStepTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ALostConnection_IsRetriedWithANewOne()
    {
        var connections = new List<FakeUploader>();
        var job = await RunAsync(() =>
        {
            connections.Add(new FakeUploader(connections.Count < 2 ? new UploadException("connection reset") { IsTransient = true } : null));
            return connections[^1];
        });

        Assert.Equal(JobStatus.Succeeded, job.Status);
        Assert.Equal(3, connections.Count);
        Assert.All(connections, connection => Assert.True(connection.IsDisposed));
        Assert.Contains(job.Log.Snapshot(), entry => entry.Text.Contains("retry 1 of 3") && entry.Text.Contains("connection reset"));
    }

    [Fact]
    public async Task ARejectedLogin_IsNot()
    {
        var count = 0;
        var job = await RunAsync(() =>
        {
            count++;
            return new FakeUploader(new UploadException("login incorrect"));
        });

        Assert.Equal("login incorrect", job.Error);
        Assert.Equal(1, count);
    }

    private static async Task<PublishJob> RunAsync(Func<IFileUploader> createUploader)
    {
        var build = new DelegateStep("Build", (context, _) =>
        {
            context.OutputDirectory = Path.GetTempPath();
            return Task.CompletedTask;
        });
        var upload = new UploadStep("Upload", (_, _) => Task.FromResult(createUploader()), "/", new UploadOptions(false, false)) { Retry = Retry.Immediate(count: 3) };
        var runner = new PublishRunner([new FakeTarget(build, upload)]);
        var job = runner.CreateJob(TestRequests.Create());

        await runner.RunAsync([job], maxParallelism: 1, Token);
        return job;
    }

    private sealed class FakeUploader(UploadException? error) : IFileUploader
    {
        public bool IsDisposed { get; private set; }

        public Task ConnectAsync(CancellationToken cancellationToken) => error is null ? Task.CompletedTask : Task.FromException(error);

        public Task UploadDirectoryAsync(string localDirectory, string remoteDirectory, UploadOptions options, Action<UploadProgress> onProgress, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public ValueTask DisposeAsync()
        {
            IsDisposed = true;
            return ValueTask.CompletedTask;
        }
    }
}
