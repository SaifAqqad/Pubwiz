using Pubwiz.Core.Profiles;

namespace Pubwiz.Core.Targets.Azure;

/// <summary>What <see cref="AzureAppLocator.FindAsync"/> found.</summary>
public abstract record AzureAppLookup
{
    /// <param name="App">The app (or deployment slot) the profile deploys to.</param>
    public sealed record Found(AzureAppReference App) : AzureAppLookup;

    /// <param name="Reason">Why not, e.g. "az isn't signed in (run 'az login')" (plain text).</param>
    public sealed record NotFound(string Reason) : AzureAppLookup;
}

/// <summary>
/// Finds the Azure app an App Service profile deploys to, so <c>az</c> commands can be run for it.
/// </summary>
/// <remarks>
/// The app is found from the profile's resource ID (Visual Studio and Pubwiz profiles), the Pubwiz Azure properties, or
/// else by matching its SCM host against the apps in the active subscription, then the others (e.g. imported
/// .publishsettings; a deployment slot's are matched by the site name they give it, see <see cref="AzureProfile.GetSlotSiteName"/>).
/// </remarks>
public sealed class AzureAppLocator(AzCli az)
{
    private Task<IReadOnlyList<AzureSubscription>?>? _subscriptions;

    /// <returns>The app, or why it couldn't be found. Never throws for az errors.</returns>
    public async Task<AzureAppLookup> FindAsync(PublishProfile profile, CancellationToken cancellationToken)
    {
        if (!az.IsInstalled)
        {
            return new AzureAppLookup.NotFound("the Azure CLI (az) isn't installed");
        }

        try
        {
            // A failed (or cancelled) list isn't kept, so the next profile asks again.
            if (_subscriptions is { IsCompleted: true, IsCompletedSuccessfully: false })
            {
                _subscriptions = null;
            }

            if (await (_subscriptions ??= ListSubscriptionsAsync(cancellationToken)) is not { } subscriptions)
            {
                return new AzureAppLookup.NotFound("az isn't signed in (run 'az login')");
            }

            return await FindAppAsync(profile, subscriptions, cancellationToken) is { } app
                ? new AzureAppLookup.Found(app)
                : new AzureAppLookup.NotFound($"no app with the Kudu site {AzureProfile.GetScmUrl(profile).Host} was found in your subscriptions");
        }
        catch (AzCliException ex)
        {
            return new AzureAppLookup.NotFound(FirstLine(ex.Message));
        }
        catch (ArgumentException ex)
        {
            return new AzureAppLookup.NotFound(ex.Message);
        }
    }

    /// <returns>The subscriptions, or <c>null</c> when az isn't signed in.</returns>
    private async Task<IReadOnlyList<AzureSubscription>?> ListSubscriptionsAsync(CancellationToken cancellationToken)
    {
        if (await az.GetCurrentAccountAsync(cancellationToken) is null)
        {
            return null;
        }

        // The active one first, so the common case needs one app list.
        return (await az.ListSubscriptionsAsync(cancellationToken)).OrderByDescending(s => s.IsDefault).ToList();
    }

    private async Task<AzureAppReference?> FindAppAsync(PublishProfile profile, IReadOnlyList<AzureSubscription> subscriptions, CancellationToken cancellationToken)
    {
        if (AzureAppReference.TryParseResourceId(profile[ProfileProperties.ResourceId]) is { } fromResourceId)
        {
            return fromResourceId;
        }

        if (profile[ProfileProperties.PubwizAzureAppName] is { } name && profile[ProfileProperties.PubwizAzureResourceGroup] is { } group)
        {
            return new AzureAppReference(profile[ProfileProperties.PubwizAzureSubscriptionId], group, name);
        }

        var scmHost = AzureProfile.GetScmUrl(profile).Host;
        var slotSite = AzureProfile.GetSlotSiteName(profile);

        // Imported .publishsettings: find the app with the same Kudu site.
        foreach (var subscription in subscriptions)
        {
            var apps = await az.ListWebAppsAsync(subscription.Id, cancellationToken);
            if (apps.FirstOrDefault(a => string.Equals(a.ScmUrl.Host, scmHost, StringComparison.OrdinalIgnoreCase)) is { } match)
            {
                return new AzureAppReference(subscription.Id, match.ResourceGroup, match.Name);
            }

            // Slots aren't in the list of apps, so a slot is found through its app's name.
            if (slotSite is { } site && apps.FirstOrDefault(a => string.Equals(a.Name, site.App, StringComparison.OrdinalIgnoreCase)) is { } app)
            {
                return new AzureAppReference(subscription.Id, app.ResourceGroup, app.Name, site.Slot);
            }
        }

        return null;
    }

    internal static string FirstLine(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? text;
}
