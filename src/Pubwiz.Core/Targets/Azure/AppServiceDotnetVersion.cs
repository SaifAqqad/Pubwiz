using Pubwiz.Core.Dotnet;
using Pubwiz.Core.Publishing;

namespace Pubwiz.Core.Targets.Azure;

/// <summary>
/// Makes an App Service app or Function App run the .NET version the published app is built for, right before it's
/// deployed, as Visual Studio does: an app built for .NET 11 switches an Azure app that runs .NET 10 to .NET 11 (and
/// the other way round), when Azure offers that version.
/// </summary>
/// <remarks>
/// <para>
/// Linux apps need it to start: each .NET version runs in its own image, and an app doesn't start on another major
/// version. On Windows the setting is what the portal shows, and Azure only installs the versions it offers.
/// </para>
/// <para>
/// Only .NET settings are changed: <c>DOTNETCORE|x</c> (and Function Apps' <c>DOTNET-ISOLATED|x</c> or <c>DOTNET|x</c>)
/// on Linux, and <c>vX.0</c> for .NET 5 and later on Windows. Apps set to something else (a container, another language,
/// .NET Framework's <c>v4.0</c>), Flex Consumption Function Apps and self-contained apps (which bring their own runtime)
/// are deployed as they are, and so are apps whose settings can't be read (az isn't signed in, too few permissions).
/// When a change is needed but Azure doesn't offer that version, or the change fails, the job stops before deploying:
/// the app wouldn't start.
/// </para>
/// </remarks>
public sealed class AppServiceDotnetVersion(AzCli az)
{
    private readonly AzureAppLocator _locator = new(az);

    private readonly Lock _stacksLock = new();

    /// <summary>The runtime versions Azure offers, by app type and OS, read once per run.</summary>
    private readonly Dictionary<(bool FunctionApps, bool Linux), Task<IReadOnlyList<AzureRuntimeStack>>> _stacks = [];

    /// <summary>The step that does it, to run right before the target's deploy step.</summary>
    internal CheckDotnetVersionStep CreateStep() => new(this);

    /// <summary>Switches the Azure app to the app's .NET version when they differ.</summary>
    /// <returns>The version the Azure app was switched to, or <c>null</c> when it was left as it is.</returns>
    /// <exception cref="PublishStepException">The Azure app needs another .NET version, and it can't be switched to it.</exception>
    internal async Task<AzureRuntimeStack?> MatchAsync(PublishContext context, CancellationToken cancellationToken)
    {
        var log = context.Log;
        if (context.OutputDirectory is not { } folder || RuntimeConfig.FindInFolder(folder) is not { } app)
        {
            log.Info("The app has no .runtimeconfig.json (e.g. a .NET Framework app), so the Azure app's .NET version isn't checked");
            return null;
        }

        if (app.IsSelfContained)
        {
            log.Info($"The app is self-contained (it brings .NET {app.MajorVersion} with it), so the Azure app's .NET version isn't checked");
            return null;
        }

        context.ReportDetail("finding the app in Azure...");
        var lookup = await _locator.FindAsync(context.Request.Profile, cancellationToken);
        if (lookup is AzureAppLookup.NotFound notFound)
        {
            log.Info($"The Azure app's .NET version isn't checked: {notFound.Reason}");
            return null;
        }

        var reference = ((AzureAppLookup.Found)lookup).App;
        var name = reference.DisplayName;

        context.ReportDetail($"reading {name}'s settings...");
        AzureAppRuntime runtime;
        try
        {
            runtime = await az.GetAppRuntimeAsync(reference, cancellationToken);
        }
        catch (AzCliException ex)
        {
            log.Write(LogSource.Error, ex.Details);
            log.Info($"{name}'s .NET version isn't checked: its settings couldn't be read ({AzureAppLocator.FirstLine(ex.Message)})");
            return null;
        }

        if (runtime.IsFlexConsumption)
        {
            log.Info($"{name} is a Flex Consumption Function App, whose .NET version isn't checked");
            return null;
        }

        if (DotnetVersionSetting.TryRead(runtime) is not { } current)
        {
            log.Info($"{name} isn't set to a .NET version ({DescribeSetting(runtime)}), so it's left as it is");
            return null;
        }

        if (current.MajorVersion == app.MajorVersion)
        {
            log.Info($"{name} runs .NET {app.MajorVersion} ({current.Value}), like the app");
            return null;
        }

        var service = runtime.IsFunctionApp ? "Azure Functions" : "Azure App Service";
        var mismatch = $"{name} runs {current.DisplayName}, but the app is built for .NET {app.MajorVersion}";

        context.ReportDetail($"checking which .NET versions {service} offers...");
        IReadOnlyList<AzureRuntimeStack> offered;
        try
        {
            offered = await GetRuntimeStacksAsync(runtime.IsFunctionApp, runtime.IsLinux, cancellationToken);
        }
        catch (AzCliException ex)
        {
            log.Write(LogSource.Error, ex.Details);
            throw new PublishStepException($"{mismatch}, and the .NET versions {service} offers couldn't be read ({AzureAppLocator.FirstLine(ex.Message)}).", ex);
        }

        if (current.FindOffered(offered, app.MajorVersion, runtime.IsFunctionApp) is not { } target)
        {
            var yet = current.MajorVersion < app.MajorVersion ? " yet" : string.Empty;
            var others = current.FindOfferedVersions(offered, runtime.IsFunctionApp);
            var offers = others.Count > 0 ? $" (it offers .NET {string.Join(", ", others)})" : string.Empty;
            throw new PublishStepException(
                $"{mismatch}, which {service} doesn't offer on {(runtime.IsLinux ? "Linux" : "Windows")}{yet}{offers}. " +
                "Build the app for a .NET version it offers, or publish it self-contained.");
        }

        log.Info($"{mismatch}: switching {name} to {target.DisplayText} ({target.RuntimeVersion}), which {service} offers");
        context.ReportDetail($"switching {name} to {target.DisplayText}...");
        try
        {
            await az.SetAppRuntimeAsync(reference, runtime.IsLinux, target.RuntimeVersion, retry => context.ReportRetry("az", retry), cancellationToken);
        }
        catch (AzCliException ex)
        {
            log.Write(LogSource.Error, ex.Details);
            throw new PublishStepException(
                $"Could not switch {name} to {target.DisplayText} ({AzureAppLocator.FirstLine(ex.Message)}). " +
                "Change its .NET version in the Azure portal, or publish the app self-contained.", ex);
        }

        log.Info($"{name} now runs {target.DisplayText}");
        return target;
    }

    /// <summary>The versions Azure offers, read once for all the jobs of a run; a failed read is tried again by the next job.</summary>
    private Task<IReadOnlyList<AzureRuntimeStack>> GetRuntimeStacksAsync(bool functionApps, bool linux, CancellationToken cancellationToken)
    {
        lock (_stacksLock)
        {
            if (!_stacks.TryGetValue((functionApps, linux), out var stacks) || stacks is { IsCompleted: true, IsCompletedSuccessfully: false })
            {
                _stacks[(functionApps, linux)] = stacks = az.ListRuntimeStacksAsync(functionApps, linux, cancellationToken);
            }

            return stacks;
        }
    }

    private static string DescribeSetting(AzureAppRuntime runtime) => runtime.IsLinux
        ? string.IsNullOrWhiteSpace(runtime.LinuxFxVersion) ? "it has no Linux stack" : $"Linux stack {runtime.LinuxFxVersion}"
        : string.IsNullOrWhiteSpace(runtime.NetFrameworkVersion) ? "it has no .NET version" : $".NET Framework version {runtime.NetFrameworkVersion}";
}

/// <summary>
/// The "Check .NET version" step of App Service deploys (see <see cref="AppServiceDotnetVersion"/>).
/// </summary>
/// <remarks>
/// Switching the version restarts the Azure app, so it counts as deploying: in a batch, it waits until the projects
/// deployed at the same time are built (see <see cref="DeployGate"/>).
/// </remarks>
internal sealed class CheckDotnetVersionStep(AppServiceDotnetVersion dotnetVersion) : PublishStep("Check .NET version")
{
    public override bool IsDeploy => true;

    /// <summary>The version the Azure app was switched to, or <c>null</c> when it was left as it is.</summary>
    public AzureRuntimeStack? SwitchedTo { get; private set; }

    public override async Task ExecuteAsync(PublishContext context, CancellationToken cancellationToken) =>
        SwitchedTo = await dotnetVersion.MatchAsync(context, cancellationToken);
}

/// <summary>An App Service app's .NET version setting.</summary>
/// <param name="Value">e.g. <c>DOTNETCORE|10.0</c> (Linux) or <c>v10.0</c> (Windows).</param>
/// <param name="IsLinux">Whether it's a Linux stack (<c>linuxFxVersion</c>) rather than Windows' <c>netFrameworkVersion</c>.</param>
/// <param name="Family">
/// What names the runtime: <c>DOTNETCORE</c>, <c>DOTNET-ISOLATED</c> or <c>DOTNET</c> on Linux, <c>v</c> on Windows.
/// </param>
/// <param name="MajorVersion">e.g. <c>10</c>; <c>null</c> for values without a version number (e.g. <c>DOTNETCORE|LTS</c>).</param>
internal sealed record DotnetVersionSetting(string Value, bool IsLinux, string Family, int? MajorVersion)
{
    /// <summary>
    /// The Linux stacks that run .NET: App Service's (<c>DOTNETCORE</c>, and <c>dotnet</c> from .NET 11), and Function
    /// Apps' isolated worker (<c>DOTNET-ISOLATED</c>) and in-process (<c>DOTNET</c>) ones.
    /// </summary>
    private static readonly string[] LinuxFamilies = ["DOTNETCORE", "DOTNET-ISOLATED", "DOTNET"];

    /// <summary>
    /// The first .NET version Windows apps have in <c>netFrameworkVersion</c> (<c>v5.0</c>); <c>v4.0</c> and <c>v2.0</c>
    /// are .NET Framework (which .NET Core 3.1 apps were set to as well).
    /// </summary>
    private const int FirstWindowsDotnet = 5;

    /// <summary>e.g. <c>.NET 10</c>, or the value when it has no version number.</summary>
    public string DisplayName => MajorVersion is { } major ? $".NET {major}" : Value;

    /// <returns>The app's .NET version setting, or <c>null</c> when it isn't set to run .NET.</returns>
    public static DotnetVersionSetting? TryRead(AzureAppRuntime runtime) => runtime.IsLinux
        ? TryParse(runtime.LinuxFxVersion, linux: true)
        : TryParse(runtime.NetFrameworkVersion, linux: false);

    /// <param name="value">A <c>linuxFxVersion</c> or <c>netFrameworkVersion</c>, or a runtime version Azure offers.</param>
    /// <param name="linux">Whether it's a Linux one.</param>
    public static DotnetVersionSetting? TryParse(string? value, bool linux)
    {
        value = value?.Trim();
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        if (!linux)
        {
            return value is ['v' or 'V', .. var version] && RuntimeConfig.ParseMajorVersion(version) is { } major && major >= FirstWindowsDotnet
                ? new DotnetVersionSetting(value, IsLinux: false, "v", major)
                : null;
        }

        var separator = value.IndexOf('|');
        if (separator <= 0)
        {
            return null;
        }

        var family = value[..separator];
        return LinuxFamilies.Contains(family, StringComparer.OrdinalIgnoreCase)
            ? new DotnetVersionSetting(value, IsLinux: true, family, RuntimeConfig.ParseMajorVersion(value[(separator + 1)..]))
            : null;
    }

    /// <summary>
    /// The version of the same kind (e.g. another <c>DOTNET-ISOLATED</c> one for an isolated worker Function App) that
    /// Azure offers for <paramref name="majorVersion"/>.
    /// </summary>
    /// <param name="offered">The versions Azure offers for the app's kind and OS.</param>
    /// <param name="majorVersion">The .NET version the app is built for.</param>
    /// <param name="functionApp">Whether it's a Function App, where <c>DOTNET</c> is the in-process model.</param>
    /// <returns>The version, or <c>null</c> when Azure doesn't offer it.</returns>
    public AzureRuntimeStack? FindOffered(IEnumerable<AzureRuntimeStack> offered, int majorVersion, bool functionApp) =>
        offered.FirstOrDefault(stack => OfferedVersionOfTheSameKind(stack, functionApp) is { } version && version.MajorVersion == majorVersion);

    /// <summary>The .NET versions of the same kind that Azure offers, newest first, e.g. for an error.</summary>
    public IReadOnlyList<int> FindOfferedVersions(IEnumerable<AzureRuntimeStack> offered, bool functionApp) => offered
        .Select(stack => OfferedVersionOfTheSameKind(stack, functionApp)?.MajorVersion)
        .OfType<int>()
        .Distinct()
        .OrderDescending()
        .ToList();

    /// <returns>The version of an offered stack, when Azure offers it and it's of the same kind as this setting.</returns>
    private DotnetVersionSetting? OfferedVersionOfTheSameKind(AzureRuntimeStack stack, bool functionApp) =>
        stack.IsSupported && TryParse(stack.RuntimeVersion, IsLinux) is { } version && IsSameKind(Family, version.Family, functionApp)
            ? version
            : null;

    /// <summary>
    /// Whether two families name the same runtime. App Service lists .NET 11 and later on Linux as <c>dotnet|11</c>
    /// rather than <c>DOTNETCORE|11.0</c>, so both are App Service's .NET; for Function Apps, <c>DOTNET</c> is the
    /// in-process model and <c>DOTNET-ISOLATED</c> the isolated worker one.
    /// </summary>
    private static bool IsSameKind(string family, string other, bool functionApp) =>
        string.Equals(family, other, StringComparison.OrdinalIgnoreCase)
        || !functionApp && IsAppServiceDotnet(family) && IsAppServiceDotnet(other);

    private static bool IsAppServiceDotnet(string family) =>
        family.Equals("DOTNETCORE", StringComparison.OrdinalIgnoreCase) || family.Equals("DOTNET", StringComparison.OrdinalIgnoreCase);
}
