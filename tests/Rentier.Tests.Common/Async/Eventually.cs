namespace Rentier.Tests.Common.Async;

/// <summary>
/// Bounded waiting for work a test cannot await directly (fire-and-forget calls, activation
/// pipelines, <see cref="Progress{T}"/> callbacks). Use it instead of a fixed
/// <c>Task.Delay</c>: it returns as soon as the condition holds, so a fast machine does not
/// wait, and it tolerates a slow or loaded CI runner up to <see cref="DefaultTimeout"/>.
/// Prefer awaiting a <see cref="TaskCompletionSource"/> signal when the test can get one.
/// </summary>
public static class Eventually
{
    /// <summary>Generous on purpose: it only matters when the test is about to fail.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(5);

    /// <summary>
    /// Waits until <paramref name="condition"/> returns true.
    /// </summary>
    /// <param name="condition">Checked immediately, then every few milliseconds.</param>
    /// <param name="what">Describes the awaited state, for the timeout message.</param>
    /// <param name="timeout">Defaults to <see cref="DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Typically <c>TestContext.Current.CancellationToken</c>.</param>
    /// <exception cref="TimeoutException">The condition was still false when the timeout elapsed.</exception>
    public static async Task UntilAsync(
        Func<bool> condition,
        string what,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var limit = timeout ?? DefaultTimeout;
        var deadline = DateTime.UtcNow + limit;

        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
                throw new TimeoutException($"Timed out after {limit.TotalSeconds:0.#} s waiting for: {what}.");

            await Task.Delay(PollInterval, cancellationToken);
        }
    }

    /// <inheritdoc cref="WithinAsync{T}(Task{T}, string, TimeSpan?, CancellationToken)"/>
    public static async Task WithinAsync(
        Task task,
        string what,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var limit = timeout ?? DefaultTimeout;
        try
        {
            await task.WaitAsync(limit, cancellationToken);
        }
        catch (TimeoutException) when (!task.IsCompleted)
        {
            throw new TimeoutException($"Timed out after {limit.TotalSeconds:0.#} s waiting for: {what}.");
        }
    }

    /// <summary>
    /// Awaits <paramref name="task"/>, failing with a <see cref="TimeoutException"/> instead of
    /// hanging the run if it does not complete within <paramref name="timeout"/>.
    /// </summary>
    public static async Task<T> WithinAsync<T>(
        Task<T> task,
        string what,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var limit = timeout ?? DefaultTimeout;
        try
        {
            return await task.WaitAsync(limit, cancellationToken);
        }
        catch (TimeoutException) when (!task.IsCompleted)
        {
            throw new TimeoutException($"Timed out after {limit.TotalSeconds:0.#} s waiting for: {what}.");
        }
    }
}
