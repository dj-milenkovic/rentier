namespace Rentier.Tests.Common.Async;

/// <summary>
/// An <see cref="IProgress{T}"/> that runs the callback inline on the reporting thread.
/// <see cref="Progress{T}"/> posts each report to the captured synchronization context or the
/// thread pool, so a test would have to wait an unknown time before asserting on what was
/// reported; with this one every report is visible as soon as <c>Report</c> returns.
/// </summary>
public sealed class SynchronousProgress<T>(Action<T> handler) : IProgress<T>
{
    public void Report(T value) => handler(value);
}
