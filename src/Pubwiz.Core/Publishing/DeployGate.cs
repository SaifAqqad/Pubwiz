namespace Pubwiz.Core.Publishing;

/// <summary>
/// Makes the projects published at the same time deploy at the same moment: each one is built and packaged, then waits
/// here until the others are ready too. Without it the fastest build would be live minutes before the slowest one.
/// </summary>
/// <remarks>
/// A job that fails (or is cancelled) before it's ready leaves the gate, so it doesn't hold up the others. Jobs without a
/// deploy step (a folder, a zip) don't take part.
/// </remarks>
internal sealed class DeployGate
{
    private readonly Lock _lock = new();
    private readonly IReadOnlyList<PublishJob> _jobs;
    private readonly HashSet<PublishJob> _notReady;
    private readonly List<PublishJob> _ready = [];
    private readonly TaskCompletionSource _open = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private DeployGate(IReadOnlyList<PublishJob> jobs)
    {
        _jobs = jobs;
        _notReady = [.. jobs];
    }

    /// <summary>A gate for the jobs of a step that deploy somewhere, or <c>null</c> when fewer than two do.</summary>
    public static DeployGate? TryCreate(IReadOnlyList<PublishJob> jobs)
    {
        var deploying = jobs.Where(TakesPart).ToList();
        return deploying.Count > 1 ? new DeployGate(deploying) : null;
    }

    /// <summary>The names of the projects that aren't built yet, in batch order.</summary>
    public IReadOnlyList<string> NotReady
    {
        get
        {
            lock (_lock)
            {
                return _jobs.Where(_notReady.Contains).Select(NameOf).ToList();
            }
        }
    }

    /// <summary>The names of the projects that are ready, without <paramref name="except"/>.</summary>
    public IReadOnlyList<string> ReadyExcept(PublishJob except)
    {
        lock (_lock)
        {
            return _jobs.Where(job => job != except && _ready.Contains(job)).Select(NameOf).ToList();
        }
    }

    public bool Includes(PublishJob job) => _jobs.Contains(job);

    /// <summary>Says that <paramref name="job"/> is ready to deploy.</summary>
    /// <returns>Completes once every job is ready (or out).</returns>
    public Task ArriveAsync(PublishJob job, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _ready.Add(job);
            Remove(job);
        }

        return _open.Task.WaitAsync(cancellationToken);
    }

    /// <summary>The job is finished, so nobody has to wait for it (any more).</summary>
    public void Leave(PublishJob job)
    {
        lock (_lock)
        {
            Remove(job);
        }
    }

    private void Remove(PublishJob job)
    {
        _notReady.Remove(job);
        if (_notReady.Count == 0)
        {
            _open.TrySetResult();
        }
    }

    /// <summary>A preview (<c>--what-if</c>) deploys nothing, and a job that can't run here fails straight away.</summary>
    private static bool TakesPart(PublishJob job) => job.Error is null && !job.Request.WhatIf && job.Steps.Any(step => step.IsDeploy);

    /// <summary>The project's name, with the profile when the project is published with several.</summary>
    private string NameOf(PublishJob job)
    {
        var name = job.Request.Project.Name;
        return _jobs.Count(other => other.Request.Project.Name == name) > 1 ? $"{name} ({job.Request.Profile.Name})" : name;
    }
}
