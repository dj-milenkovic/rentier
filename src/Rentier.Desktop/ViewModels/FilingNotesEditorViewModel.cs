using ReactiveUI;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Desktop.Resources;
using Rentier.Desktop.Services;

namespace Rentier.Desktop.ViewModels;

/// <summary>
/// The open payment notes editor of one filing. Its <see cref="BusyViewModelBase.ErrorMessage"/> is
/// its own, so a refused save shows next to the typed text and keeps it.
/// </summary>
public sealed class FilingNotesEditorViewModel : BusyViewModelBase
{
    private readonly ICommandHandler<UpdateFilingPaymentNotesCommand, Result<VoidResult, Error>> _handler;
    private readonly ILocalizationService _loc;
    private readonly Func<bool, CancellationToken, Task> _close;
    private bool _isListOutdated;
    private string _notesText;

    public FilingNotesEditorViewModel(
        Guid filingId,
        string title,
        string? storedNotes,
        ICommandHandler<UpdateFilingPaymentNotesCommand, Result<VoidResult, Error>> handler,
        ILocalizationService localization,
        ISequencer scheduler,
        Func<bool, CancellationToken, Task> close)
    {
        FilingId = filingId;
        Title = title;
        _notesText = storedNotes ?? string.Empty;
        _handler = handler;
        _loc = localization;
        _close = close;

        var isIdle = this.WhenAnyValue(x => x.IsLoading, loading => !loading);
        SaveCommand = ReactiveCommand.CreateFromTask(SaveAsync, isIdle, outputScheduler: scheduler);
        CancelCommand = ReactiveCommand.CreateFromTask(
            ct => _close(_isListOutdated, ct), isIdle, outputScheduler: scheduler);
        SaveCommand.ThrownExceptions.Subscribe(ex => ErrorMessage = ex.Message);
    }

    public Guid FilingId { get; }

    public string Title { get; }

    public string NotesText
    {
        get => _notesText;
        set => this.RaiseAndSetIfChanged(ref _notesText, value);
    }

    public ReactiveCommand<RxVoid, RxVoid> SaveCommand { get; }

    public ReactiveCommand<RxVoid, RxVoid> CancelCommand { get; }

    protected override string ErrorText(Error error) => error.Code switch
    {
        ErrorCodes.FILING_NOTES_TOO_LONG => _loc[nameof(Strings.Filings_Notes_Error_TooLong)],
        ErrorCodes.FILING_NOTES_LOCKED => _loc[nameof(Strings.Filings_Notes_Error_Locked)],
        ErrorCodes.FILING_NOTES_STALE or ErrorCodes.NOT_FOUND => _loc[nameof(Strings.Filings_Notes_Error_Stale)],
        _ => SaveErrorText.For(error, _loc) ?? error.Message,
    };

    private Task SaveAsync(CancellationToken ct)
    {
        var command = new UpdateFilingPaymentNotesCommand(FilingId, NotesText);
        return RunBusyAsync(
            async () =>
            {
                var result = await BackgroundWork.RunAsync(() => _handler.HandleAsync(command, ct), ct);
                _isListOutdated |= !result.IsSuccess && result.Error.Code
                    is ErrorCodes.FILING_NOTES_STALE or ErrorCodes.NOT_FOUND or ErrorCodes.FILING_NOTES_LOCKED;
                return result;
            },
            _ => _close(true, ct));
    }
}
