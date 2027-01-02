using FluentAssertions;
using NSubstitute;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Desktop.Resources;
using Rentier.Desktop.Services;
using Rentier.Desktop.ViewModels;
using Rentier.Domain.Enums;
using Xunit;

namespace Rentier.UnitTests;

/// <summary>Issue #347: editing the payment notes of a saved filing from the Filings page.</summary>
public sealed class FilingsViewModelNotesTests
{
    private const string STORED = "Isplata\u000Bdividende";

    private readonly IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>> _getFilings =
        Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();

    private readonly ICommandHandler<UpdateFilingPaymentNotesCommand, Result<VoidResult, Error>> _update =
        Substitute.For<ICommandHandler<UpdateFilingPaymentNotesCommand, Result<VoidResult, Error>>>();

    private readonly ICommandHandler<ExportFilingCommand, Result<ExportFilingResult, Error>> _export =
        Substitute.For<ICommandHandler<ExportFilingCommand, Result<ExportFilingResult, Error>>>();

    private readonly FilingRowDto _editable = new(
        Guid.NewGuid(), FilingStatus.Filed, IncomeType.Dividend, "AAPL",
        new DateOnly(2024, 2, 14), 141.06m, "97-123", STORED, CanEditPaymentNotes: true);

    private readonly FilingRowDto _locked = new(
        Guid.NewGuid(), FilingStatus.Paid, IncomeType.Dividend, "MSFT",
        new DateOnly(2024, 2, 14), 10.00m, null, "Isplata", CanEditPaymentNotes: false);

    public FilingsViewModelNotesTests()
    {
        _getFilings.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(_ => Result<FilingsPageResult, Error>.Success(new FilingsPageResult([_editable, _locked], 2, 1)));
        Answer(Result<VoidResult, Error>.Success(VoidResult.Value));
        _export.HandleAsync(Arg.Any<ExportFilingCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<ExportFilingResult, Error>.Failure(
                new Error(ErrorCodes.FILING_EXPORT_INVALID_CHARACTER_PAYMENT_NOTES, "raw")));
    }

    private void Answer(Result<VoidResult, Error> answer) =>
        _update.HandleAsync(Arg.Any<UpdateFilingPaymentNotesCommand>(), Arg.Any<CancellationToken>()).Returns(answer);

    private static ILocalizationService Localization(string culture)
    {
        var localization = new LocalizationService();
        localization.SetCulture(culture);
        return localization;
    }

    private FilingsViewModel CreateVm(string culture = "en") => new(
        new FilingsHandlers(
            _getFilings,
            Substitute.For<ICommandHandler<UpdateFilingStatusCommand, Result<VoidResult, Error>>>(),
            Substitute.For<ICommandHandler<UpdatePaymentReferenceCommand, Result<VoidResult, Error>>>(),
            Substitute.For<ICommandHandler<DeleteFilingCommand, Result<VoidResult, Error>>>(),
            _export,
            Substitute.For<ICommandHandler<BulkDeleteFilingsCommand, Result<VoidResult, Error>>>(),
            _update),
        DesktopTestDoubles.Confirmation(),
        DesktopTestDoubles.FileSave(),
        Substitute.For<INavigationService>(),
        ImmediateSequencer.Instance,
        Localization(culture));

    private async Task<FilingNotesEditorViewModel> OpenEditorAsync(FilingsViewModel vm)
    {
        await vm.EditNotesCommand.RunAsync(_editable.Id);
        return vm.NotesEditor!;
    }

    [Fact]
    public async Task EditNotesCommand_EditableRow_OpensEditorWithStoredNotes()
    {
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();

        var editor = await OpenEditorAsync(vm);

        vm.IsNotesEditorOpen.Should().BeTrue();
        editor.FilingId.Should().Be(_editable.Id);
        editor.NotesText.Should().Be(STORED);
        editor.Title.Should().Contain("AAPL").And.Contain(vm.Rows[0].DeadlineDisplay);
    }

    [Fact]
    public async Task EditNotesCommand_LockedRow_DoesNotOpenEditor()
    {
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();

        await vm.EditNotesCommand.RunAsync(_locked.Id);

        vm.IsNotesEditorOpen.Should().BeFalse();
    }

    [Fact]
    public async Task RowEditNotesCommand_Execute_OpensEditorForThatRow()
    {
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();

        await vm.Rows[0].EditNotesCommand.RunAsync();

        vm.NotesEditor!.FilingId.Should().Be(_editable.Id);
    }

    [Fact]
    public async Task SaveCommand_Success_ClosesEditorAndReloads()
    {
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();
        var editor = await OpenEditorAsync(vm);
        editor.NotesText = "Isplata dividende";

        await editor.SaveCommand.RunAsync();

        vm.IsNotesEditorOpen.Should().BeFalse();
        await _update.Received(1).HandleAsync(
            new UpdateFilingPaymentNotesCommand(_editable.Id, "Isplata dividende"), Arg.Any<CancellationToken>());
        await _getFilings.Received(2).HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SaveCommand_Failure_KeepsEditorOpenWithText()
    {
        Answer(Result<VoidResult, Error>.Failure(new Error(ErrorCodes.FILING_NOTES_STALE, "raw")));
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();
        var editor = await OpenEditorAsync(vm);
        editor.NotesText = "Typed";

        await editor.SaveCommand.RunAsync();

        vm.NotesEditor.Should().BeSameAs(editor);
        editor.NotesText.Should().Be("Typed");
        vm.ErrorMessage.Should().BeNull();
        await _getFilings.Received(1).HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("en", ErrorCodes.FILING_NOTES_TOO_LONG, nameof(Strings.Filings_Notes_Error_TooLong))]
    [InlineData("sr-Latn", ErrorCodes.FILING_NOTES_LOCKED, nameof(Strings.Filings_Notes_Error_Locked))]
    [InlineData("en", ErrorCodes.FILING_NOTES_STALE, nameof(Strings.Filings_Notes_Error_Stale))]
    [InlineData("sr-Latn", ErrorCodes.NOT_FOUND, nameof(Strings.Filings_Notes_Error_Stale))]
    [InlineData("en", ErrorCodes.FILING_SAVE_INVALID_CHARACTER_PAYMENT_NOTES, nameof(Strings.Save_Error_InvalidCharacter_PaymentNotes))]
    [InlineData("sr-Latn", ErrorCodes.FILING_SAVE_INVALID_CHARACTER_PAYMENT_NOTES, nameof(Strings.Save_Error_InvalidCharacter_PaymentNotes))]
    public async Task SaveCommand_EachErrorCode_ShowsLocalizedText(string culture, string code, string key)
    {
        Answer(Result<VoidResult, Error>.Failure(new Error(code, "raw")));
        var vm = CreateVm(culture);
        using var _ = await vm.ActivateAsync();
        var editor = await OpenEditorAsync(vm);

        await editor.SaveCommand.RunAsync();

        editor.ErrorMessage.Should().Be(Localization(culture)[key]).And.NotStartWith("[");
    }

    private void ReloadThrows()
    {
        var calls = 0;
        _getFilings.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(_ => ++calls == 1
                ? Result<FilingsPageResult, Error>.Success(new FilingsPageResult([_editable, _locked], 2, 1))
                : throw new InvalidOperationException("reload boom"));
    }

    [Fact]
    public async Task SaveCommand_ReloadThrowsAfterSave_ShowsTheErrorOnThePage()
    {
        ReloadThrows();
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();
        var editor = await OpenEditorAsync(vm);

        await editor.SaveCommand.RunAsync();

        vm.IsNotesEditorOpen.Should().BeFalse();
        vm.ErrorMessage.Should().Be("reload boom");
    }

    [Fact]
    public async Task CancelCommand_ReloadThrowsAfterStaleRefusal_ShowsTheErrorOnThePage()
    {
        ReloadThrows();
        Answer(Result<VoidResult, Error>.Failure(new Error(ErrorCodes.FILING_NOTES_STALE, "raw")));
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();
        var editor = await OpenEditorAsync(vm);
        await editor.SaveCommand.RunAsync();

        await editor.CancelCommand.RunAsync();

        vm.IsNotesEditorOpen.Should().BeFalse();
        vm.ErrorMessage.Should().Be("reload boom");
    }

    [Theory]
    [InlineData(ErrorCodes.FILING_NOTES_STALE)]
    [InlineData(ErrorCodes.FILING_NOTES_LOCKED)]
    [InlineData(ErrorCodes.NOT_FOUND)]
    public async Task CancelCommand_AfterRefusalThatOutdatesTheList_ReloadsThePage(string code)
    {
        Answer(Result<VoidResult, Error>.Failure(new Error(code, "raw")));
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();
        var editor = await OpenEditorAsync(vm);
        editor.NotesText = "Typed";
        await editor.SaveCommand.RunAsync();
        var textBeforeCancel = editor.NotesText;

        await editor.CancelCommand.RunAsync();

        textBeforeCancel.Should().Be("Typed");
        vm.IsNotesEditorOpen.Should().BeFalse();
        await _getFilings.Received(2).HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData(ErrorCodes.FILING_NOTES_TOO_LONG)]
    public async Task CancelCommand_ListStillCurrent_ClosesWithoutReloading(string? refusal)
    {
        if (refusal is not null)
            Answer(Result<VoidResult, Error>.Failure(new Error(refusal, "raw")));
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();
        var editor = await OpenEditorAsync(vm);
        if (refusal is not null)
            await editor.SaveCommand.RunAsync();

        await editor.CancelCommand.RunAsync();

        vm.IsNotesEditorOpen.Should().BeFalse();
        await _getFilings.Received(1).HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CancelCommand_Open_ClosesWithoutSaving()
    {
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();
        var editor = await OpenEditorAsync(vm);
        editor.NotesText = "Typed";

        await editor.CancelCommand.RunAsync();

        vm.IsNotesEditorOpen.Should().BeFalse();
        _update.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task SaveCommand_Success_ClearsEarlierExportError()
    {
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();
        await vm.ExportCommand.RunAsync(_editable.Id);
        var exportError = vm.ErrorMessage;
        var editor = await OpenEditorAsync(vm);

        await editor.SaveCommand.RunAsync();

        exportError.Should().NotBeNull();
        vm.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task SaveCommand_RunsHandlerOffUiThread()
    {
        var probe = new UiThreadProbe();
        _update.HandleAsync(Arg.Any<UpdateFilingPaymentNotesCommand>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                probe.Capture();
                return Result<VoidResult, Error>.Success(VoidResult.Value);
            });
        var vm = CreateVm();
        using var activation = await vm.ActivateAsync();
        var editor = await OpenEditorAsync(vm);

        probe.StartUnderMarker(() => editor.SaveCommand.Execute().Subscribe());

        await probe.AssertHandlerRanOffMarkerAsync();
        await editor.SaveCommand.SettleAsync();
    }

    [Theory]
    [InlineData("en", "Edit payment notes")]
    [InlineData("sr-Latn", "Izmeni napomenu o isplati")]
    public async Task ExportCommand_InvalidNotes_MessageNamesEditAction(string culture, string action)
    {
        var vm = CreateVm(culture);
        using var _ = await vm.ActivateAsync();

        await vm.ExportCommand.RunAsync(_editable.Id);

        vm.ErrorMessage.Should().Contain(action);
    }

    [Fact]
    public async Task SaveCommand_WhileSaving_NeitherSaveNorCancelCanExecute()
    {
        var pending = new TaskCompletionSource<Result<VoidResult, Error>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _update.HandleAsync(Arg.Any<UpdateFilingPaymentNotesCommand>(), Arg.Any<CancellationToken>())
            .Returns(pending.Task);
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();
        var editor = await OpenEditorAsync(vm);

        editor.SaveCommand.Execute().Subscribe();
        var canSave = ((System.Windows.Input.ICommand)editor.SaveCommand).CanExecute(null);
        var canCancel = ((System.Windows.Input.ICommand)editor.CancelCommand).CanExecute(null);
        pending.SetResult(Result<VoidResult, Error>.Success(VoidResult.Value));
        await editor.SaveCommand.SettleAsync();

        canSave.Should().BeFalse();
        canCancel.Should().BeFalse();
        vm.IsNotesEditorOpen.Should().BeFalse();
    }

    [Fact]
    public async Task SaveCommand_RetriedAfterFailure_SavesTheTypedTextAndCloses()
    {
        _update.HandleAsync(Arg.Any<UpdateFilingPaymentNotesCommand>(), Arg.Any<CancellationToken>())
            .Returns(
                Result<VoidResult, Error>.Failure(Error.Infrastructure("database is locked")),
                Result<VoidResult, Error>.Success(VoidResult.Value));
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();
        var editor = await OpenEditorAsync(vm);
        editor.NotesText = "Typed";
        await editor.SaveCommand.RunAsync();
        var firstError = editor.ErrorMessage;

        await editor.SaveCommand.RunAsync();

        firstError.Should().Be("database is locked");
        editor.ErrorMessage.Should().BeNull();
        vm.IsNotesEditorOpen.Should().BeFalse();
        await _update.Received(2).HandleAsync(
            new UpdateFilingPaymentNotesCommand(_editable.Id, "Typed"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SaveCommand_HandlerThrows_ShowsTheErrorInTheEditorAndKeepsText()
    {
        _update.HandleAsync(Arg.Any<UpdateFilingPaymentNotesCommand>(), Arg.Any<CancellationToken>())
            .Returns<Task<Result<VoidResult, Error>>>(_ => throw new InvalidOperationException("boom"));
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();
        var editor = await OpenEditorAsync(vm);
        editor.NotesText = "Typed";
        var shown = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        editor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(editor.ErrorMessage) && editor.ErrorMessage is { } message)
                shown.TrySetResult(message);
        };

        editor.SaveCommand.Execute().Subscribe(_ => { }, _ => { });
        var error = await shown.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        error.Should().Be("boom");
        vm.NotesEditor.Should().BeSameAs(editor);
        editor.NotesText.Should().Be("Typed");
        editor.IsLoading.Should().BeFalse();
    }

    [Fact]
    public async Task SaveCommand_Success_ChangesViewModelStateOnUiThread()
    {
        var probe = new UiThreadProbe();
        var vm = CreateVm();
        using var activation = await vm.ActivateAsync();
        var editor = await OpenEditorAsync(vm);
        var threads = new List<bool>();
        vm.PropertyChanged += (_, _) => threads.Add(probe.IsOnMarker);
        editor.PropertyChanged += (_, _) => threads.Add(probe.IsOnMarker);

        probe.StartUnderMarker(() => editor.SaveCommand.Execute().Subscribe());
        await editor.SaveCommand.SettleAsync();

        threads.Should().NotBeEmpty().And.NotContain(false);
    }

    [Fact]
    public async Task ReportIdFilter_ChangedWhileEditorOpen_KeepsEditorBoundToTheSameFiling()
    {
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();
        var editor = await OpenEditorAsync(vm);
        editor.NotesText = "Typed";

        vm.ReportIdFilter = Guid.NewGuid();
        await vm.LoadPageCommand.SettleAsync();
        await editor.SaveCommand.RunAsync();

        await _update.Received(1).HandleAsync(
            new UpdateFilingPaymentNotesCommand(_editable.Id, "Typed"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Reactivation_EditorOpen_KeepsEditorAndTypedText()
    {
        var vm = CreateVm();
        var first = await vm.ActivateAsync();
        var editor = await OpenEditorAsync(vm);
        editor.NotesText = "Typed";

        first.Dispose();
        using var second = await vm.ActivateAsync();

        vm.NotesEditor.Should().BeSameAs(editor);
        editor.NotesText.Should().Be("Typed");
    }
}
