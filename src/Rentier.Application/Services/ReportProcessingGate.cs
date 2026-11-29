namespace Rentier.Application.Services;

/// <summary>
/// Process-wide lock that lets only one report-processing run work at a time. Sync and Import can
/// both trigger processing, and two runs reading the same <c>Init</c> reports would file them twice.
/// Register as a singleton (handlers are transient). Not re-entrant: processing must never start
/// another processing run from inside a run.
/// </summary>
public sealed class ReportProcessingGate : IDisposable
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    /// <summary>Takes the gate if it is free; returns false without waiting otherwise.</summary>
    public bool TryEnter() => _semaphore.Wait(0);

    /// <summary>Waits for the gate. If cancelled, the gate was not entered and must not be exited.</summary>
    public Task EnterAsync(CancellationToken ct) => _semaphore.WaitAsync(ct);

    public void Exit() => _semaphore.Release();

    public void Dispose() => _semaphore.Dispose();
}
