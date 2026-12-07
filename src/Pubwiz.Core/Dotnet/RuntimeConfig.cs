using System.Globalization;
using System.Text.Json;

namespace Pubwiz.Core.Dotnet;

/// <summary>
/// The .NET version a published app runs on, from its <c>*.runtimeconfig.json</c>.
/// </summary>
/// <param name="MajorVersion">e.g. <c>11</c> for an app built for .NET 11.</param>
/// <param name="IsSelfContained">The app brings its own runtime, so it doesn't need the one installed where it runs.</param>
public sealed record RuntimeConfig(int MajorVersion, bool IsSelfContained)
{
    /// <summary>
    /// Reads the runtime config of a publish folder. Only the app's own (entry) assembly has one, next to its dll; a
    /// folder with several takes the newest .NET version.
    /// </summary>
    /// <returns>The app's runtime, or <c>null</c> when the folder has no readable runtime config (e.g. a .NET Framework app).</returns>
    public static RuntimeConfig? FindInFolder(string folder) => Directory.Exists(folder)
        ? Directory.EnumerateFiles(folder, "*.runtimeconfig.json")
            .Select(path => Parse(File.ReadAllText(path)))
            .OfType<RuntimeConfig>()
            .MaxBy(config => config.MajorVersion)
        : null;

    /// <summary>
    /// Reads <c>runtimeOptions</c>: the version of the shared frameworks (<c>framework</c> or <c>frameworks</c>) of a
    /// framework-dependent app, or of the <c>includedFrameworks</c> of a self-contained one, else the <c>tfm</c>.
    /// </summary>
    /// <returns>The runtime, or <c>null</c> when the JSON isn't a runtime config with a .NET version.</returns>
    public static RuntimeConfig? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("runtimeOptions", out var options)
                || options.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (MaxMajorVersion(options, "includedFrameworks") is { } included)
            {
                return new RuntimeConfig(included, IsSelfContained: true);
            }

            var major = MaxMajorVersion(options, "frameworks") ?? MaxMajorVersion(options, "framework") ?? ParseTargetFramework(options);
            return major is { } version ? new RuntimeConfig(version, IsSelfContained: false) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The highest major version of a framework reference (an object) or list of them.</summary>
    private static int? MaxMajorVersion(JsonElement options, string property)
    {
        if (!options.TryGetProperty(property, out var value))
        {
            return null;
        }

        IEnumerable<JsonElement> frameworks = value.ValueKind switch
        {
            JsonValueKind.Array => value.EnumerateArray(),
            JsonValueKind.Object => [value],
            _ => []
        };

        return frameworks
            .Select(framework => framework.ValueKind == JsonValueKind.Object && framework.TryGetProperty("version", out var version) && version.ValueKind == JsonValueKind.String
                ? ParseMajorVersion(version.GetString())
                : null)
            .Max();
    }

    /// <summary>e.g. <c>net11.0</c> → 11, <c>netcoreapp3.1</c> → 3.</summary>
    private static int? ParseTargetFramework(JsonElement options)
    {
        if (!options.TryGetProperty("tfm", out var tfm) || tfm.ValueKind != JsonValueKind.String || tfm.GetString() is not { } value)
        {
            return null;
        }

        var version = value.StartsWith("netcoreapp", StringComparison.OrdinalIgnoreCase) ? value["netcoreapp".Length..]
            : value.StartsWith("net", StringComparison.OrdinalIgnoreCase) ? value["net".Length..]
            : null;

        // net48 has no dot: it's .NET Framework, which has no runtime config anyway.
        return version is not null && version.Contains('.') ? ParseMajorVersion(version) : null;
    }

    /// <summary>e.g. <c>11.0.0</c>, <c>11.0</c> or <c>11</c> → 11; <c>null</c> for anything else.</summary>
    public static int? ParseMajorVersion(string? version)
    {
        var major = version?.Split('.')[0];
        return int.TryParse(major, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
    }
}
