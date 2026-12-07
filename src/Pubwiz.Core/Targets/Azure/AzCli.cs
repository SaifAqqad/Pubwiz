using Pubwiz.Core.Infrastructure;
using Pubwiz.Core.Infrastructure.Platform;
using Pubwiz.Core.Infrastructure.Processes;
using System.Diagnostics;
using System.Text.Json;

namespace Pubwiz.Core.Targets.Azure;

/// <summary>
/// Thrown when an <c>az</c> command fails.
/// </summary>
/// <param name="message">What went wrong, without az's traceback.</param>
/// <param name="details">Everything az wrote to stderr, for the log.</param>
public sealed class AzCliException(string message, string? details = null) : Exception(message)
{
    /// <summary>Everything az wrote to stderr (a traceback, when az itself failed).</summary>
    public string Details { get; } = details ?? message;

    /// <summary>az couldn't use its token cache because other az commands were using it.</summary>
    public bool IsTokenCacheLocked => AzCliErrors.IsTokenCacheLocked(Details);

    /// <summary>What to do about it, for when getting a token or password failed.</summary>
    public string SignInHint => IsTokenCacheLocked
        ? "Another program is using the Azure CLI's token cache: close other az commands (and IDEs signed in to Azure) and try again."
        : "Run 'az login' and try again.";
}

/// <summary>
/// Wrapper around the Azure CLI (<c>az</c>), used for signing in, finding resources and getting access tokens.
/// </summary>
/// <remarks>
/// Every az command reads and locks the same token cache, and on Windows one can fail while another one is using it (see
/// <see cref="AzCliErrors.IsTokenCacheLocked"/>). A batch runs az for several projects at the same moment, so short
/// commands run one at a time, the access token is shared, and commands that fail for a passing reason run again.
/// </remarks>
public sealed class AzCli(IProcessRunner processRunner)
{
    /// <summary>The user name that goes with an ACR access token.</summary>
    public const string AcrTokenUserName = "00000000-0000-0000-0000-000000000000";

    /// <summary>The resource Kudu (SCM) access tokens are issued for.</summary>
    private const string ManagementResource = "https://management.azure.com/";

    /// <summary>
    /// How long an access token is reused: enough for the projects of a batch to share one. az gives out tokens that are
    /// valid for at least 5 minutes more, so a reused one doesn't expire in between.
    /// </summary>
    private static readonly TimeSpan AccessTokenReuse = TimeSpan.FromMinutes(1);

    private Lazy<string?> _executablePath = new(() => ExecutableLocator.FindInPath("az"));

    /// <summary>Held while a short az command runs, so there's only one at a time.</summary>
    private readonly SemaphoreSlim _commandLock = new(1, 1);

    /// <summary>Held while getting the access token, so the jobs that need it at the same time ask az once.</summary>
    private readonly SemaphoreSlim _accessTokenLock = new(1, 1);

    private (string Token, long Timestamp)? _accessToken;

    /// <summary>The token cache is only locked for a moment, so the first retries come quickly.</summary>
    private readonly Retry _retry = new(TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8));

    /// <summary>For tests: runs <paramref name="executablePath"/> instead of looking for az, and retries without waiting.</summary>
    internal AzCli(IProcessRunner processRunner, string executablePath) : this(processRunner)
    {
        _executablePath = new Lazy<string?>(() => executablePath);
        _retry = Retry.Immediate(count: 5);
    }

    public bool IsInstalled => _executablePath.Value is not null;

    /// <summary>Looks for az again, e.g. right after installing it.</summary>
    /// <returns><c>true</c> when it's installed now.</returns>
    public bool Refresh()
    {
        // The Windows installer adds az to the saved PATH, which this process doesn't see yet.
        EnvironmentVariables.ReloadSavedPath();
        _executablePath = new Lazy<string?>(() => ExecutableLocator.FindInPath("az"));
        return IsInstalled;
    }

    /// <returns>The active subscription, or <c>null</c> when nobody is signed in.</returns>
    public async Task<AzureSubscription?> GetCurrentAccountAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(["account", "show", "-o", "json"], cancellationToken);
        return result.Succeeded ? Deserialize<AzureSubscription>(result.Output) : null;
    }

    /// <summary>
    /// Signs in with <c>az login</c>, attached to the terminal so the user sees the browser prompt or the device code.
    /// </summary>
    /// <param name="useDeviceCode">Show a code to enter on another device instead of opening a browser (SSH sessions, no desktop).</param>
    /// <param name="tenant">Sign in to a specific tenant (ID or domain).</param>
    /// <param name="cancellationToken">Cancels the login.</param>
    public async Task LoginAsync(bool useDeviceCode, string? tenant, CancellationToken cancellationToken = default)
    {
        List<string> arguments = ["login", "-o", "none"];
        if (useDeviceCode)
        {
            arguments.Add("--use-device-code");
        }

        if (tenant is not null)
        {
            arguments.AddRange(["--tenant", tenant]);
        }

        var exitCode = await processRunner.RunInteractiveAsync(CreateSpec(arguments), cancellationToken);
        _accessToken = null;
        if (exitCode != 0)
        {
            throw new AzCliException($"az login failed with exit code {exitCode}");
        }
    }

    public async Task<IReadOnlyList<AzureSubscription>> ListSubscriptionsAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(["account", "list", "-o", "json"], cancellationToken);
        EnsureSucceeded(result, "az account list");
        return Deserialize<List<AzureSubscription>>(result.Output) ?? [];
    }

    public async Task SetSubscriptionAsync(string subscriptionId, CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(["account", "set", "--subscription", subscriptionId], cancellationToken);
        _accessToken = null; // another subscription can be in another tenant
        EnsureSucceeded(result, "az account set");
    }

    /// <summary>App Service apps and Function Apps in the active subscription, sorted by name.</summary>
    /// <remarks><c>az webapp list</c> leaves Function Apps out, so both lists are read and merged.</remarks>
    /// <param name="subscriptionId">Another subscription than the active one.</param>
    /// <param name="cancellationToken">Cancels the az commands.</param>
    public async Task<IReadOnlyList<AzureWebApp>> ListWebAppsAsync(string? subscriptionId = null, CancellationToken cancellationToken = default)
    {
        const string query = "[].{name:name, resourceGroup:resourceGroup, kind:kind, defaultHostName:defaultHostName, state:state}";
        string[] subscription = subscriptionId is null ? [] : ["--subscription", subscriptionId];

        var webApps = RunAsync(["webapp", "list", "--query", query, "-o", "json", .. subscription], cancellationToken);
        var functionApps = RunAsync(["functionapp", "list", "--query", query, "-o", "json", .. subscription], cancellationToken);
        var results = await Task.WhenAll(webApps, functionApps);

        EnsureSucceeded(results[0], "az webapp list");
        EnsureSucceeded(results[1], "az functionapp list");

        return results
            .SelectMany(r => Deserialize<List<AzureWebApp>>(r.Output) ?? [])
            .DistinctBy(app => (app.ResourceGroup.ToLowerInvariant(), app.Name.ToLowerInvariant()))
            .OrderBy(app => app.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// App Service apps and Function Apps with their deployment slots, sorted by name, in one Azure Resource Graph query:
    /// much faster than <see cref="ListWebAppsAsync"/> and then <see cref="ListDeploymentSlotsAsync"/> for each app.
    /// </summary>
    /// <remarks>
    /// Resource Graph is updated with a short delay (usually under a minute), so an app or slot created moments ago may
    /// be missing; <see cref="ListWebAppsAsync"/> and <see cref="ListDeploymentSlotsAsync"/> are always up to date.
    /// </remarks>
    public async Task<IReadOnlyList<AzureWebApp>> ListWebAppsWithSlotsAsync(string subscriptionId, CancellationToken cancellationToken = default)
    {
        var rows = await QueryResourceGraphAsync<WebAppsQuery.Row>(subscriptionId, WebAppsQuery.Query, cancellationToken);
        return WebAppsQuery.ToWebApps(rows);
    }

    /// <summary>
    /// Runs an Azure Resource Graph query (KQL) over one subscription, and reads every page of the results.
    /// It goes through <c>az rest</c>, which signs the request in like any az command; <c>az graph</c> would need an extension.
    /// </summary>
    /// <typeparam name="T">A row of the results, with a property for each column.</typeparam>
    internal async Task<IReadOnlyList<T>> QueryResourceGraphAsync<T>(string subscriptionId, string query, CancellationToken cancellationToken)
    {
        // The body goes in a file: on Windows az is a .cmd script, and cmd.exe would mangle the quotes and pipes of the JSON.
        var bodyPath = Path.GetTempFileName();
        try
        {
            var rows = new List<T>();
            string? skipToken = null;
            do
            {
                var request = new ResourceGraphRequest([subscriptionId], query, new ResourceGraphOptions(ResourceGraphRequest.PageSize, skipToken));
                await File.WriteAllTextAsync(bodyPath, JsonSerializer.Serialize(request), cancellationToken);

                var result = await RunAsync(["rest", "--method", "post", "--url", ResourceGraphRequest.Url, "--body", $"@{bodyPath}", "-o", "json"],
                    cancellationToken);
                EnsureSucceeded(result, "az rest (Resource Graph)");

                var page = Deserialize<ResourceGraphResponse<T>>(result.Output) ?? throw new AzCliException("Resource Graph returned no results.");
                rows.AddRange(page.Data);
                skipToken = page.SkipToken;
            } while (skipToken is not null);

            return rows;
        }
        finally
        {
            File.Delete(bodyPath);
        }
    }

    /// <summary>The deployment slots of an App Service app or Function App, sorted by name; the production slot isn't one of them.</summary>
    /// <remarks>
    /// <c>az functionapp deployment slot list</c> runs the same code, but fails for Flex Consumption apps instead of
    /// returning no slots, so the webapp command is used for both.
    /// </remarks>
    public async Task<IReadOnlyList<AzureDeploymentSlot>> ListDeploymentSlotsAsync(string resourceGroup, string appName, CancellationToken cancellationToken = default)
    {
        const string query = "[].{name:name, defaultHostName:defaultHostName, state:state}";
        var result = await RunAsync(["webapp", "deployment", "slot", "list", "--resource-group", resourceGroup, "--name", appName, "--query", query, "-o", "json"],
            cancellationToken);
        EnsureSucceeded(result, "az webapp deployment slot list");

        // az lists a slot as "staging"; the resource's own name is "contoso/staging".
        return (Deserialize<List<AzureDeploymentSlot>>(result.Output) ?? [])
            .Select(slot => slot with { Name = slot.Name.Split('/')[^1] })
            .OrderBy(slot => slot.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<IReadOnlyList<AzureContainerRegistry>> ListContainerRegistriesAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(["acr", "list", "--query", "[].{name:name, resourceGroup:resourceGroup, loginServer:loginServer}", "-o", "json"], cancellationToken);
        EnsureSucceeded(result, "az acr list");
        return (Deserialize<List<AzureContainerRegistry>>(result.Output) ?? []).OrderBy(r => r.LoginServer, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// A registry token for pushing to an Azure Container Registry without docker
    /// (<c>az acr login --expose-token</c>). Use it with the user name <see cref="AcrTokenUserName"/>.
    /// </summary>
    public async Task<string> GetAcrAccessTokenAsync(string registryName, Action<RetryAttempt>? onRetry = null, CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(["acr", "login", "--name", registryName, "--expose-token", "--query", "accessToken", "-o", "tsv"], cancellationToken, onRetry);
        EnsureSucceeded(result, "az acr login");
        return result.Output.Trim();
    }

    public async Task<IReadOnlyList<AzureContainerApp>> ListContainerAppsAsync(CancellationToken cancellationToken = default)
    {
        const string query = "[].{name:name, resourceGroup:resourceGroup, fqdn:properties.configuration.ingress.fqdn}";
        var result = await RunAsync(["containerapp", "list", "--query", query, "-o", "json"], cancellationToken);
        EnsureSucceeded(result, "az containerapp list");
        return (Deserialize<List<AzureContainerApp>>(result.Output) ?? []).OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<IReadOnlyList<AzureStaticWebApp>> ListStaticWebAppsAsync(CancellationToken cancellationToken = default)
    {
        const string query = "[].{name:name, resourceGroup:resourceGroup, defaultHostname:defaultHostname, sku:sku.name}";
        var result = await RunAsync(["staticwebapp", "list", "--query", query, "-o", "json"], cancellationToken);
        EnsureSucceeded(result, "az staticwebapp list");
        return (Deserialize<List<AzureStaticWebApp>>(result.Output) ?? []).OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>A Static Web App's deployment token (what <c>swa deploy</c> gets the same way).</summary>
    public async Task<string> GetStaticWebAppDeploymentTokenAsync(string resourceGroup, string name, string? subscriptionId, Action<RetryAttempt>? onRetry = null, CancellationToken cancellationToken = default)
    {
        List<string> arguments = ["staticwebapp", "secrets", "list", "--name", name, "--resource-group", resourceGroup, "--query", "properties.apiKey", "-o", "tsv"];
        if (subscriptionId is not null)
        {
            arguments.AddRange(["--subscription", subscriptionId]);
        }

        var result = await RunAsync(arguments, cancellationToken, onRetry);
        EnsureSucceeded(result, "az staticwebapp secrets list");
        return result.Output.Trim();
    }

    /// <summary>Points an App Service (container) app, or one of its deployment slots, at a new image.</summary>
    /// <param name="app">The app, with its slot (<c>null</c> for production).</param>
    /// <param name="image">The image, e.g. <c>contoso.azurecr.io/api:latest</c>.</param>
    /// <param name="onRetry">Called when az is run again because it failed for a passing reason.</param>
    /// <param name="cancellationToken">Cancels the az command.</param>
    public async Task SetWebAppImageAsync(AzureAppReference app, string image, Action<RetryAttempt>? onRetry = null, CancellationToken cancellationToken = default)
    {
        List<string> arguments = ["webapp", "config", "container", "set", "--resource-group", app.ResourceGroup, "--name", app.Name, "--container-image-name", image];
        if (app.Slot is not null)
        {
            arguments.AddRange(["--slot", app.Slot]);
        }

        if (app.SubscriptionId is not null)
        {
            arguments.AddRange(["--subscription", app.SubscriptionId]);
        }

        var result = await RunDeployAsync(arguments, cancellationToken, onRetry);
        EnsureSucceeded(result, "az webapp config container set");
    }

    /// <summary>Creates a new revision of a Container App running <paramref name="image"/>.</summary>
    public async Task UpdateContainerAppImageAsync(string resourceGroup, string appName, string image, Action<RetryAttempt>? onRetry = null, CancellationToken cancellationToken = default)
    {
        var result = await RunDeployAsync(["containerapp", "update", "--resource-group", resourceGroup, "--name", appName, "--image", image, "-o", "none"], cancellationToken, onRetry);
        EnsureSucceeded(result, "az containerapp update");
    }

    /// <summary>
    /// The app's publishing profiles (<c>az webapp deployment list-publishing-profiles</c>), which include the
    /// publishing user name and password. Works for Function Apps too.
    /// </summary>
    /// <remarks>
    /// Read as JSON: with <c>--xml</c>, az prints the XML as a quoted JSON string unless <c>-o tsv</c> is added too.
    /// </remarks>
    public async Task<IReadOnlyList<AzurePublishingProfile>> ListPublishingProfilesAsync(AzureAppReference app, CancellationToken cancellationToken = default)
    {
        List<string> arguments = ["webapp", "deployment", "list-publishing-profiles", "--name", app.Name, "--resource-group", app.ResourceGroup, "-o", "json"];
        if (app.Slot is not null)
        {
            arguments.AddRange(["--slot", app.Slot]);
        }

        if (app.SubscriptionId is not null)
        {
            arguments.AddRange(["--subscription", app.SubscriptionId]);
        }

        var result = await RunAsync(arguments, cancellationToken);
        EnsureSucceeded(result, "az webapp deployment list-publishing-profiles");
        return Deserialize<List<AzurePublishingProfile>>(result.Output) ?? [];
    }

    /// <summary>
    /// Whether the app's Kudu site accepts its publishing user name and password. Azure can turn this off
    /// ("SCM Basic Auth Publishing Credentials"), and then only Entra ID tokens work.
    /// </summary>
    public async Task<bool> IsScmBasicAuthAllowedAsync(AzureAppReference app, CancellationToken cancellationToken = default)
    {
        var parent = app.Slot is null ? $"sites/{app.Name}" : $"sites/{app.Name}/slots/{app.Slot}";
        List<string> arguments =
        [
            "resource", "show", "--resource-group", app.ResourceGroup, "--namespace", "Microsoft.Web",
            "--resource-type", "basicPublishingCredentialsPolicies", "--parent", parent, "--name", "scm",
            "--query", "properties.allow", "-o", "tsv"
        ];

        if (app.SubscriptionId is not null)
        {
            arguments.AddRange(["--subscription", app.SubscriptionId]);
        }

        var result = await RunAsync(arguments, cancellationToken);
        EnsureSucceeded(result, "az resource show");
        return !string.Equals(result.Output.Trim(), "false", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// What kind of app an App Service app or Function App (or one of its slots) is, and the settings that decide which
    /// .NET it runs (<c>linuxFxVersion</c>, <c>netFrameworkVersion</c>).
    /// </summary>
    public async Task<AzureAppRuntime> GetAppRuntimeAsync(AzureAppReference app, CancellationToken cancellationToken = default)
    {
        var resourceId = await GetResourceIdAsync(app, cancellationToken);
        var site = await RestGetAsync<AppServiceRest.Site>(resourceId, [], "app", cancellationToken);
        var config = await RestGetAsync<AppServiceRest.SiteConfigResource>(AppServiceRest.ConfigUrl(resourceId), [], "app settings", cancellationToken);

        return new AzureAppRuntime(site.Kind ?? string.Empty, config.Properties?.LinuxFxVersion, config.Properties?.NetFrameworkVersion,
            IsFlexConsumption: site.Properties?.FunctionAppConfig is { ValueKind: JsonValueKind.Object });
    }

    /// <summary>
    /// The runtime versions Azure offers for App Service apps or Function Apps on one OS (every language), as
    /// <c>az webapp list-runtimes</c> and <c>az functionapp list-runtimes</c> read them.
    /// </summary>
    /// <param name="functionApps">Function Apps' versions, else App Service apps'.</param>
    /// <param name="linux">Linux's versions, else Windows'.</param>
    /// <param name="cancellationToken">Cancels the az command.</param>
    public async Task<IReadOnlyList<AzureRuntimeStack>> ListRuntimeStacksAsync(bool functionApps, bool linux, CancellationToken cancellationToken = default)
    {
        var url = functionApps ? AppServiceRest.FunctionAppStacksUrl : AppServiceRest.WebAppStacksUrl;
        var stacks = await RestGetAsync<AppServiceRest.StackCollection>(url, [$"stackOsType={(linux ? "Linux" : "Windows")}"], "runtime versions", cancellationToken);
        return AppServiceRest.GetRuntimeVersions(stacks, linux, DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// Sets the runtime an app or slot runs: its <c>linuxFxVersion</c> on Linux (e.g. <c>DOTNETCORE|11.0</c>), or its
    /// <c>netFrameworkVersion</c> on Windows (e.g. <c>v11.0</c>). Nothing else in its config changes. The app restarts.
    /// </summary>
    /// <param name="app">The app, with its slot (<c>null</c> for production).</param>
    /// <param name="linux">Whether the app runs on Linux.</param>
    /// <param name="runtimeVersion">An <see cref="AzureRuntimeStack.RuntimeVersion"/>.</param>
    /// <param name="onRetry">Called when az is run again because it failed for a passing reason.</param>
    /// <param name="cancellationToken">Cancels the az command.</param>
    public async Task SetAppRuntimeAsync(AzureAppReference app, bool linux, string runtimeVersion, Action<RetryAttempt>? onRetry = null, CancellationToken cancellationToken = default)
    {
        var resourceId = await GetResourceIdAsync(app, cancellationToken);
        var patch = new AppServiceRest.SiteConfigPatch(new AppServiceRest.SiteConfigPatchProperties(
            LinuxFxVersion: linux ? runtimeVersion : null,
            NetFrameworkVersion: linux ? null : runtimeVersion));

        // The body goes in a file, like the Resource Graph query's: cmd.exe would take the | of DOTNETCORE|11.0 for a pipe.
        var bodyPath = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(bodyPath, JsonSerializer.Serialize(patch), cancellationToken);
            var result = await RunDeployAsync(
                ["rest", "--method", "patch", "--url", AppServiceRest.ConfigUrl(resourceId), "--url-parameters", $"api-version={AppServiceRest.ApiVersion}",
                    "--body", $"@{bodyPath}", "-o", "none"],
                cancellationToken, onRetry);
            EnsureSucceeded(result, "az rest (app settings)");
        }
        finally
        {
            File.Delete(bodyPath);
        }
    }

    /// <summary>The app's resource ID, in the active subscription when the reference names none.</summary>
    private async Task<string> GetResourceIdAsync(AzureAppReference app, CancellationToken cancellationToken)
    {
        var subscriptionId = app.SubscriptionId
            ?? (await GetCurrentAccountAsync(cancellationToken))?.Id
            ?? throw new AzCliException("az isn't signed in (run 'az login')");
        return AzureResourceIds.WebApp(subscriptionId, app.ResourceGroup, app.Name, app.Slot);
    }

    /// <summary>Reads an App Service (Microsoft.Web) resource with <c>az rest</c> (see <see cref="AppServiceRest"/>).</summary>
    /// <param name="url">A resource ID or provider path, without a host.</param>
    /// <param name="parameters">Query parameters besides the API version, e.g. <c>stackOsType=Linux</c>.</param>
    /// <param name="what">What's read, for errors, e.g. "app settings".</param>
    /// <param name="cancellationToken">Cancels the az command.</param>
    private async Task<T> RestGetAsync<T>(string url, IReadOnlyList<string> parameters, string what, CancellationToken cancellationToken)
    {
        var result = await RunAsync(
            ["rest", "--method", "get", "--url", url, "--url-parameters", $"api-version={AppServiceRest.ApiVersion}", .. parameters, "-o", "json"],
            cancellationToken);
        EnsureSucceeded(result, $"az rest ({what})");
        return Deserialize<T>(result.Output) ?? throw new AzCliException($"Azure returned no {what}.");
    }

    /// <summary>
    /// An Entra ID access token for Azure Resource Manager, which Kudu also accepts. Jobs that need one at about the
    /// same time share it.
    /// </summary>
    /// <param name="onRetry">Called when az is run again because it failed for a passing reason.</param>
    /// <param name="cancellationToken">Cancels the az command.</param>
    public async Task<string> GetAccessTokenAsync(Action<RetryAttempt>? onRetry = null, CancellationToken cancellationToken = default)
    {
        await _accessTokenLock.WaitAsync(cancellationToken);
        try
        {
            if (_accessToken is { } shared && Stopwatch.GetElapsedTime(shared.Timestamp) < AccessTokenReuse)
            {
                return shared.Token;
            }

            var result = await RunAsync(["account", "get-access-token", "--resource", ManagementResource, "--query", "accessToken", "-o", "tsv"], cancellationToken, onRetry);
            EnsureSucceeded(result, "az account get-access-token");

            var token = result.Output.Trim();
            _accessToken = (token, Stopwatch.GetTimestamp());
            return token;
        }
        finally
        {
            _accessTokenLock.Release();
        }
    }

    /// <summary>Runs a short az command when no other one is running, again when it fails for a passing reason.</summary>
    private Task<ProcessResult> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken, Action<RetryAttempt>? onRetry = null) =>
        RunWithRetriesAsync(async spec =>
        {
            // Waiting to retry doesn't hold the lock, so other commands go ahead.
            await _commandLock.WaitAsync(cancellationToken);
            try
            {
                return await processRunner.RunAsync(spec, onOutput: null, cancellationToken);
            }
            finally
            {
                _commandLock.Release();
            }
        }, arguments, onRetry, cancellationToken);

    /// <summary>
    /// Runs an az command that deploys something, which can take minutes: it doesn't wait for other commands (or make
    /// them wait), so a batch's apps are updated at the same time.
    /// </summary>
    private Task<ProcessResult> RunDeployAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken, Action<RetryAttempt>? onRetry) =>
        RunWithRetriesAsync(spec => processRunner.RunAsync(spec, onOutput: null, cancellationToken), arguments, onRetry, cancellationToken);

    /// <returns>The result of the last attempt, which may be a failure.</returns>
    private async Task<ProcessResult> RunWithRetriesAsync(Func<ProcessSpec, Task<ProcessResult>> run, IReadOnlyList<string> arguments,
        Action<RetryAttempt>? onRetry, CancellationToken cancellationToken)
    {
        var spec = CreateSpec(arguments);
        ProcessResult? last = null;
        try
        {
            return await _retry.RunAsync(async () =>
            {
                last = await run(spec);
                return last.Succeeded || !AzCliErrors.IsTransient(last.Error) ? last : throw CreateException(last, "az");
            }, ex => ex is AzCliException, onRetry, cancellationToken);
        }
        catch (AzCliException) when (last is not null)
        {
            // Out of retries: the caller decides what a failure means.
            return last;
        }
    }

    private ProcessSpec CreateSpec(IReadOnlyList<string> arguments)
    {
        var executable = _executablePath.Value ?? throw new PrerequisiteMissingException("Azure (az)", $"Install it: {AzCliInstallGuide.DocsUrl}");

        // Keep az from printing upgrade notices and colors in the middle of the output.
        return new ProcessSpec(executable, arguments)
        {
            Environment = new Dictionary<string, string?> { ["AZURE_CORE_ONLY_SHOW_ERRORS"] = "true", ["AZURE_CORE_NO_COLOR"] = "true" }
        };
    }

    private static void EnsureSucceeded(ProcessResult result, string command)
    {
        if (!result.Succeeded)
        {
            throw CreateException(result, command);
        }
    }

    private static AzCliException CreateException(ProcessResult result, string command)
    {
        var error = result.Error.Trim();
        return error.Length > 0
            ? new AzCliException(AzCliErrors.Summarize(error), error)
            : new AzCliException($"{command} failed with exit code {result.ExitCode}");
    }

    internal static T? Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json);
}
