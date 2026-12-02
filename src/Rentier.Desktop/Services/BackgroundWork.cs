namespace Rentier.Desktop.Services;

/// <summary>
/// Runs an Application use case on the thread pool. <c>ReactiveCommand.CreateFromTask</c> starts its
/// body on the UI thread, and the Microsoft.Data.Sqlite <c>*Async</c> methods complete synchronously,
/// so without this every handler's SQLite I/O, CSV parsing and tax maths ran on the UI thread (#190).
/// </summary>
/// <remarks>
/// Caller contract: capture all UI state (filters, sort, selection, parameters) before the call, touch
/// no ViewModel or control inside <paramref name="work"/>, and mutate ViewModel state only after the
/// <c>await</c>, which resumes on the UI thread through the UI <see cref="SynchronizationContext"/>.
/// </remarks>
internal static class BackgroundWork
{
    public static Task<T> RunAsync<T>(Func<Task<T>> work, CancellationToken ct) => Task.Run(work, ct);
}
