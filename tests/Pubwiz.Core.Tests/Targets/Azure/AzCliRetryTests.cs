using Pubwiz.Core.Infrastructure;
using Pubwiz.Core.Targets.Azure;
using Pubwiz.Core.Tests.TestHelpers;

namespace Pubwiz.Core.Tests.Targets.Azure;

public class AzCliRetryTests
{
    /// <summary>What az prints on Windows when another az command is just deleting the lock file of the token cache.</summary>
    private const string TokenCacheLocked = """
        ERROR: The command failed with an unexpected error. Here is the traceback:
        ERROR: [Errno 13] Permission denied: 'C:\\Users\\someone\\.azure\\msal_token_cache.bin.lockfile'
        Traceback (most recent call last):
          File "D:\a\_work\1\s\build_scripts\windows\artifacts\cli\Lib\site-packages\knack/cli.py", line 233, in invoke
          File "D:\a\_work\1\s\build_scripts\windows\artifacts\cli\Lib\site-packages\msal_extensions/cache_lock.py", line 45, in _try_to_create_lock_file
        PermissionError: [Errno 13] Permission denied: 'C:\\Users\\someone\\.azure\\msal_token_cache.bin.lockfile'
        To check existing issues, please visit: https://github.com/Azure/azure-cli/issues
        """;

    private const string NotSignedIn = "ERROR: Please run 'az login' to setup account.";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ALockedTokenCache_IsRetried()
    {
        var az = new FakeAzRunner()
            .FailOnce("account get-access-token", TokenCacheLocked)
            .FailOnce("account get-access-token", TokenCacheLocked)
            .Answer("account get-access-token", "token-1\n");
        var retries = new List<RetryAttempt>();

        var token = await az.CreateAzCli().GetAccessTokenAsync(retries.Add, Token);

        Assert.Equal("token-1", token);
        Assert.Equal([1, 2], retries.Select(r => r.Number));
        Assert.DoesNotContain("Traceback", retries[0].Error.Message);
    }

    [Fact]
    public async Task WhenItStaysLocked_TheErrorIsShortAndDoesntSuggestSigningIn()
    {
        var az = new FakeAzRunner();
        for (var i = 0; i < 10; i++)
        {
            az.FailOnce("account get-access-token", TokenCacheLocked);
        }

        var error = await Assert.ThrowsAsync<AzCliException>(() => az.CreateAzCli().GetAccessTokenAsync(cancellationToken: Token));

        Assert.Equal(6, az.Commands.Count); // the first attempt and 5 retries
        Assert.StartsWith("[Errno 13] Permission denied", error.Message);
        Assert.DoesNotContain("Traceback", error.Message);
        Assert.Contains("Traceback", error.Details);
        Assert.DoesNotContain("az login", error.SignInHint);
    }

    [Fact]
    public async Task OtherErrors_AreNotRetried()
    {
        var az = new FakeAzRunner().FailOnce("account get-access-token", NotSignedIn);

        var error = await Assert.ThrowsAsync<AzCliException>(() => az.CreateAzCli().GetAccessTokenAsync(cancellationToken: Token));

        Assert.Single(az.Commands);
        Assert.Contains("az login", error.SignInHint);
    }

    [Theory]
    [InlineData("ERROR: ('Connection aborted.', ConnectionResetError(10054, 'An existing connection was forcibly closed by the remote host'))", true)]
    [InlineData("ERROR: (TooManyRequests) The request is being throttled.", true)]
    [InlineData("PermissionError: [Errno 13] Permission denied: '/root/.azure/config'", false)]
    [InlineData("ERROR: (ResourceNotFound) The Resource 'contoso' was not found.", false)]
    [InlineData(NotSignedIn, false)]
    public void IsTransient_IsForErrorsThatPass(string error, bool expected)
    {
        Assert.Equal(expected, AzCliErrors.IsTransient(error));
    }

    [Fact]
    public async Task JobsThatNeedATokenAtTheSameTime_ShareOne()
    {
        var az = new FakeAzRunner { Duration = TimeSpan.FromMilliseconds(30) }.Answer("account get-access-token", "token-1");
        var cli = az.CreateAzCli();

        var tokens = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => cli.GetAccessTokenAsync(cancellationToken: Token)));

        Assert.All(tokens, token => Assert.Equal("token-1", token));
        Assert.Single(az.Commands);
    }

    [Fact]
    public async Task SwitchingSubscription_GetsANewToken()
    {
        var az = new FakeAzRunner().AnswerOnce("account get-access-token", "token-1").Answer("account get-access-token", "token-2").Answer("account set", "");
        var cli = az.CreateAzCli();

        await cli.GetAccessTokenAsync(cancellationToken: Token);
        await cli.SetSubscriptionAsync("sub-2", Token);

        Assert.Equal("token-2", await cli.GetAccessTokenAsync(cancellationToken: Token));
    }

    [Fact]
    public async Task ShortCommands_RunOneAtATime()
    {
        var az = new FakeAzRunner { Duration = TimeSpan.FromMilliseconds(30) }.Answer("acr login", "token");
        var cli = az.CreateAzCli();

        await Task.WhenAll(Enumerable.Range(0, 4).Select(i => cli.GetAcrAccessTokenAsync($"registry{i}", cancellationToken: Token)));

        Assert.Equal(1, az.MaxAtOnce);
    }

    [Fact]
    public async Task DeployCommands_RunAtTheSameTime()
    {
        var az = new FakeAzRunner { Duration = TimeSpan.FromMilliseconds(200) }.Answer("containerapp update", "");
        var cli = az.CreateAzCli();

        await Task.WhenAll(Enumerable.Range(0, 3).Select(i => cli.UpdateContainerAppImageAsync("rg", $"app{i}", "image", cancellationToken: Token)));

        Assert.Equal(3, az.MaxAtOnce);
    }
}
