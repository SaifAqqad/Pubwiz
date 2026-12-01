using Pubwiz.Core.Profiles;
using System.Diagnostics;

namespace Pubwiz.Core.Publishing;

/// <summary>
/// Creates publish jobs and runs them, one or several at a time.
/// </summary>
public sealed class PublishRunner(IEnumerable<IPublishTarget> targets)
{
    private readonly IReadOnlyList<IPublishTarget> _targets = targets.ToList();

    /// <summary>The target that publishes <paramref name="profile"/>, or <c>null</c> when none does yet.</summary>
    public IPublishTarget? FindTarget(PublishProfile profile) => _targets.FirstOrDefault(t => t.CanPublish(profile));

    /// <summary>
    /// <c>true</c> when publishing with <paramref name="profile"/> needs a deployment password. A profile that can't
    /// publish from here fails straight away, so it never needs one.
    /// </summary>
    public bool NeedsPassword(PublishProfile profile) =>
        FindTarget(profile) is { } target && target.GetSetupError(profile) is null && target.RequiresPassword(profile);

    /// <summary>
    /// Creates a job for a request. A profile no target supports (or can't run here) gives a job that fails straight away,
    /// so a batch still runs the other projects.
    /// </summary>
    public PublishJob CreateJob(PublishRequest request)
    {
        if (FindTarget(request.Profile) is not { } target)
        {
            return new PublishJob(request, targetType: null, steps: [], setupError: $"Publishing with '{request.Profile.Method}' profiles isn't supported yet.");
        }

        if (target.GetSetupError(request.Profile) is { } setupError)
        {
            return new PublishJob(request, target.Type, steps: [], setupError);
        }

        if (request.WhatIf && !target.SupportsWhatIf)
        {
            return new PublishJob(request, target.Type, steps: [], "A preview (--what-if) is only possible with Web Deploy profiles; nothing was published.");
        }

        request = request with { TargetPlatform = target.GetPlatform(request.Profile) };
        return new PublishJob(request, target.Type, target.CreateSteps(request), setupError: null);
    }

    /// <summary>
    /// Runs the jobs step by step (<see cref="PublishRequest.Order"/>): the jobs of a step run at the same time, and
    /// the next step starts when they're all finished. Failures are recorded on each job instead of being thrown,
    /// and don't stop the later steps.
    /// </summary>
    /// <param name="jobs">The jobs, in batch order.</param>
    /// <param name="maxParallelism">How many jobs of a step run at the same time at most (1 = one after another).</param>
    /// <param name="cancellationToken">Cancels the jobs.</param>
    /// <param name="syncDeploys">
    /// The jobs of a step wait for each other once they're built, and then deploy at the same moment (see
    /// <see cref="DeployGate"/>). A waiting job makes room for the next build, so <paramref name="maxParallelism"/> limits the
    /// builds and not the deploys. Jobs that run one after another don't wait.
    /// </param>
    public async Task RunAsync(IReadOnlyList<PublishJob> jobs, int maxParallelism, CancellationToken cancellationToken, bool syncDeploys = true)
    {
        if (jobs.Count == 0)
        {
            return;
        }

        maxParallelism = Math.Max(1, maxParallelism);
        var steps = jobs.GroupBy(j => j.Request.Order).OrderBy(step => step.Key).Select(step => step.ToList()).ToList();
        var isolateBuilds = BuildIsolation.IsNeeded(steps.Max(step => step.Count), maxParallelism);

        foreach (var step in steps)
        {
            var gate = syncDeploys && maxParallelism > 1 ? DeployGate.TryCreate(step) : null;
            await RunStepJobsAsync(step, maxParallelism, gate, isolateBuilds, cancellationToken);
        }
    }

    /// <summary>Runs the jobs of one step of the batch, starting them in order.</summary>
    private static async Task RunStepJobsAsync(IReadOnlyList<PublishJob> jobs, int maxParallelism, DeployGate? gate, bool isolateBuilds, CancellationToken cancellationToken)
    {
        using var slots = new SemaphoreSlim(maxParallelism);
        await Task.WhenAll(jobs.Select(RunInSlotAsync));

        async Task RunInSlotAsync(PublishJob job)
        {
            // The token isn't used for waiting: cancelling must still let every job mark itself as cancelled.
            await slots.WaitAsync(CancellationToken.None);
            var hasSlot = true;
            try
            {
                job.DeployGate = gate?.Includes(job) == true ? gate : null;
                await Task.Run(() => RunJobAsync(job, isolateBuilds, releaseSlot: ReleaseSlot, cancellationToken), CancellationToken.None);
            }
            finally
            {
                job.DeployGate?.Leave(job);
                ReleaseSlot();
            }

            void ReleaseSlot()
            {
                if (hasSlot)
                {
                    hasSlot = false;
                    slots.Release();
                }
            }
        }
    }

    /// <param name="job">The job.</param>
    /// <param name="isolateBuild">Build in the job's own folder (see <see cref="BuildIsolation"/>).</param>
    /// <param name="releaseSlot">Lets the next job start while this one waits to deploy.</param>
    /// <param name="cancellationToken">Cancels the job.</param>
    private static async Task RunJobAsync(PublishJob job, bool isolateBuild, Action releaseSlot, CancellationToken cancellationToken)
    {
        job.StartedAt = DateTimeOffset.Now;

        if (job.Error is not null)
        {
            job.Log.Info(job.Error);
            Finish(job, JobStatus.Failed);
            return;
        }

        job.Status = JobStatus.Running;
        job.Log.Info($"Publishing {job.Request.Project.Name} with profile '{job.Request.Profile.Name}' ({job.Request.EffectiveConfiguration})");

        var context = new PublishContext(job) { BuildDirectory = isolateBuild ? BuildIsolation.GetBuildDirectory(job.Request) : null };
        var deployStep = job.DeployGate is null ? null : job.Steps.First(step => step.IsDeploy);
        foreach (var step in job.Steps)
        {
            if (step == deployStep)
            {
                await WaitToDeployAsync(job, step, releaseSlot, cancellationToken);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                SkipRemaining(job);
                Finish(job, JobStatus.Cancelled);
                return;
            }

            if (!await RunStepAsync(job, step, context, cancellationToken))
            {
                SkipRemaining(job);
                Finish(job, cancellationToken.IsCancellationRequested ? JobStatus.Cancelled : JobStatus.Failed);
                return;
            }
        }

        Finish(job, JobStatus.Succeeded);
    }

    /// <summary>Waits until the projects deployed at the same time are ready too. Returns when cancelled, without throwing.</summary>
    private static async Task WaitToDeployAsync(PublishJob job, PublishStep step, Action releaseSlot, CancellationToken cancellationToken)
    {
        var gate = job.DeployGate!;
        var opened = gate.ArriveAsync(job, cancellationToken);
        releaseSlot();

        if (!opened.IsCompleted)
        {
            var stopwatch = Stopwatch.StartNew();
            step.Status = StepStatus.Waiting;
            job.Log.Info($"Ready to deploy. Waiting for {string.Join(", ", gate.NotReady)} to be built, so they're deployed at the same time");
            await opened.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            step.Status = StepStatus.Pending;
            job.Log.Info($"Waited {stopwatch.Elapsed.TotalSeconds:0}s");
        }

        if (!cancellationToken.IsCancellationRequested && gate.ReadyExcept(job) is { Count: > 0 } others)
        {
            job.Log.Info($"Deploying at the same time as {string.Join(", ", others)}");
        }
    }

    /// <returns><c>true</c> when the step succeeded.</returns>
    private static async Task<bool> RunStepAsync(PublishJob job, PublishStep step, PublishContext context, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        step.Status = StepStatus.Running;
        job.Log.CurrentStep = step.Name;
        job.Log.Info($"▶ {step.Name}");

        try
        {
            await step.ExecuteAsync(context, cancellationToken);
            step.Status = StepStatus.Succeeded;
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            step.Error = "Cancelled";
            step.Status = StepStatus.Failed;
            job.Error = "Cancelled";
            return false;
        }
        catch (Exception ex)
        {
            // Expected failures carry a user-facing message; anything else is a bug, so keep its type in the log.
            var message = ex is PublishStepException ? ex.Message : $"{ex.GetType().Name}: {ex.Message}";
            job.Log.Write(LogSource.Error, message);
            step.Error = message;
            step.Status = StepStatus.Failed;
            job.Error = message;
            return false;
        }
        finally
        {
            step.Duration = stopwatch.Elapsed;
            step.Detail = null;
            job.Log.CurrentStep = null;
        }
    }

    private static void SkipRemaining(PublishJob job)
    {
        foreach (var step in job.Steps.Where(s => s.Status == StepStatus.Pending))
        {
            step.Status = StepStatus.Skipped;
        }
    }

    private static void Finish(PublishJob job, JobStatus status)
    {
        job.Status = status;
        job.FinishedAt = DateTimeOffset.Now;
        job.Log.Info($"Finished: {status}");
    }
}
