namespace Pubwiz.Core.Targets.Azure;

/// <summary>
/// Reads what <c>az</c> writes to stderr when it fails: whether trying again can help, and the part worth showing
/// (az prints a whole Python traceback for errors it didn't expect).
/// </summary>
internal static class AzCliErrors
{
    /// <summary>Connection and service problems that usually pass, as az and its Python libraries word them.</summary>
    private static readonly string[] TransientTexts =
    [
        "Connection aborted",
        "ConnectionResetError",
        "Connection reset by peer",
        "forcibly closed by the remote host",
        "RemoteDisconnected",
        "Remote end closed connection",
        "Max retries exceeded",
        "Failed to establish a new connection",
        "NewConnectionError",
        "ConnectTimeout",
        "ReadTimeout",
        "Read timed out",
        "getaddrinfo failed",
        "Temporary failure in name resolution",
        "TooManyRequests",
        "Too Many Requests",
        "ServiceUnavailable",
        "Service Unavailable",
        "BadGateway",
        "Bad Gateway",
        "GatewayTimeout",
        "Gateway Timeout"
    ];

    /// <summary>
    /// Whether az couldn't lock (or read) its token cache because another az command was using it. On Windows az fails
    /// instead of waiting when the other command is just deleting the lock file:
    /// <c>[Errno 13] Permission denied: '...\.azure\msal_token_cache.bin.lockfile'</c>.
    /// </summary>
    public static bool IsTokenCacheLocked(string error) =>
        error.Contains("msal_token_cache", StringComparison.OrdinalIgnoreCase)
        && (error.Contains("Permission denied", StringComparison.OrdinalIgnoreCase)
            || error.Contains("PermissionError", StringComparison.OrdinalIgnoreCase)
            || error.Contains("being used by another process", StringComparison.OrdinalIgnoreCase)
            || error.Contains("LockException", StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether running the command again may work.</summary>
    public static bool IsTransient(string error) =>
        IsTokenCacheLocked(error)
        || IsConfigBeingWritten(error)
        || TransientTexts.Any(text => error.Contains(text, StringComparison.OrdinalIgnoreCase));

    /// <summary>The error without its traceback: what went wrong, on as few lines as possible.</summary>
    public static string Summarize(string error)
    {
        var lines = error.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0).ToList();
        var traceback = lines.FindIndex(line => line.StartsWith("Traceback (most recent call last)", StringComparison.Ordinal));
        if (traceback < 0)
        {
            return error.Trim();
        }

        // "The command failed with an unexpected error. Here is the traceback:" says nothing; the error follows it.
        var message = lines.Take(traceback).LastOrDefault(line => !line.Contains("Here is the traceback", StringComparison.Ordinal));
        message ??= lines.Skip(traceback + 1).LastOrDefault(line => !line.StartsWith("To check existing issues", StringComparison.Ordinal));
        message ??= "The command failed with an unexpected error";

        return message.StartsWith("ERROR: ", StringComparison.Ordinal) ? message["ERROR: ".Length..] : message;
    }

    /// <summary>az read one of its own JSON files (e.g. <c>azureProfile.json</c>) while another az command was writing it.</summary>
    private static bool IsConfigBeingWritten(string error) =>
        error.Contains("JSONDecodeError", StringComparison.Ordinal) && error.Contains(".azure", StringComparison.Ordinal);
}
