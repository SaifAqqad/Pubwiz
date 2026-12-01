using Pubwiz.Core.Discovery;
using Pubwiz.Core.Profiles;
using Pubwiz.Core.Publishing;
using Pubwiz.Core.Targets;
using Pubwiz.Tool.Rendering;
using Spectre.Console;

namespace Pubwiz.Tool.Tests.Rendering;

/// <summary>A batch where Api is built and waits for Web, which is still building.</summary>
public sealed class WaitingToDeployTests : IAsyncLifetime
{
    private const int Width = 80;

    private readonly TaskCompletionSource _webBuild = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private List<PublishJob> _jobs = null!;
    private Task _run = null!;

    public async ValueTask InitializeAsync()
    {
        var runner = new PublishRunner([new Target(_webBuild.Task)]);
        _jobs = new[] { "Api", "Web" }.Select(name => runner.CreateJob(Request(name))).ToList();
        _run = runner.RunAsync(_jobs, maxParallelism: 2, CancellationToken.None);

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!_jobs[0].IsWaitingToDeploy || _jobs[1].Status != JobStatus.Running)
        {
            Assert.True(DateTime.UtcNow < deadline, "Api didn't get ready.");
            await Task.Delay(10);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _webBuild.TrySetResult();
        await _run;
    }

    [Fact]
    public void TheDeployStepSaysWhatItWaitsFor()
    {
        var lines = Lines(DashboardDetail.Full);

        Assert.Contains("  … Deploy  waiting for Web to be built", lines);
        Assert.Contains(lines, line => line.StartsWith("… Api ", StringComparison.Ordinal));
        Assert.Contains("Built projects wait to go live together (turn off with --no-sync-deploy)", lines);
    }

    [Fact]
    public void ShortViewsSayItToo()
    {
        Assert.Contains(Lines(DashboardDetail.RunningExpanded), line => line.StartsWith("… Api ", StringComparison.Ordinal) && line.Contains("waiting for Web"));
        Assert.Contains("… 1 built, waiting to deploy together: Api · for Web", Lines(DashboardDetail.Summarized));
        Assert.Equal("0/2 done · running: Web (Build) · built, waiting to deploy with the others: Api", DashboardLayout.ProgressLine(_jobs));
    }

    [Fact]
    public void EveryLineFitsTheWidth()
    {
        foreach (var detail in Enum.GetValues<DashboardDetail>())
        {
            Assert.All(Lines(detail), line => Assert.True(line.Length <= Width, line));
        }
    }

    [Fact]
    public void TheLogFollowsTheJobThatIsBuilding()
    {
        Assert.Same(_jobs[1], new LogFocus().Current(_jobs));
    }

    private List<string> Lines(DashboardDetail detail) =>
        DashboardLayout.Build(_jobs, new DashboardView(ShowLog: false, LogLines: 3, Width, Live: true), detail).Select(Markup.Remove).ToList();

    private static PublishRequest Request(string name)
    {
        var project = new ProjectInfo { Name = name, FilePath = Path.Combine(Path.GetTempPath(), name, $"{name}.csproj"), Kind = ProjectKind.Web };
        return new PublishRequest(project, new PublishProfile("Prod"));
    }

    private sealed class Target(Task webBuild) : IPublishTarget
    {
        public PublishTargetType Type => PublishTargetType.AzureAppService;

        public bool CanPublish(PublishProfile profile) => true;

        public bool RequiresPassword(PublishProfile profile) => false;

        public IReadOnlyList<PublishStep> CreateSteps(PublishRequest request) =>
            [new BuildStep(request.Project.Name == "Web" ? webBuild : Task.CompletedTask), new DeployStep()];
    }

    private sealed class BuildStep(Task build) : PublishStep("Build")
    {
        public override Task ExecuteAsync(PublishContext context, CancellationToken cancellationToken) => build;
    }

    private sealed class DeployStep() : PublishStep("Deploy")
    {
        public override bool IsDeploy => true;

        public override Task ExecuteAsync(PublishContext context, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
