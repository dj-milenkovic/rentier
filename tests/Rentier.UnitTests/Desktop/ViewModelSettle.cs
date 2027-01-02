using Avalonia.Threading;
using ReactiveUI;
using ReactiveUI.Primitives;
using Rentier.Desktop.ViewModels;
using Xunit;

namespace Rentier.UnitTests;

/// <summary>
/// Deterministic waits for ViewModel commands whose handler calls now run on the thread pool (#190).
/// A command signals <c>IsExecuting == false</c> only after its body (and any reload it awaited)
/// finished, so waiting on it needs no sleeps or polling.
/// </summary>
internal static class ViewModelSettle
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>Completes once <paramref name="command"/> is not executing (immediately if idle).</summary>
    /// <remarks>
    /// This waits for a command that succeeds, not for one that fails: <c>ReactiveCommand</c> reports
    /// <c>IsExecuting == false</c> before it publishes <c>ThrownExceptions</c>, and with
    /// <c>ImmediateSequencer</c> it publishes on the pool thread the command body finished on. In a
    /// headless test, a handler that fails (or a bare substitute returning a null <c>Result</c>) can
    /// therefore update bound ViewModel state after the test ended, and Avalonia then gives the next
    /// test's UI dispatcher to that pool thread. Make handlers a headless test can trigger succeed.
    /// </remarks>
    public static Task SettleAsync<TParam, TResult>(this ReactiveCommand<TParam, TResult> command)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var subscription = command.IsExecuting.Subscribe(executing =>
        {
            if (!executing)
                tcs.TrySetResult();
        });
        return tcs.Task
            .WaitAsync(Timeout, TestContext.Current.CancellationToken)
            .ContinueWith(t =>
            {
                subscription.Dispose();
                return t;
            }, TaskScheduler.Default).Unwrap();
    }

    /// <summary>Activates a paged list and waits for its initial page load.</summary>
    public static async Task<IDisposable> ActivateAsync<TRow>(this PagedSelectionViewModelBase<TRow> vm)
        where TRow : ReactiveObject, ISelectableRow
    {
        var activation = vm.Activator.Activate();
        await vm.LoadPageCommand.SettleAsync();
        return activation;
    }

    /// <summary>
    /// Activates the manual filing page and blocks until the taxpayer profile is loaded, missing or
    /// failed. It activates without a <see cref="SynchronizationContext"/>, so blocking cannot deadlock.
    /// </summary>
    public static void ActivateAndLoadProfile(this ManualFilingViewModel vm)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            vm.Activator.Activate();
            vm.ProfileSettledAsync().GetAwaiter().GetResult();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    /// <summary>Completes once the taxpayer profile is loaded, missing or failed.</summary>
    public static async Task ProfileSettledAsync(this ManualFilingViewModel vm)
    {
        var settled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var subscription = vm
            .WhenAnyValue(
                x => x.IsProfileLoaded, x => x.HasNoProfile, x => x.HasProfileLoadFailed,
                (loaded, missing, failed) => loaded || missing || failed)
            .Subscribe(done =>
            {
                if (done)
                    settled.TrySetResult();
            });
        await settled.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>Activates the dashboard and waits for its initial load.</summary>
    public static async Task<IDisposable> ActivateAsync(this DashboardViewModel vm)
    {
        var activation = vm.Activator.Activate();
        await vm.LoadCommand.SettleAsync();
        return activation;
    }

    /// <summary>Runs <paramref name="command"/> to completion (a failure surfaces through ThrownExceptions, not here).</summary>
    public static async Task RunAsync<TParam>(this ReactiveCommand<TParam, RxVoid> command, TParam parameter)
    {
        command.Execute(parameter).Subscribe(_ => { }, _ => { });
        await command.SettleAsync();
    }

    /// <summary>Runs <paramref name="command"/> to completion (a failure surfaces through ThrownExceptions, not here).</summary>
    public static async Task RunAsync(this ReactiveCommand<RxVoid, RxVoid> command)
    {
        command.Execute().Subscribe(_ => { }, _ => { });
        await command.SettleAsync();
    }

    /// <summary>
    /// Headless-UI variant of <see cref="ActivateAsync{TRow}"/> for synchronous tests: pumps the UI
    /// dispatcher until the initial page load finished, since its continuation is posted there.
    /// </summary>
    public static IDisposable ActivateAndPump<TRow>(this PagedSelectionViewModelBase<TRow> vm)
        where TRow : ReactiveObject, ISelectableRow
    {
        var activation = vm.Activator.Activate();
        vm.LoadPageCommand.SettleAsync().PumpUntilCompleted();
        return activation;
    }

    /// <summary>Headless-UI variant of the dashboard activation; see the paged-list overload.</summary>
    public static IDisposable ActivateAndPump(this DashboardViewModel vm)
    {
        var activation = vm.Activator.Activate();
        vm.LoadCommand.SettleAsync().PumpUntilCompleted();
        return activation;
    }

    /// <summary>Pumps the UI dispatcher until <paramref name="settled"/> completes (headless tests only).</summary>
    public static void PumpUntilCompleted(this Task settled)
    {
        while (!settled.IsCompleted)
            Dispatcher.UIThread.RunJobs();
        if (settled.IsFaulted)
            throw settled.Exception!;
    }
}
