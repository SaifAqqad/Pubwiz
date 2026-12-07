namespace Pubwiz.Core.Infrastructure;

/// <summary>A retry that's about to happen.</summary>
/// <param name="Number">1 for the first retry.</param>
/// <param name="Count">How many retries there are at most.</param>
/// <param name="Delay">How long it waits first.</param>
/// <param name="Error">Why the last attempt failed.</param>
public sealed record RetryAttempt(int Number, int Count, TimeSpan Delay, Exception Error);

/// <summary>
/// Runs something again when it failed for a reason that usually goes away by itself (a dropped connection, a busy
/// server, a locked file).
/// </summary>
/// <param name="delays">The wait before each retry, so there are as many retries as delays.</param>
public sealed class Retry(params TimeSpan[] delays)
{
    /// <summary>For network calls: 4 attempts over about 15 seconds.</summary>
    public static Retry Network { get; } = new(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8));

    /// <summary>For a server that's restarting: 6 attempts over about a minute.</summary>
    public static Retry Restart { get; } = new(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15));

    /// <summary>The same number of retries without waiting, for tests.</summary>
    internal static Retry Immediate(int count) => new(Enumerable.Repeat(TimeSpan.Zero, count).ToArray());

    /// <param name="action">What to run; it's started again from scratch on every attempt.</param>
    /// <param name="isTransient">Whether a failure is worth another attempt. Other failures are thrown right away.</param>
    /// <param name="onRetry">Called before waiting for the next attempt.</param>
    /// <param name="cancellationToken">Cancels the action and the waits.</param>
    public async Task<T> RunAsync<T>(Func<Task<T>> action, Func<Exception, bool> isTransient, Action<RetryAttempt>? onRetry, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await action();
            }
            catch (Exception ex) when (attempt < delays.Length && !cancellationToken.IsCancellationRequested && isTransient(ex))
            {
                // Up to half as long again, so jobs that failed together don't all try again at the same moment.
                var delay = delays[attempt] * (1 + Random.Shared.NextDouble() / 2);
                onRetry?.Invoke(new RetryAttempt(attempt + 1, delays.Length, delay, ex));
                await Task.Delay(delay, cancellationToken);
            }
        }
    }

    /// <inheritdoc cref="RunAsync{T}"/>
    public Task RunAsync(Func<Task> action, Func<Exception, bool> isTransient, Action<RetryAttempt>? onRetry, CancellationToken cancellationToken) =>
        RunAsync(async () =>
        {
            await action();
            return true;
        }, isTransient, onRetry, cancellationToken);
}
