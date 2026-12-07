using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pubwiz.Core.Targets.Azure;

/// <summary>
/// The App Service (<c>Microsoft.Web</c>) REST API, as far as <see cref="AzCli"/> calls it with <c>az rest</c>: an app's
/// runtime settings, and the runtime versions Azure offers.
/// </summary>
/// <remarks>
/// URLs are given without a host, so az sends them to the Resource Manager of the signed-in cloud, and query parameters
/// go in <c>--url-parameters</c>: on Windows az is a .cmd script, and cmd.exe would cut a URL at its <c>&amp;</c>.
/// </remarks>
internal static class AppServiceRest
{
    /// <summary>The API version of every request: one that has the sites, their config, and both stack lists.</summary>
    public const string ApiVersion = "2024-04-01";

    /// <summary>The runtime versions for App Service apps.</summary>
    public const string WebAppStacksUrl = "/providers/Microsoft.Web/webAppStacks";

    /// <summary>The runtime versions for Function Apps.</summary>
    public const string FunctionAppStacksUrl = "/providers/Microsoft.Web/functionAppStacks";

    /// <summary>The site config of an app or slot: <c>{resourceId}/config/web</c>.</summary>
    public static string ConfigUrl(string resourceId) => $"{resourceId}/config/web";

    /// <summary>
    /// The versions in a stack list (web apps' or Function Apps') that apps on one OS can be set to, e.g. every .NET,
    /// Node and Python version with its <see cref="AzureRuntimeStack.RuntimeVersion"/> for Linux.
    /// </summary>
    /// <param name="stacks">The response of <see cref="WebAppStacksUrl"/> or <see cref="FunctionAppStacksUrl"/>.</param>
    /// <param name="linux">Linux's versions, else Windows'.</param>
    /// <param name="now">For the end of life dates.</param>
    public static IReadOnlyList<AzureRuntimeStack> GetRuntimeVersions(StackCollection stacks, bool linux, DateTimeOffset now)
    {
        var versions = new List<AzureRuntimeStack>();
        foreach (var minor in (stacks.Value ?? []).SelectMany(s => s.Properties?.MajorVersions ?? []).SelectMany(m => m.MinorVersions ?? []))
        {
            var settings = linux ? minor.StackSettings?.LinuxRuntimeSettings : minor.StackSettings?.WindowsRuntimeSettings;
            if (settings?.RuntimeVersion is { Length: > 0 } runtimeVersion && !string.IsNullOrWhiteSpace(runtimeVersion))
            {
                versions.Add(new AzureRuntimeStack(minor.DisplayText ?? runtimeVersion, runtimeVersion, settings.IsSupported(now)));
            }
        }

        return versions;
    }

    /// <summary>An app or slot (<c>GET {resourceId}</c>), as far as it's read.</summary>
    internal sealed record Site(
        [property: JsonPropertyName("kind")] string? Kind,
        [property: JsonPropertyName("properties")] SiteProperties? Properties);

    /// <param name="FunctionAppConfig">Only Flex Consumption Function Apps have it.</param>
    internal sealed record SiteProperties(
        [property: JsonPropertyName("functionAppConfig")] JsonElement? FunctionAppConfig);

    /// <summary>An app's or slot's site config (<c>GET {resourceId}/config/web</c>), as far as it's read.</summary>
    internal sealed record SiteConfigResource(
        [property: JsonPropertyName("properties")] SiteConfig? Properties);

    internal sealed record SiteConfig(
        [property: JsonPropertyName("linuxFxVersion")] string? LinuxFxVersion,
        [property: JsonPropertyName("netFrameworkVersion")] string? NetFrameworkVersion);

    /// <summary>The body of a <c>PATCH {resourceId}/config/web</c> that changes one runtime setting and leaves the rest alone.</summary>
    internal sealed record SiteConfigPatch(
        [property: JsonPropertyName("properties")] SiteConfigPatchProperties Properties);

    internal sealed record SiteConfigPatchProperties(
        [property: JsonPropertyName("linuxFxVersion"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LinuxFxVersion,
        [property: JsonPropertyName("netFrameworkVersion"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NetFrameworkVersion);

    /// <summary>A stack list: every language (stack), its major versions, and their minor versions with the settings for each OS.</summary>
    internal sealed record StackCollection(
        [property: JsonPropertyName("value")] List<Stack>? Value);

    internal sealed record Stack(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("properties")] StackProperties? Properties);

    internal sealed record StackProperties(
        [property: JsonPropertyName("majorVersions")] List<StackMajorVersion>? MajorVersions);

    internal sealed record StackMajorVersion(
        [property: JsonPropertyName("minorVersions")] List<StackMinorVersion>? MinorVersions);

    /// <param name="DisplayText">e.g. <c>.NET 10 (LTS)</c>.</param>
    internal sealed record StackMinorVersion(
        [property: JsonPropertyName("displayText")] string? DisplayText,
        [property: JsonPropertyName("stackSettings")] StackSettings? StackSettings);

    /// <summary>The settings for each OS; a version only one OS has leaves the other out.</summary>
    internal sealed record StackSettings(
        [property: JsonPropertyName("linuxRuntimeSettings")] StackRuntimeSettings? LinuxRuntimeSettings,
        [property: JsonPropertyName("windowsRuntimeSettings")] StackRuntimeSettings? WindowsRuntimeSettings);

    /// <param name="RuntimeVersion">e.g. <c>DOTNETCORE|10.0</c> (Linux) or <c>v10.0</c> (Windows).</param>
    /// <param name="EndOfLifeDate">e.g. <c>2026-11-10T00:00:00Z</c>; read as text, so an unusual format doesn't fail the whole list.</param>
    internal sealed record StackRuntimeSettings(
        [property: JsonPropertyName("runtimeVersion")] string? RuntimeVersion,
        [property: JsonPropertyName("isHidden")] bool? IsHidden,
        [property: JsonPropertyName("isDeprecated")] bool? IsDeprecated,
        [property: JsonPropertyName("endOfLifeDate")] string? EndOfLifeDate)
    {
        /// <summary>What <c>az webapp list-runtimes</c> lists: not hidden, not deprecated, and not past its end of life.</summary>
        public bool IsSupported(DateTimeOffset now) =>
            IsHidden != true && IsDeprecated != true
            && !(DateTimeOffset.TryParse(EndOfLifeDate, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var endOfLife) && endOfLife <= now);
    }
}
