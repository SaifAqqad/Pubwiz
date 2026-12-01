using Pubwiz.Core.Infrastructure;
using Pubwiz.Core.Infrastructure.Platform;
using Pubwiz.Core.Infrastructure.Processes;

namespace Pubwiz.Core.Targets.Containers;

/// <summary>Thrown when a docker/podman command fails.</summary>
public sealed class ContainerCliException(string message) : Exception(message);

/// <summary>
/// Wrapper around <c>docker</c> or <c>podman</c> (same commands) for the Dockerfile builder, logins, pushes and saves,
/// which also finds the OS's own container tools for the SDK.
/// </summary>
public sealed class ContainerCli(IProcessRunner processRunner)
{
    /// <summary>The tools that are installed and whose daemon/service answers, Docker first.</summary>
    /// <param name="includeNative">Look for the OS's own tool too (see <see cref="ContainerTools"/>).</param>
    /// <param name="cancellationToken">Cancels the checks.</param>
    public async Task<IReadOnlyList<ContainerTool>> DetectAsync(bool includeNative, CancellationToken cancellationToken = default)
    {
        var available = new List<ContainerTool>();
        foreach (var tool in Enum.GetValues<ContainerTool>().Where(tool => tool.RunsHere && (includeNative || !tool.IsNative)))
        {
            if (await IsRunningAsync(tool, cancellationToken))
            {
                available.Add(tool);
            }
        }

        return available;
    }

    /// <summary>Whether the tool is installed and its daemon/service answers.</summary>
    public async Task<bool> IsRunningAsync(ContainerTool tool, CancellationToken cancellationToken = default) =>
        FindExecutable(tool) is { } path
        && (await processRunner.RunAsync(new ProcessSpec(path, tool.StatusArguments), cancellationToken: cancellationToken)).Succeeded;

    /// <summary><c>build -f Dockerfile -t image:tag ... context</c>, streaming the build output.</summary>
    public async Task BuildAsync(ContainerTool tool, string dockerfile, string context, IReadOnlyList<string> imageNames, Action<ProcessOutputLine> onOutput, CancellationToken cancellationToken)
    {
        List<string> arguments = ["build", "-f", dockerfile];
        foreach (var image in imageNames)
        {
            arguments.AddRange(["-t", image]);
        }

        arguments.Add(context);
        await RunAsync(tool, arguments, stdin: null, onOutput, cancellationToken);
    }

    public Task PushAsync(ContainerTool tool, string imageName, Action<ProcessOutputLine> onOutput, CancellationToken cancellationToken) =>
        RunAsync(tool, ["push", imageName], stdin: null, onOutput, cancellationToken);

    /// <summary><c>save -o file image...</c>: writes the images to a tarball.</summary>
    public Task SaveAsync(ContainerTool tool, IReadOnlyList<string> imageNames, string outputPath, Action<ProcessOutputLine> onOutput, CancellationToken cancellationToken) =>
        RunAsync(tool, ["save", "-o", outputPath, .. imageNames], stdin: null, onOutput, cancellationToken);

    /// <summary>Signs in to a registry; the password goes through stdin so it isn't visible in the process list.</summary>
    public Task LoginAsync(ContainerTool tool, string registry, string userName, string password, CancellationToken cancellationToken) =>
        RunAsync(tool, ["login", registry, "--username", userName, "--password-stdin"], password, onOutput: null, cancellationToken);

    private async Task RunAsync(ContainerTool tool, IReadOnlyList<string> arguments, string? stdin, Action<ProcessOutputLine>? onOutput, CancellationToken cancellationToken)
    {
        var executable = FindExecutable(tool)
            ?? throw new PrerequisiteMissingException(tool.CommandName, $"Install {tool} or pick another container tool.");

        var result = await processRunner.RunAsync(new ProcessSpec(executable, arguments) { StandardInput = stdin }, onOutput, cancellationToken);
        if (!result.Succeeded)
        {
            var lastError = result.Error.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
            throw new ContainerCliException($"{tool.CommandName} {arguments[0]} failed: {lastError ?? $"exit code {result.ExitCode}"}");
        }
    }

    private static string? FindExecutable(ContainerTool tool) => ExecutableLocator.FindInPath(tool.CommandName);
}
