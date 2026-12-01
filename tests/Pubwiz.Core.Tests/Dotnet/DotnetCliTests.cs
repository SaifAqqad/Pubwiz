using Pubwiz.Core.Dotnet;
using Pubwiz.Core.Infrastructure.Processes;

namespace Pubwiz.Core.Tests.Dotnet;

public class DotnetCliTests
{
    [Fact]
    public async Task PublishAsync_RunsWithoutTheMsBuildServer()
    {
        var runner = new RecordingRunner();
        var options = new DotnetPublishOptions("/src/App/App.csproj") { SecretProperties = new Dictionary<string, string> { ["PASSWORD"] = "secret" } };

        await new DotnetCli(runner, "dotnet").PublishAsync(options, onOutput: null, TestContext.Current.CancellationToken);

        Assert.Equal("false", runner.Spec!.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"]);
        Assert.Equal("0", runner.Spec.Environment["MSBUILDUSESERVER"]);
        Assert.Equal("secret", runner.Spec.Environment["PASSWORD"]);
    }

    private sealed class RecordingRunner : IProcessRunner
    {
        public ProcessSpec? Spec { get; private set; }

        public Task<ProcessResult> RunAsync(ProcessSpec spec, Action<ProcessOutputLine>? onOutput = null, CancellationToken cancellationToken = default)
        {
            Spec = spec;
            return Task.FromResult(new ProcessResult(0, string.Empty, string.Empty));
        }

        public Task<int> RunInteractiveAsync(ProcessSpec spec, CancellationToken cancellationToken = default) => Task.FromResult(0);
    }
}
