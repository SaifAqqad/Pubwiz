using Pubwiz.Core.Profiles;
using Pubwiz.Core.Publishing;
using Pubwiz.Core.Targets;
using Pubwiz.Core.Tests.TestHelpers;

namespace Pubwiz.Core.Tests.Publishing;

/// <summary>Projects of a step that wait for each other before they deploy.</summary>
public class DeployGateTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private readonly Dictionary<string, TaskCompletionSource> _builds = [];
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _events = new();

    [Fact]
    public async Task ProjectsWaitUntilTheOthersAreBuilt()
    {
        var (runner, jobs) = Create("Api", "Worker", "Web");
        var run = runner.RunAsync(jobs, maxParallelism: int.MaxValue, Token);

        _builds["Api"].SetResult();
        await WaitUntilAsync(() => jobs[0].IsWaitingToDeploy);

        Assert.Equal(["Worker", "Web"], jobs[0].WaitingFor);
        Assert.Equal(StepStatus.Waiting, jobs[0].Steps[1].Status);
        Assert.DoesNotContain(_events, e => e.StartsWith("deploy", StringComparison.Ordinal));

        _builds["Web"].SetResult();
        await WaitUntilAsync(() => jobs[2].IsWaitingToDeploy);
        Assert.Equal(["Worker"], jobs[0].WaitingFor);

        _builds["Worker"].SetResult();
        await run;

        Assert.All(jobs, job => Assert.Equal(JobStatus.Succeeded, job.Status));
        Assert.All(_events.Take(3), e => Assert.StartsWith("built", e));
        Assert.Contains(jobs[0].Log.Snapshot(), entry => entry.Text == "Deploying at the same time as Worker, Web");
        Assert.Empty(jobs[0].WaitingFor);
    }

    [Fact]
    public async Task AFailedBuild_DoesntHoldUpTheOthers()
    {
        var (runner, jobs) = Create("Api", "Web");
        var run = runner.RunAsync(jobs, maxParallelism: int.MaxValue, Token);

        _builds["Api"].SetResult();
        await WaitUntilAsync(() => jobs[0].IsWaitingToDeploy);
        _builds["Web"].SetException(new PublishStepException("error CS1002"));
        await run;

        Assert.Equal(JobStatus.Succeeded, jobs[0].Status);
        Assert.Equal(JobStatus.Failed, jobs[1].Status);
    }

    [Fact]
    public async Task WaitingProjects_MakeRoomForTheNextBuild()
    {
        // 2 at a time: without giving up its place, App1 and App2 would wait for App3 forever.
        var (runner, jobs) = Create("App1", "App2", "App3", "App4", "App5");
        foreach (var build in _builds.Values)
        {
            build.SetResult();
        }

        await runner.RunAsync(jobs, maxParallelism: 2, Token).WaitAsync(TimeSpan.FromSeconds(10), Token);

        Assert.All(_events.Take(5), e => Assert.StartsWith("built", e));
        Assert.All(jobs, job => Assert.Equal(JobStatus.Succeeded, job.Status));
    }

    [Fact]
    public async Task WaitingProjects_DontLetMoreBuildsRunThanTheLimit()
    {
        var (runner, jobs) = Create("App1", "App2", "App3", "App4");
        var run = runner.RunAsync(jobs, maxParallelism: 2, Token);
        _builds["App1"].SetResult();
        await WaitUntilAsync(() => jobs[0].IsWaitingToDeploy && jobs[2].Status == JobStatus.Running);

        Assert.Equal(JobStatus.Queued, jobs[3].Status);
        Assert.Equal(["App2", "App3", "App4"], jobs[0].WaitingFor);

        foreach (var build in _builds.Values)
        {
            build.TrySetResult();
        }

        await run;
    }

    [Theory]
    [InlineData(int.MaxValue, false)] // --no-sync-deploy
    [InlineData(1, true)] // one after another
    public async Task ProjectsDeployOnTheirOwn_WhenTurnedOffOrOneAfterAnother(int maxParallelism, bool syncDeploys)
    {
        var (runner, jobs) = Create("Api", "Web");
        var run = runner.RunAsync(jobs, maxParallelism, Token, syncDeploys);

        _builds["Api"].SetResult();
        await WaitUntilAsync(() => jobs[0].IsFinished);
        Assert.Equal(["built Api", "deploy Api"], _events);

        _builds["Web"].SetResult();
        await run;
    }

    [Fact]
    public async Task ProjectsOfDifferentSteps_DontWaitForEachOther()
    {
        var (runner, jobs) = Create("Api", "Web");
        jobs = [jobs[0], runner.CreateJob(jobs[1].Request with { Order = 2 })];
        var run = runner.RunAsync(jobs, maxParallelism: int.MaxValue, Token);

        _builds["Api"].SetResult();
        await WaitUntilAsync(() => jobs[0].IsFinished);

        _builds["Web"].SetResult();
        await run;
    }

    [Fact]
    public async Task Cancelling_CancelsTheWaitingProjects()
    {
        using var cancellation = new CancellationTokenSource();
        var (runner, jobs) = Create("Api", "Web");
        var run = runner.RunAsync(jobs, maxParallelism: int.MaxValue, cancellation.Token);

        _builds["Api"].SetResult();
        await WaitUntilAsync(() => jobs[0].IsWaitingToDeploy);
        await cancellation.CancelAsync();
        await run;

        Assert.All(jobs, job => Assert.Equal(JobStatus.Cancelled, job.Status));
        Assert.Equal(StepStatus.Skipped, jobs[0].Steps[1].Status);
    }

    private (PublishRunner Runner, List<PublishJob> Jobs) Create(params string[] names)
    {
        var runner = new PublishRunner([new BuildAndDeployTarget(_builds, _events)]);
        var jobs = names.Select(name =>
        {
            _builds[name] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var request = TestRequests.Create();
            return runner.CreateJob(request with { Project = request.Project with { Name = name } });
        }).ToList();
        return (runner, jobs);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The batch didn't reach the expected state.");
            await Task.Delay(10, Token);
        }
    }

    /// <summary>A build that finishes when the test says so, then a deploy.</summary>
    private sealed class BuildAndDeployTarget(Dictionary<string, TaskCompletionSource> builds, System.Collections.Concurrent.ConcurrentQueue<string> events) : IPublishTarget
    {
        public PublishTargetType Type => PublishTargetType.Folder;

        public bool CanPublish(PublishProfile profile) => true;

        public bool RequiresPassword(PublishProfile profile) => false;

        public IReadOnlyList<PublishStep> CreateSteps(PublishRequest request) =>
        [
            new DelegateStep("Build", async (context, ct) =>
            {
                await builds[context.Request.Project.Name].Task.WaitAsync(ct);
                events.Enqueue($"built {context.Request.Project.Name}");
            }),
            new DelegateStep("Deploy", (context, _) =>
            {
                events.Enqueue($"deploy {context.Request.Project.Name}");
                return Task.CompletedTask;
            }) { Deploys = true }
        ];
    }
}
