using FluentAssertions;
using Xunit;

namespace Rentier.UnitTests;

/// <summary>
/// Proves a use case does not run on the caller's (UI) thread (#190). The command is started
/// synchronously under a marker <see cref="SynchronizationContext"/>, which stands in for the UI one.
/// A handler called inline sees the marker; one moved to the thread pool does not. The marker is
/// restored before any await, and its <c>Post</c> runs continuations on the pool with the marker
/// installed again, so nothing deadlocks and <see cref="IsOnMarker"/> tells them apart.
/// </summary>
internal sealed class UiThreadProbe
{
    private sealed class MarkerContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) =>
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var previous = Current;
                SetSynchronizationContext(this);
                try
                {
                    d(state);
                }
                finally
                {
                    SetSynchronizationContext(previous);
                }
            });
    }

    private readonly MarkerContext _marker = new();

    private readonly TaskCompletionSource<SynchronizationContext?> _captured =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>True on the caller's thread, or in a continuation posted back to it.</summary>
    public bool IsOnMarker => ReferenceEquals(SynchronizationContext.Current, _marker);

    /// <summary>Call from the handler substitute: records the context the handler ran under.</summary>
    public void Capture() => _captured.TrySetResult(SynchronizationContext.Current);

    /// <summary>Starts a command synchronously with the marker installed, then restores the previous context.</summary>
    public void StartUnderMarker(Action start)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_marker);
        try
        {
            start();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    public async Task AssertHandlerRanOffMarkerAsync()
    {
        var context = await _captured.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        context.Should().NotBeSameAs(_marker, "the handler must not run on the caller's synchronization context");
    }
}
