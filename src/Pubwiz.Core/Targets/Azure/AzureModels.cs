using System.Text.Json.Serialization;

namespace Pubwiz.Core.Targets.Azure;

/// <summary>A subscription the signed-in user can use (<c>az account list</c>).</summary>
public sealed record AzureSubscription(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("tenantId")] string TenantId,
    [property: JsonPropertyName("isDefault")] bool IsDefault,
    [property: JsonPropertyName("user")] AzureUser? User);

public sealed record AzureUser([property: JsonPropertyName("name")] string Name);

/// <summary>An App Service app or Function App (<c>az webapp list</c> / <c>az functionapp list</c>).</summary>
/// <param name="Kind">e.g. <c>app</c>, <c>app,linux</c>, <c>app,linux,container</c>, <c>functionapp,linux</c>.</param>
public sealed record AzureWebApp(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("resourceGroup")] string ResourceGroup,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("defaultHostName")] string DefaultHostName,
    [property: JsonPropertyName("state")] string? State)
{
    public bool IsLinux => Kind.Contains("linux", StringComparison.OrdinalIgnoreCase);

    public bool IsContainer => Kind.Contains("container", StringComparison.OrdinalIgnoreCase);

    public bool IsFunctionApp => Kind.Contains("functionapp", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The app's deployment slots (production isn't one of them), or <c>null</c> when they weren't loaded:
    /// <see cref="AzCli.ListWebAppsWithSlotsAsync"/> loads them, <see cref="AzCli.ListWebAppsAsync"/> doesn't.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<AzureDeploymentSlot>? Slots { get; init; }

    /// <summary>The Kudu site, e.g. <c>https://contoso.scm.azurewebsites.net/</c>.</summary>
    public Uri ScmUrl => GetScmUrl(DefaultHostName);

    /// <summary>The Kudu site of an app or slot with this host name.</summary>
    /// <param name="defaultHostName">e.g. <c>contoso.azurewebsites.net</c> or <c>contoso-staging.azurewebsites.net</c>.</param>
    public static Uri GetScmUrl(string defaultHostName)
    {
        // contoso.azurewebsites.net -> contoso.scm.azurewebsites.net (also for sovereign clouds)
        var dot = defaultHostName.IndexOf('.');
        return new Uri($"https://{defaultHostName[..dot]}.scm{defaultHostName[dot..]}/");
    }
}

/// <summary>
/// A deployment slot of an App Service app or Function App (<c>az webapp deployment slot list</c>), or the app itself
/// as the production slot (<see cref="Production"/>).
/// </summary>
/// <remarks>Each slot is a separate site with its own host name and Kudu site, so it's deployed to like an app.</remarks>
/// <param name="Name">The slot's name, e.g. <c>staging</c>.</param>
/// <param name="DefaultHostName">e.g. <c>contoso-staging.azurewebsites.net</c>.</param>
/// <param name="State">e.g. <c>Running</c>.</param>
public sealed record AzureDeploymentSlot(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("defaultHostName")] string DefaultHostName,
    [property: JsonPropertyName("state")] string? State)
{
    /// <summary>What Azure calls the app's own slot. No other slot can have this name.</summary>
    public const string ProductionName = "production";

    /// <summary>Whether this is the app itself rather than one of its slots.</summary>
    [JsonIgnore]
    public bool IsProduction { get; private init; }

    /// <summary>The Kudu site, e.g. <c>https://contoso-staging.scm.azurewebsites.net/</c>.</summary>
    public Uri ScmUrl => AzureWebApp.GetScmUrl(DefaultHostName);

    /// <summary>The app itself, as its production slot.</summary>
    public static AzureDeploymentSlot Production(AzureWebApp app) =>
        new(ProductionName, app.DefaultHostName, app.State) { IsProduction = true };
}

/// <summary>One of an app's publishing profiles (<c>az webapp deployment list-publishing-profiles</c>).</summary>
/// <param name="PublishMethod">e.g. <c>MSDeploy</c>, <c>FTP</c>, <c>ZipDeploy</c>.</param>
public sealed record AzurePublishingProfile(
    [property: JsonPropertyName("profileName")] string? ProfileName,
    [property: JsonPropertyName("publishMethod")] string? PublishMethod,
    [property: JsonPropertyName("userName")] string? UserName,
    [property: JsonPropertyName("userPWD")] string? Password);

/// <summary>Where an App Service app is, as needed by <c>az webapp</c> commands.</summary>
/// <param name="SubscriptionId">The subscription, or <c>null</c> for the active one.</param>
/// <param name="ResourceGroup">The app's resource group.</param>
/// <param name="Name">The app's name.</param>
/// <param name="Slot">The deployment slot, or <c>null</c> for the production slot.</param>
public sealed record AzureAppReference(string? SubscriptionId, string ResourceGroup, string Name, string? Slot = null)
{
    /// <summary>e.g. <c>contoso</c>, or <c>contoso/staging</c> for a deployment slot.</summary>
    public string DisplayName => Slot is null ? Name : $"{Name}/{Slot}";

    /// <summary>
    /// Parses <c>/subscriptions/{id}/resourceGroups/{group}/providers/Microsoft.Web/sites/{app}[/slots/{slot}]</c>.
    /// </summary>
    /// <returns>The app, or <c>null</c> when <paramref name="resourceId"/> isn't an App Service resource ID.</returns>
    public static AzureAppReference? TryParseResourceId(string? resourceId)
    {
        if (string.IsNullOrWhiteSpace(resourceId))
        {
            return null;
        }

        var parts = resourceId.Trim().Trim('/').Split('/');
        string? Segment(string name)
        {
            var index = Array.FindIndex(parts, p => p.Equals(name, StringComparison.OrdinalIgnoreCase));
            return index >= 0 && index + 1 < parts.Length ? parts[index + 1] : null;
        }

        var providerIndex = Array.FindIndex(parts, p => p.Equals("Microsoft.Web", StringComparison.OrdinalIgnoreCase));
        if (providerIndex < 0 || Segment("resourceGroups") is not { } group || Segment("sites") is not { } site)
        {
            return null;
        }

        return new AzureAppReference(Segment("subscriptions"), group, site, Segment("slots"));
    }
}

/// <summary>The settings that decide which .NET an App Service app or Function App (or one of its slots) runs.</summary>
/// <param name="Kind">e.g. <c>app</c>, <c>app,linux</c>, <c>functionapp,linux</c>.</param>
/// <param name="LinuxFxVersion">The stack of a Linux app, e.g. <c>DOTNETCORE|10.0</c> or <c>DOTNET-ISOLATED|10.0</c>; empty on Windows.</param>
/// <param name="NetFrameworkVersion">The .NET version of a Windows app, e.g. <c>v10.0</c> (<c>v4.0</c> for .NET Framework).</param>
/// <param name="IsFlexConsumption">A Function App on the Flex Consumption plan, whose runtime is set elsewhere (<c>functionAppConfig</c>).</param>
public sealed record AzureAppRuntime(string Kind, string? LinuxFxVersion, string? NetFrameworkVersion, bool IsFlexConsumption = false)
{
    public bool IsLinux => Kind.Contains("linux", StringComparison.OrdinalIgnoreCase);

    public bool IsFunctionApp => Kind.Contains("functionapp", StringComparison.OrdinalIgnoreCase);
}

/// <summary>A runtime version Azure offers for App Service apps or Function Apps on one OS (its "runtime stacks").</summary>
/// <param name="DisplayText">e.g. <c>.NET 10 (LTS)</c>.</param>
/// <param name="RuntimeVersion">
/// What the app's setting is set to for it: <c>DOTNETCORE|10.0</c> or <c>DOTNET-ISOLATED|10.0</c> (Linux), <c>v10.0</c> (Windows).
/// </param>
/// <param name="IsSupported">
/// Whether Azure still offers it for new apps: <c>false</c> when it's hidden, deprecated or past its end of life (what
/// <c>az webapp list-runtimes</c> leaves out). Preview and early access versions are offered.
/// </param>
public sealed record AzureRuntimeStack(string DisplayText, string RuntimeVersion, bool IsSupported);

/// <summary>An Azure Container Registry (<c>az acr list</c>).</summary>
/// <param name="LoginServer">e.g. <c>contoso.azurecr.io</c>.</param>
public sealed record AzureContainerRegistry(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("resourceGroup")] string ResourceGroup,
    [property: JsonPropertyName("loginServer")] string LoginServer);

/// <summary>An Azure Container App (<c>az containerapp list</c>).</summary>
/// <param name="Fqdn">The ingress host name, if ingress is enabled.</param>
public sealed record AzureContainerApp(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("resourceGroup")] string ResourceGroup,
    [property: JsonPropertyName("fqdn")] string? Fqdn);

/// <summary>An Azure Static Web App.</summary>
/// <param name="Name">The app name.</param>
/// <param name="ResourceGroup">Its resource group.</param>
/// <param name="DefaultHostname">e.g. <c>happy-sea-0a1b2c3d4.5.azurestaticapps.net</c>.</param>
/// <param name="Sku"><c>Free</c> or <c>Standard</c>.</param>
public sealed record AzureStaticWebApp(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("resourceGroup")] string ResourceGroup,
    [property: JsonPropertyName("defaultHostname")] string? DefaultHostname,
    [property: JsonPropertyName("sku")] string? Sku);
