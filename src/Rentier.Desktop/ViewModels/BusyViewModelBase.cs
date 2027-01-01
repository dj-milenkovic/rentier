using ReactiveUI;
using Rentier.Application.Common;

namespace Rentier.Desktop.ViewModels;

/// <summary>
/// Owns the standard <see cref="IsLoading"/> / <see cref="ErrorMessage"/> state of a page and the
/// busy envelope every command runs in, so no ViewModel hand-writes the
/// <c>IsLoading = true; try { … } finally { IsLoading = false; }</c> pattern.
/// </summary>
/// <remarks>
/// Runs nest: an operation that reloads through another busy operation keeps
/// <see cref="IsLoading"/> <c>true</c> until the outermost one finishes, so the spinner never
/// flickers off mid-operation. Every run, nested or not, clears <see cref="ErrorMessage"/> to
/// <c>null</c> and calls <see cref="OnBusyStarting"/> before its body starts.
/// </remarks>
public abstract class BusyViewModelBase : ReactiveObject
{
    private int _busyDepth;
    private bool _isLoading;
    private string? _errorMessage;

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (value == _isLoading) return;
            _isLoading = value;
            this.RaisePropertyChanged();
            OnIsLoadingChanged();
        }
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        protected set
        {
            if (value == _errorMessage) return;
            _errorMessage = value;
            this.RaisePropertyChanged();
            OnErrorMessageChanged();
        }
    }

    /// <summary>Called at the start of every run, after the error is cleared; reset other messages here.</summary>
    protected virtual void OnBusyStarting() { }

    /// <summary>Called after <see cref="IsLoading"/> changed; raise properties derived from it here.</summary>
    protected virtual void OnIsLoadingChanged() { }

    /// <summary>Called after <see cref="ErrorMessage"/> changed; raise properties derived from it here.</summary>
    protected virtual void OnErrorMessageChanged() { }

    /// <summary>The text shown for a failed result; override to localise the codes a page knows.</summary>
    protected virtual string ErrorText(Error error) => error.Message;

    /// <summary>Runs <paramref name="body"/> as a busy operation. Exceptions propagate after the busy state is reset.</summary>
    protected async Task RunBusyAsync(Func<Task> body)
    {
        if (_busyDepth++ == 0)
            IsLoading = true;
        try
        {
            ErrorMessage = null;
            OnBusyStarting();
            await body();
        }
        finally
        {
            if (--_busyDepth == 0)
                IsLoading = false;
        }
    }

    /// <summary>
    /// Sends a request as a busy operation: on failure shows the error message, on success passes
    /// the value to <paramref name="onSuccess"/>.
    /// </summary>
    protected Task RunBusyAsync<T>(Func<Task<Result<T, Error>>> send, Action<T> onSuccess) =>
        RunBusyAsync(send, value =>
        {
            onSuccess(value);
            return Task.CompletedTask;
        });

    /// <summary>
    /// Sends a request as a busy operation: on failure shows the error message, on success awaits
    /// <paramref name="onSuccessAsync"/> while still busy.
    /// </summary>
    protected Task RunBusyAsync<T>(Func<Task<Result<T, Error>>> send, Func<T, Task> onSuccessAsync) =>
        RunBusyAsync(async () =>
        {
            var result = await send();
            if (!result.IsSuccess)
            {
                ErrorMessage = ErrorText(result.Error);
                return;
            }

            await onSuccessAsync(result.Value);
        });
}
