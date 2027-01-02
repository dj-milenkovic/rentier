using System.Globalization;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;
using FluentAssertions;
using NSubstitute;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Desktop.Models;
using Rentier.Desktop.Resources;
using Rentier.Desktop.Services;
using Rentier.Desktop.ViewModels;
using Rentier.Domain.Enums;
using Rentier.Application.Enums;
using Rentier.Tests.Common.Globalization;
using ReactiveUI;
using Xunit;

namespace Rentier.UnitTests;

public class FilingsViewModelTests
{
    private static IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>> MockGetFilings(
        FilingsPageResult? page = null)
    {
        var mock = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        mock.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<FilingsPageResult, Error>.Success(
                page ?? new FilingsPageResult([], 0, 1)));
        return mock;
    }

    private static ICommandHandler<UpdateFilingStatusCommand, Result<VoidResult, Error>> MockUpdateStatus() =>
        Substitute.For<ICommandHandler<UpdateFilingStatusCommand, Result<VoidResult, Error>>>();

    private static ICommandHandler<UpdatePaymentReferenceCommand, Result<VoidResult, Error>> MockUpdateRef() =>
        Substitute.For<ICommandHandler<UpdatePaymentReferenceCommand, Result<VoidResult, Error>>>();

    private static ICommandHandler<DeleteFilingCommand, Result<VoidResult, Error>> MockDelete() =>
        Substitute.For<ICommandHandler<DeleteFilingCommand, Result<VoidResult, Error>>>();

    private static FilingRowDto MakeDto(
        FilingStatus status = FilingStatus.Init,
        DateOnly? deadline = null) =>
        new(Guid.NewGuid(), status, IncomeType.Dividend, "ACME Corp",
            deadline ?? new DateOnly(2024, 4, 30), 100m, null);

    private static ICommandHandler<ExportFilingCommand, Result<ExportFilingResult, Error>> MockExport() =>
        Substitute.For<ICommandHandler<ExportFilingCommand, Result<ExportFilingResult, Error>>>();

    private static ICommandHandler<BulkDeleteFilingsCommand, Result<VoidResult, Error>> MockBulkDeleteFilings() =>
        Substitute.For<ICommandHandler<BulkDeleteFilingsCommand, Result<VoidResult, Error>>>();

    private static ICommandHandler<ExportFilingCommand, Result<ExportFilingResult, Error>> MockExportSuccess(ExportFilingResult? result = null)
    {
        var mock = Substitute.For<ICommandHandler<ExportFilingCommand, Result<ExportFilingResult, Error>>>();
        mock.HandleAsync(Arg.Any<ExportFilingCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<ExportFilingResult, Error>.Success(result ?? new ExportFilingResult([], "test.xml")));
        return mock;
    }

    private static FilingsViewModel CreateVm(
        IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>? getFilings = null,
        ICommandHandler<UpdateFilingStatusCommand, Result<VoidResult, Error>>? updateStatus = null,
        ICommandHandler<UpdatePaymentReferenceCommand, Result<VoidResult, Error>>? updateRef = null,
        ICommandHandler<DeleteFilingCommand, Result<VoidResult, Error>>? deleteFiling = null,
        IConfirmationService? confirmation = null,
        ICommandHandler<ExportFilingCommand, Result<ExportFilingResult, Error>>? exportFiling = null,
        IFileSaveService? fileSave = null,
        INavigationService? navigation = null,
        ILocalizationService? localization = null)
    {
        return new FilingsViewModel(
            new FilingsHandlers(
                getFilings ?? MockGetFilings(),
                updateStatus ?? MockUpdateStatus(),
                updateRef ?? MockUpdateRef(),
                deleteFiling ?? MockDelete(),
                exportFiling ?? MockExport(),
                MockBulkDeleteFilings(),
                Substitute.For<ICommandHandler<UpdateFilingPaymentNotesCommand, Result<VoidResult, Error>>>()),
            confirmation ?? DesktopTestDoubles.Confirmation(),
            fileSave ?? DesktopTestDoubles.FileSave(),
            navigation ?? Substitute.For<INavigationService>(),
            ImmediateSequencer.Instance,
            localization);
    }

    private static ICommandHandler<ExportFilingCommand, Result<ExportFilingResult, Error>> MockExportFailure(string code)
    {
        var mock = MockExport();
        mock.HandleAsync(Arg.Any<ExportFilingCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<ExportFilingResult, Error>.Failure(new Error(code, "raw technical message")));
        return mock;
    }

    [Fact]
    public async Task OnActivation_TriggersLoadPage()
    {
        var getFilings = MockGetFilings();
        var vm = CreateVm(getFilings: getFilings);

        using var _ = await vm.ActivateAsync();

        await getFilings.Received(1).HandleAsync(
            Arg.Any<GetFilingsQuery>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LoadPage_WhenQuerySucceeds_PopulatesRowsAndClearsError()
    {
        var dto = MakeDto();
        var page = new FilingsPageResult([dto], 1, 1);
        var vm = CreateVm(getFilings: MockGetFilings(page));

        using var _ = await vm.ActivateAsync();

        vm.Rows.Should().HaveCount(1);
        vm.Rows[0].Id.Should().Be(dto.Id);
        vm.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task LoadPage_WhenQueryFails_SetsErrorMessageAndLeavesRowsEmpty()
    {
        var mock = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        mock.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<FilingsPageResult, Error>.Failure(
                new Error("INFRA", "DB connection lost")));
        var vm = CreateVm(getFilings: mock);

        using var _ = await vm.ActivateAsync();

        vm.ErrorMessage.Should().Be("DB connection lost");
        vm.Rows.Should().BeEmpty();
    }

    [Fact]
    public async Task LoadPage_SetsIsLoadingFalseOnComplete()
    {
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();

        vm.IsLoading.Should().BeFalse();
    }

    [Fact]
    public async Task IsEmpty_WhenNoRows_IsTrue()
    {
        var vm = CreateVm(getFilings: MockGetFilings());
        using var _ = await vm.ActivateAsync();

        vm.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task IsEmpty_WhenRowsPresent_IsFalse()
    {
        var page = new FilingsPageResult([MakeDto()], 1, 1);
        var vm = CreateVm(getFilings: MockGetFilings(page));
        using var _ = await vm.ActivateAsync();

        vm.IsEmpty.Should().BeFalse();
    }

    [Fact]
    public async Task AdvanceStatusCommand_WhenHandlerSucceeds_ReloadsPage()
    {
        var updateStatus = MockUpdateStatus();
        updateStatus.HandleAsync(Arg.Any<UpdateFilingStatusCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));

        var getFilings = MockGetFilings();
        var vm = CreateVm(getFilings: getFilings, updateStatus: updateStatus);
        using var _ = await vm.ActivateAsync();

        await vm.AdvanceStatusCommand.RunAsync((Guid.NewGuid(), FilingStatus.Filed));

        // LoadPage called once on activation + once after status update
        await getFilings.Received(2).HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AdvanceStatusCommand_WhenHandlerFails_SetsErrorMessage()
    {
        var updateStatus = MockUpdateStatus();
        updateStatus.HandleAsync(Arg.Any<UpdateFilingStatusCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Failure(new Error("DOMAIN_ERROR", "Bad transition")));

        var vm = CreateVm(updateStatus: updateStatus);
        using var _ = await vm.ActivateAsync();

        await vm.AdvanceStatusCommand.RunAsync((Guid.NewGuid(), FilingStatus.Paid));

        vm.ErrorMessage.Should().Be("Bad transition");
    }

    [Fact]
    public async Task DeleteCommand_ConfirmFalse_DoesNotCallDelete()
    {
        var deleteMock = MockDelete();
        var vm = CreateVm(
            deleteFiling: deleteMock,
            confirmation: DesktopTestDoubles.Confirmation(false));

        using var _ = await vm.ActivateAsync();
        await vm.DeleteCommand.RunAsync(Guid.NewGuid());

        await deleteMock.DidNotReceive().HandleAsync(Arg.Any<DeleteFilingCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteCommand_ConfirmTrue_CallsDeleteAndReloads()
    {
        var deleteMock = MockDelete();
        deleteMock.HandleAsync(Arg.Any<DeleteFilingCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));

        var getFilings = MockGetFilings();
        var vm = CreateVm(
            getFilings: getFilings,
            deleteFiling: deleteMock,
            confirmation: DesktopTestDoubles.Confirmation(true));

        using var _ = await vm.ActivateAsync();
        await vm.DeleteCommand.RunAsync(Guid.NewGuid());

        await deleteMock.Received(1).HandleAsync(Arg.Any<DeleteFilingCommand>(), Arg.Any<CancellationToken>());
        // LoadPage: activation + after delete
        await getFilings.Received(2).HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteCommand_LastItemOnPageBeyondOne_DecrementsPage()
    {
        var deleteMock = MockDelete();
        deleteMock.HandleAsync(Arg.Any<DeleteFilingCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));

        var page = new FilingsPageResult([MakeDto()], 31, 2);
        var getFilings = MockGetFilings(page);
        var vm = CreateVm(
            getFilings: getFilings,
            deleteFiling: deleteMock,
            confirmation: DesktopTestDoubles.Confirmation(true));

        using var _ = await vm.ActivateAsync();

        var emptyAfterDelete = new FilingsPageResult([], 0, 1);
        getFilings.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<FilingsPageResult, Error>.Success(emptyAfterDelete));

        await vm.DeleteCommand.RunAsync(Guid.NewGuid());

        vm.TotalPages.Should().Be(1);
    }

    [Fact]
    public void InitialSortState_IsFilingDeadlineDescending()
    {
        var vm = CreateVm();

        vm.SortColumn.Should().Be(FilingSortColumn.FilingDeadline);
        vm.SortDescending.Should().BeTrue();
    }

    [Fact]
    public async Task LoadPage_ConstructsQueryWithCurrentSortState()
    {
        var getFilings = MockGetFilings();
        var vm = CreateVm(getFilings: getFilings);
        using var _ = await vm.ActivateAsync();

        await getFilings.Received(1).HandleAsync(
            Arg.Is<GetFilingsQuery>(q =>
                q!.SortColumn == FilingSortColumn.FilingDeadline &&
                q.SortDescending == true),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ApplySortCommand_SameColumn_AscendingToDescending()
    {
        var getFilings = MockGetFilings(new FilingsPageResult([MakeDto()], 40, 2));
        var vm = CreateVm(getFilings: getFilings);
        using var _ = await vm.ActivateAsync();

        await vm.ApplySortCommand.RunAsync(("TaxPayable", null));
        vm.SortColumn.Should().Be(FilingSortColumn.TaxPayable);
        vm.SortDescending.Should().BeFalse();

        await vm.ApplySortCommand.RunAsync(("TaxPayable", null));

        vm.SortDescending.Should().BeTrue();
        vm.SortColumn.Should().Be(FilingSortColumn.TaxPayable);
    }

    [Fact]
    public async Task ApplySortCommand_SameColumn_TogglesDirectionKeepsPage()
    {
        var getFilings = MockGetFilings(new FilingsPageResult([MakeDto()], 40, 2));
        var vm = CreateVm(getFilings: getFilings);
        using var _ = await vm.ActivateAsync();

        await vm.ApplySortCommand.RunAsync(("TaxPayable", null));

        var pageBefore = vm.CurrentPage;
        await vm.ApplySortCommand.RunAsync(("TaxPayable", null));

        vm.SortDescending.Should().BeTrue();
        vm.SortColumn.Should().Be(FilingSortColumn.TaxPayable);
        vm.CurrentPage.Should().Be(pageBefore);
    }

    [Fact]
    public async Task ApplySortCommand_SameColumn_ThirdClick_ClearsSortToUnsorted()
    {
        var getFilings = MockGetFilings(new FilingsPageResult([MakeDto()], 10, 1));
        var vm = CreateVm(getFilings: getFilings);
        using var _ = await vm.ActivateAsync();

        await vm.ApplySortCommand.RunAsync(("IncomeType", null));
        vm.SortColumn.Should().Be(FilingSortColumn.IncomeType);
        vm.SortDescending.Should().BeFalse();

        await vm.ApplySortCommand.RunAsync(("IncomeType", null));
        vm.SortDescending.Should().BeTrue();

        await vm.ApplySortCommand.RunAsync(("IncomeType", null));

        vm.SortColumn.Should().BeNull("third click on the same column clears the sort");
        vm.SortDescending.Should().BeFalse();
    }

    [Fact]
    public async Task ApplySortCommand_UnsortedColumn_FirstClick_SetsAscending()
    {
        var getFilings = MockGetFilings(new FilingsPageResult([MakeDto()], 10, 1));
        var vm = CreateVm(getFilings: getFilings);
        using var _ = await vm.ActivateAsync();

        await vm.ApplySortCommand.RunAsync(("FilingDeadline", null));
        vm.SortColumn.Should().BeNull();

        await vm.ApplySortCommand.RunAsync(("TaxPayable", null));

        vm.SortColumn.Should().Be(FilingSortColumn.TaxPayable);
        vm.SortDescending.Should().BeFalse("first click from unsorted sets ascending");
    }

    [Fact]
    public async Task ApplySortCommand_DifferentColumn_ResetsToAscendingOnNewColumn()
    {
        var getFilings = MockGetFilings(new FilingsPageResult([MakeDto()], 40, 2));
        var vm = CreateVm(getFilings: getFilings);
        using var _ = await vm.ActivateAsync();

        await vm.NextPageCommand.RunAsync();
        vm.CurrentPage.Should().Be(2);

        await vm.ApplySortCommand.RunAsync(("IncomeType", null));

        vm.SortColumn.Should().Be(FilingSortColumn.IncomeType, "arrow should move to new column");
        vm.SortDescending.Should().BeFalse("clicking a new column always starts ascending");
        vm.CurrentPage.Should().Be(1, "changing column resets pagination to page 1");
    }

    [Fact]
    public async Task ApplySortCommand_SameColumn_DoesNotResetCurrentPage()
    {
        var getFilings = MockGetFilings(new FilingsPageResult([MakeDto()], 40, 2));
        var vm = CreateVm(getFilings: getFilings);
        using var _ = await vm.ActivateAsync();

        await vm.NextPageCommand.RunAsync();
        vm.CurrentPage.Should().Be(2);

        await vm.ApplySortCommand.RunAsync(("FilingDeadline", true));

        vm.CurrentPage.Should().Be(2);
    }

    [Fact]
    public async Task ApplySortCommand_DifferentColumn_SetsNewColumnAscendingResetsPage()
    {
        var getFilings = MockGetFilings(new FilingsPageResult([MakeDto()], 40, 2));
        var vm = CreateVm(getFilings: getFilings);
        using var _ = await vm.ActivateAsync();

        await vm.NextPageCommand.RunAsync();
        vm.CurrentPage.Should().Be(2);

        await vm.ApplySortCommand.RunAsync(("TaxPayable", null));

        vm.SortColumn.Should().Be(FilingSortColumn.TaxPayable);
        vm.SortDescending.Should().BeFalse();
        vm.CurrentPage.Should().Be(1);
    }

    [Fact]
    public async Task ApplySortCommand_UnknownColumnTag_IsNoOp()
    {
        var getFilings = MockGetFilings();
        var vm = CreateVm(getFilings: getFilings);
        using var _ = await vm.ActivateAsync();

        await vm.ApplySortCommand.RunAsync(("UnknownColumn", null));

        vm.SortColumn.Should().Be(FilingSortColumn.FilingDeadline);
        vm.SortDescending.Should().BeTrue();
    }

    [Fact]
    public async Task SavePaymentRefCommand_WhenSuccessful_ReloadsPage()
    {
        var updateRef = MockUpdateRef();
        updateRef.HandleAsync(Arg.Any<UpdatePaymentReferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));

        var getFilings = MockGetFilings();
        var vm = CreateVm(getFilings: getFilings, updateRef: updateRef);
        using var _ = await vm.ActivateAsync();

        await vm.SavePaymentRefCommand.RunAsync((Guid.NewGuid(), "REF123"));

        // LoadPage: 1 on activation + 1 after save
        await getFilings.Received(2).HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SavePaymentRefCommand_WhenHandlerFails_SetsErrorMessage()
    {
        var updateRef = MockUpdateRef();
        updateRef.HandleAsync(Arg.Any<UpdatePaymentReferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Failure(new Error("UPDATE_FAILED", "Update failed")));

        var vm = CreateVm(updateRef: updateRef);
        using var _ = await vm.ActivateAsync();

        await vm.SavePaymentRefCommand.RunAsync((Guid.NewGuid(), "REF123"));

        vm.ErrorMessage.Should().Be("Update failed");
    }

    [Fact]
    public async Task ExportCommand_WhenSuccessful_SavesExportedBytesUnderSuggestedName()
    {
        byte[] bytes = [1, 2, 3];
        var exportHandler = MockExportSuccess(new ExportFilingResult(bytes, "test.xml"));
        var fileSave = DesktopTestDoubles.FileSave();

        var vm = CreateVm(exportFiling: exportHandler, fileSave: fileSave);
        using var _ = await vm.ActivateAsync();

        await vm.ExportCommand.RunAsync(Guid.NewGuid());

        await fileSave.Received(1).SaveAsync(Arg.Is<FileSaveRequest>(r =>
            r.SuggestedFileName == "test.xml" && r.Content == bytes));
    }

    [Fact]
    public async Task ExportCommand_WhenSuccessful_OffersXmlFileTypeWithLocalizedTexts()
    {
        var fileSave = DesktopTestDoubles.FileSave();
        var vm = CreateVm(exportFiling: MockExportSuccess(), fileSave: fileSave);
        using var _ = await vm.ActivateAsync();

        await vm.ExportCommand.RunAsync(Guid.NewGuid());

        await fileSave.Received(1).SaveAsync(Arg.Is<FileSaveRequest>(r =>
            r.Title == Strings.Filings_Export_SaveDialog_Title
            && r.FileTypeName == Strings.Filings_Export_Filter_Xml
            && r.Patterns.SequenceEqual(new[] { "*.xml" })));
    }

    [Fact]
    public async Task ExportCommand_WhenHandlerFails_DoesNotOpenSaveDialog()
    {
        var exportHandler = MockExport();
        exportHandler.HandleAsync(Arg.Any<ExportFilingCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<ExportFilingResult, Error>.Failure(new Error("EXPORT_FAILED", "boom")));
        var fileSave = DesktopTestDoubles.FileSave();
        var vm = CreateVm(exportFiling: exportHandler, fileSave: fileSave);
        using var _ = await vm.ActivateAsync();

        await vm.ExportCommand.RunAsync(Guid.NewGuid());

        await fileSave.DidNotReceive().SaveAsync(Arg.Any<FileSaveRequest>());
    }

    [Fact]
    public async Task DeleteCommand_Executed_AsksConfirmationWithLocalizedFilingDeleteTexts()
    {
        var confirmation = DesktopTestDoubles.Confirmation();
        var vm = CreateVm(confirmation: confirmation);
        using var _ = await vm.ActivateAsync();

        await vm.DeleteCommand.RunAsync(Guid.NewGuid());

        await confirmation.Received(1).ConfirmAsync(new ConfirmationRequest(
            Strings.Filings_Delete_Confirmation_Title,
            Strings.Filings_Delete_Confirmation_Message,
            Strings.Filings_Delete_Confirm_Button,
            Strings.Filings_Delete_Cancel_Button));
    }

    [Fact]
    public void NewFilingCommand_Executed_NavigatesToManualFiling()
    {
        var navigation = Substitute.For<INavigationService>();
        var vm = CreateVm(navigation: navigation);

        vm.NewFilingCommand.Execute().Subscribe();

        navigation.Received(1).NavigateToManualFiling();
    }

    [Fact]
    public async Task ExportCommand_WhenHandlerFails_SetsErrorMessage()
    {
        var exportHandler = Substitute.For<ICommandHandler<ExportFilingCommand, Result<ExportFilingResult, Error>>>();
        exportHandler.HandleAsync(Arg.Any<ExportFilingCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<ExportFilingResult, Error>.Failure(new Error("EXPORT_FAILED", "Export failed")));

        var vm = CreateVm(exportFiling: exportHandler);
        using var _ = await vm.ActivateAsync();

        await vm.ExportCommand.RunAsync(Guid.NewGuid());

        vm.ErrorMessage.Should().Be("Export failed");
    }

    [Theory]
    [InlineData(ErrorCodes.FILING_EXPORT_INVALID_CHARACTER_FULL_NAME, nameof(Strings.Filings_Export_Error_InvalidCharacter_FullName))]
    [InlineData(ErrorCodes.FILING_EXPORT_INVALID_CHARACTER_ADDRESS, nameof(Strings.Filings_Export_Error_InvalidCharacter_Address))]
    [InlineData(ErrorCodes.FILING_EXPORT_INVALID_CHARACTER_PHONE_NUMBER, nameof(Strings.Filings_Export_Error_InvalidCharacter_PhoneNumber))]
    [InlineData(ErrorCodes.FILING_EXPORT_INVALID_CHARACTER_EMAIL, nameof(Strings.Filings_Export_Error_InvalidCharacter_Email))]
    [InlineData(ErrorCodes.FILING_EXPORT_INVALID_CHARACTER_PAYMENT_NOTES, nameof(Strings.Filings_Export_Error_InvalidCharacter_PaymentNotes))]
    public async Task ExportCommand_InvalidCharacterError_ShowsLocalizedFieldMessage(string code, string key)
    {
        var vm = CreateVm(exportFiling: MockExportFailure(code));
        using var _ = await vm.ActivateAsync();

        await vm.ExportCommand.RunAsync(Guid.NewGuid());

        vm.ErrorMessage.Should().Be(LocalizationService.CreateEnglish()[key]);
    }

    [Theory]
    [InlineData(ErrorCodes.FILING_EXPORT_INVALID_CHARACTER_FULL_NAME, nameof(Strings.Filings_Export_Error_InvalidCharacter_FullName))]
    [InlineData(ErrorCodes.FILING_EXPORT_INVALID_CHARACTER_ADDRESS, nameof(Strings.Filings_Export_Error_InvalidCharacter_Address))]
    [InlineData(ErrorCodes.FILING_EXPORT_INVALID_CHARACTER_PHONE_NUMBER, nameof(Strings.Filings_Export_Error_InvalidCharacter_PhoneNumber))]
    [InlineData(ErrorCodes.FILING_EXPORT_INVALID_CHARACTER_EMAIL, nameof(Strings.Filings_Export_Error_InvalidCharacter_Email))]
    [InlineData(ErrorCodes.FILING_EXPORT_INVALID_CHARACTER_PAYMENT_NOTES, nameof(Strings.Filings_Export_Error_InvalidCharacter_PaymentNotes))]
    public async Task ExportCommand_InvalidCharacterErrorInSerbian_ShowsSerbianFieldMessage(string code, string key)
    {
        var localization = new LocalizationService();
        localization.SetCulture("sr-Latn");
        var vm = CreateVm(exportFiling: MockExportFailure(code), localization: localization);
        using var _ = await vm.ActivateAsync();

        await vm.ExportCommand.RunAsync(Guid.NewGuid());

        vm.ErrorMessage.Should().Be(SrLatnStrings.All[key]);
    }

    [Fact]
    public async Task ExportCommand_InvalidCharacterError_DoesNotOpenSaveDialog()
    {
        var fileSave = DesktopTestDoubles.FileSave();
        var vm = CreateVm(
            exportFiling: MockExportFailure(ErrorCodes.FILING_EXPORT_INVALID_CHARACTER_FULL_NAME), fileSave: fileSave);
        using var _ = await vm.ActivateAsync();

        await vm.ExportCommand.RunAsync(Guid.NewGuid());

        await fileSave.DidNotReceive().SaveAsync(Arg.Any<FileSaveRequest>());
    }

    [Fact]
    public void HasReportFilter_WhenReportIdFilterIsNull_ReturnsFalse()
    {
        var vm = CreateVm();

        vm.HasReportFilter.Should().BeFalse();
    }

    [Fact]
    public void HasReportFilter_WhenReportIdFilterIsSet_ReturnsTrue()
    {
        var vm = CreateVm();

        vm.ReportIdFilter = Guid.NewGuid();

        vm.HasReportFilter.Should().BeTrue();
    }

    [Fact]
    public void ClearReportFilterCommand_WhenNoReportFilter_CannotExecute()
    {
        var vm = CreateVm();
        var canExecute = true;

        vm.ClearReportFilterCommand.CanExecute.Subscribe(v => canExecute = v);
        canExecute.Should().BeFalse();
    }

    [Fact]
    public void ClearReportFilterCommand_WhenExecuted_SetsReportIdFilterToNull()
    {
        var vm = CreateVm();
        vm.ReportIdFilter = Guid.NewGuid();

        vm.ClearReportFilterCommand.Execute(RxVoid.Default).Subscribe();

        vm.ReportIdFilter.Should().BeNull();
        vm.HasReportFilter.Should().BeFalse();
    }

    [Fact]
    public async Task ClearReportFilterCommand_WhenExecuted_TriggersLoadPageCommand()
    {
        var getFilings = MockGetFilings();
        var vm = CreateVm(getFilings: getFilings);
        vm.ReportIdFilter = Guid.NewGuid();
        await vm.LoadPageCommand.SettleAsync();

        using var _ = await vm.ActivateAsync();

        getFilings.ClearReceivedCalls();

        await vm.ClearReportFilterCommand.RunAsync(RxVoid.Default);
        await vm.LoadPageCommand.SettleAsync();

        await getFilings.Received().HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>());
    }

    // Helper: apply a Status filter using the flyout VM and wait for InvokeCommand to propagate
    private static void ApplyStatusFilter(FilingsViewModel vm, params FilingStatus[] excluded)
    {
        foreach (var item in vm.StatusFilter.WorkingItems)
            item.IsChecked = !excluded.Contains(item.Value);
        vm.StatusFilter.ApplyCommand.Execute().Subscribe();
    }

    [Fact]
    public void StatusFilter_DefaultState_AllItemsCheckedAndInactive()
    {
        var vm = CreateVm();

        vm.StatusFilter.WorkingItems.Should().HaveCount(3);
        vm.StatusFilter.WorkingItems.Should().AllSatisfy(i => i.IsChecked.Should().BeTrue());
        vm.StatusFilter.IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task StatusFilter_Apply_SetsIsActiveAndTriggersLoadPage()
    {
        var getFilings = MockGetFilings();
        var vm = CreateVm(getFilings: getFilings);
        using var _ = await vm.ActivateAsync();
        getFilings.ClearReceivedCalls();

        ApplyStatusFilter(vm, FilingStatus.Paid);

        await vm.LoadPageCommand.SettleAsync();

        vm.StatusFilter.IsActive.Should().BeTrue();
        vm.HasActiveFilters.Should().BeTrue();
        await getFilings.Received().HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StatusFilter_Apply_AllChecked_IsActiveFalseAndNoFilter()
    {
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();

        await vm.StatusFilter.ApplyCommand.RunAsync();
        await vm.LoadPageCommand.SettleAsync();

        vm.StatusFilter.IsActive.Should().BeFalse();
        vm.HasActiveFilters.Should().BeFalse();
    }

    [Fact]
    public async Task StatusFilter_LoadPage_PassesStatusesInColumnFilter()
    {
        GetFilingsQuery? capturedQuery = null;
        var mock = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        mock.HandleAsync(Arg.Do<GetFilingsQuery>(q => capturedQuery = q), Arg.Any<CancellationToken>())
            .Returns(Result<FilingsPageResult, Error>.Success(new FilingsPageResult([], 0, 1)));

        var vm = CreateVm(getFilings: mock);
        using var _ = await vm.ActivateAsync();
        capturedQuery = null;

        ApplyStatusFilter(vm, FilingStatus.Paid);

        await vm.LoadPageCommand.SettleAsync();
        await vm.LoadPageCommand.SettleAsync();

        capturedQuery.Should().NotBeNull();
        capturedQuery!.ColumnFilter.Should().NotBeNull();
        capturedQuery.ColumnFilter!.Statuses.Should().NotBeNull();
        capturedQuery.ColumnFilter.Statuses!.Should().Contain(FilingStatus.Init);
        capturedQuery.ColumnFilter.Statuses!.Should().Contain(FilingStatus.Filed);
        capturedQuery.ColumnFilter.Statuses!.Should().NotContain(FilingStatus.Paid);
    }

    [Fact]
    public void IncomeTypeFilter_DefaultState_AllItemsCheckedAndInactive()
    {
        var vm = CreateVm();

        vm.IncomeTypeFilter.WorkingItems.Should().HaveCount(2);
        vm.IncomeTypeFilter.WorkingItems.Should().AllSatisfy(i => i.IsChecked.Should().BeTrue());
        vm.IncomeTypeFilter.IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task IncomeTypeFilter_Apply_SetsIsActiveAndTriggersLoad()
    {
        var getFilings = MockGetFilings();
        var vm = CreateVm(getFilings: getFilings);
        using var _ = await vm.ActivateAsync();
        getFilings.ClearReceivedCalls();

        vm.IncomeTypeFilter.WorkingItems.First(i => i.Value == IncomeType.Interest).IsChecked = false;
        await vm.IncomeTypeFilter.ApplyCommand.RunAsync();
        await vm.LoadPageCommand.SettleAsync();

        vm.IncomeTypeFilter.IsActive.Should().BeTrue();
        vm.HasActiveFilters.Should().BeTrue();
        await getFilings.Received().HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PayingEntityFilter_Apply_WithText_SetsIsActiveAndTriggersLoad()
    {
        var getFilings = MockGetFilings();
        var vm = CreateVm(getFilings: getFilings);
        using var _ = await vm.ActivateAsync();
        getFilings.ClearReceivedCalls();

        vm.PayingEntityFilter.WorkingText = "ACME";
        await vm.PayingEntityFilter.ApplyCommand.RunAsync();
        await vm.LoadPageCommand.SettleAsync();

        vm.PayingEntityFilter.IsActive.Should().BeTrue();
        vm.HasActiveFilters.Should().BeTrue();
        await getFilings.Received().HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PayingEntityFilter_Apply_WithEmpty_ClearsFilter()
    {
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();
        vm.PayingEntityFilter.WorkingText = "ACME";
        await vm.PayingEntityFilter.ApplyCommand.RunAsync();
        await vm.LoadPageCommand.SettleAsync();

        vm.PayingEntityFilter.IsOpen = true;
        vm.PayingEntityFilter.WorkingText = "";
        await vm.PayingEntityFilter.ApplyCommand.RunAsync();
        await vm.LoadPageCommand.SettleAsync();

        vm.PayingEntityFilter.IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task PaymentReferenceFilter_Apply_WithText_SetsIsActive()
    {
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();

        vm.PaymentReferenceFilter.WorkingText = "REF-001";
        await vm.PaymentReferenceFilter.ApplyCommand.RunAsync();
        await vm.LoadPageCommand.SettleAsync();

        vm.PaymentReferenceFilter.IsActive.Should().BeTrue();
        vm.HasActiveFilters.Should().BeTrue();
    }

    [Fact]
    public async Task DeadlineFilter_Apply_WithText_SetsIsActive()
    {
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();

        vm.DeadlineFilter.WorkingText = "2025-07";
        await vm.DeadlineFilter.ApplyCommand.RunAsync();
        await vm.LoadPageCommand.SettleAsync();

        vm.DeadlineFilter.IsActive.Should().BeTrue();
        vm.HasActiveFilters.Should().BeTrue();
    }

    private static async Task<FilingColumnFilter?> DeadlineFilterSent(string text)
    {
        GetFilingsQuery? capturedQuery = null;
        var mock = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        mock.HandleAsync(Arg.Do<GetFilingsQuery>(q => capturedQuery = q), Arg.Any<CancellationToken>())
            .Returns(Result<FilingsPageResult, Error>.Success(new FilingsPageResult([], 0, 1)));
        var vm = CreateVm(getFilings: mock);
        using var _ = await vm.ActivateAsync();

        vm.DeadlineFilter.WorkingText = text;
        await vm.DeadlineFilter.ApplyCommand.RunAsync();
        await vm.LoadPageCommand.SettleAsync();

        return capturedQuery!.ColumnFilter;
    }

    [Fact]
    public async Task DeadlineFilter_WholeDateInSerbianFormat_FiltersOnThatDate()
    {
        using var _ = new CultureScope(DesktopTestDoubles.RegionFormat().CultureFor(RegionFormatPreference.Serbian));

        var filter = await DeadlineFilterSent("15.03.2026.");

        filter!.FilingDeadline.Should().Be(new DateOnly(2026, 3, 15));
    }

    [Fact]
    public async Task DeadlineFilter_WholeDate_SendsNoTextSearch()
    {
        using var _ = new CultureScope(DesktopTestDoubles.RegionFormat().CultureFor(RegionFormatPreference.Serbian));

        var filter = await DeadlineFilterSent("15.03.2026.");

        filter!.FilingDeadlineText.Should().BeNull();
    }

    [Fact]
    public async Task DeadlineFilter_RegionFormatChangedAfterApply_StillFiltersOnAppliedDate()
    {
        GetFilingsQuery? capturedQuery = null;
        var mock = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        mock.HandleAsync(Arg.Do<GetFilingsQuery>(q => capturedQuery = q), Arg.Any<CancellationToken>())
            .Returns(Result<FilingsPageResult, Error>.Success(new FilingsPageResult([], 0, 1)));
        var vm = CreateVm(getFilings: mock);
        using var _ = await vm.ActivateAsync();
        using (new CultureScope(DesktopTestDoubles.RegionCulture(RegionFormatPreference.Serbian)))
        {
            vm.DeadlineFilter.WorkingText = "05.03.2026.";
            await vm.DeadlineFilter.ApplyCommand.RunAsync();
            await vm.LoadPageCommand.SettleAsync();
        }

        using var english = new CultureScope(CultureInfo.GetCultureInfo("en-US"));
        await vm.LoadPageCommand.RunAsync();

        capturedQuery!.ColumnFilter!.FilingDeadline.Should().Be(new DateOnly(2026, 3, 5));
    }

    [Fact]
    public async Task DeadlineFilter_PartOfIsoDate_SearchesText()
    {
        var filter = await DeadlineFilterSent("2025-07");

        filter!.FilingDeadlineText.Should().Be("2025-07");
    }

    [Fact]
    public async Task DeadlineFilter_AppliedWhilePageIsLoading_ReloadsWithFilter()
    {
        var (getFilings, queries, release) = HeldGetFilings();
        var vm = CreateVm(getFilings: getFilings);
        using var _ = vm.Activator.Activate();

        vm.DeadlineFilter.WorkingText = "2025-07";
        await vm.DeadlineFilter.ApplyCommand.RunAsync();
        release();
        await vm.LoadPageCommand.SettleAsync();

        queries.Should().HaveCount(2);
        queries[^1].ColumnFilter!.FilingDeadlineText.Should().Be("2025-07");
    }

    [Fact]
    public async Task ReportIdFilter_AssignedWhilePageIsLoading_ReloadsForThatReport()
    {
        var (getFilings, queries, release) = HeldGetFilings();
        var vm = CreateVm(getFilings: getFilings);
        using var _ = vm.Activator.Activate();
        var reportId = Guid.NewGuid();

        vm.ReportIdFilter = reportId;
        release();
        await vm.LoadPageCommand.SettleAsync();

        queries.Should().HaveCount(2);
        queries[^1].ReportIdFilter.Should().Be(reportId);
    }

    [Fact]
    public async Task ReportIdFilter_PageDeactivatedDuringReload_CancelsTheReload()
    {
        var tokens = new List<CancellationToken>();
        var reloadStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        handler.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Do<CancellationToken>(tokens.Add))
            .Returns(Result<FilingsPageResult, Error>.Success(new FilingsPageResult([], 0, 1)));
        var vm = CreateVm(getFilings: handler);
        var activation = await vm.ActivateAsync();
        var gate = new TaskCompletionSource<Result<FilingsPageResult, Error>>(TaskCreationOptions.RunContinuationsAsynchronously);
        handler.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                reloadStarted.TrySetResult();
                return gate.Task;
            });

        vm.ReportIdFilter = Guid.NewGuid();
        await reloadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        activation.Dispose();
        gate.SetResult(Result<FilingsPageResult, Error>.Success(new FilingsPageResult([], 0, 1)));

        tokens[^1].IsCancellationRequested.Should().BeTrue();
    }

    [Fact]
    public async Task ReportIdFilter_SupersededLoadThrows_ShowsNoError()
    {
        var first = new TaskCompletionSource<Result<FilingsPageResult, Error>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        handler.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(
                _ => first.Task,
                _ => Task.FromResult(Result<FilingsPageResult, Error>.Success(new FilingsPageResult([], 0, 1))));
        var vm = CreateVm(getFilings: handler);
        using var _ = vm.Activator.Activate();

        vm.ReportIdFilter = Guid.NewGuid();
        first.SetException(new InvalidOperationException("superseded"));
        await vm.LoadPageCommand.SettleAsync();

        vm.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task ReportIdFilter_ReloadThrows_ShowsTheError()
    {
        var handler = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        handler.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<FilingsPageResult, Error>.Success(new FilingsPageResult([], 0, 1)));
        var vm = CreateVm(getFilings: handler);
        using var _ = await vm.ActivateAsync();
        handler.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<Result<FilingsPageResult, Error>>(new InvalidOperationException("boom")));
        var shown = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.ErrorMessage) && vm.ErrorMessage is { } message)
                shown.TrySetResult(message);
        };

        vm.ReportIdFilter = Guid.NewGuid();

        var error = await shown.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        error.Should().Be("boom");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReportIdFilter_PageDeactivatedDuringReload_PublishesNoError(bool reloadIsQueued)
    {
        var ok = Result<FilingsPageResult, Error>.Success(new FilingsPageResult([], 0, 1));
        var gate = new TaskCompletionSource<Result<FilingsPageResult, Error>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var heldCall = reloadIsQueued ? 1 : 2;
        var handler = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        handler.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                if (Interlocked.Increment(ref calls) != heldCall)
                    return Task.FromResult(ok);

                started.TrySetResult();
                return reloadIsQueued ? gate.Task : gate.Task.WaitAsync(call.Arg<CancellationToken>());
            });
        var vm = CreateVm(getFilings: handler);
        var errors = new List<Exception>();
        using var _ = vm.LoadPageCommand.ThrownExceptions.Subscribe(errors.Add);
        var activation = vm.Activator.Activate();
        if (!reloadIsQueued)
            await vm.LoadPageCommand.SettleAsync();

        vm.ReportIdFilter = Guid.NewGuid();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        activation.Dispose();
        await Task.Delay(TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken);
        gate.TrySetResult(ok);
        await vm.LoadPageCommand.SettleAsync();

        errors.Should().BeEmpty();
    }

    [Fact]
    public async Task ReportIdFilter_ReassignedDuringReload_CancelsTheOlderReload()
    {
        var ok = Result<FilingsPageResult, Error>.Success(new FilingsPageResult([], 0, 1));
        var gate = new TaskCompletionSource<Result<FilingsPageResult, Error>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reloadStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tokens = new List<CancellationToken>();
        var handler = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        handler.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Do<CancellationToken>(tokens.Add))
            .Returns(Task.FromResult(ok));
        var vm = CreateVm(getFilings: handler);
        using var _ = await vm.ActivateAsync();
        handler.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                reloadStarted.TrySetResult();
                return gate.Task;
            });

        vm.ReportIdFilter = Guid.NewGuid();
        await reloadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        vm.ReportIdFilter = Guid.NewGuid();
        var olderWasCancelled = tokens[^1].IsCancellationRequested;
        gate.SetResult(ok);
        await vm.LoadPageCommand.SettleAsync();

        olderWasCancelled.Should().BeTrue();
        vm.ErrorMessage.Should().BeNull();
    }

    /// <summary>A filings query that records every call and answers none until released.</summary>
    private static (IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>, List<GetFilingsQuery>, Action) HeldGetFilings()
    {
        var queries = new List<GetFilingsQuery>();
        var gate = new TaskCompletionSource<Result<FilingsPageResult, Error>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        handler.HandleAsync(Arg.Do<GetFilingsQuery>(queries.Add), Arg.Any<CancellationToken>())
            .Returns(_ => gate.Task);
        return (handler, queries, () => gate.SetResult(
            Result<FilingsPageResult, Error>.Success(new FilingsPageResult([], 0, 1))));
    }

    [Fact]
    public async Task ClearFiltersCommand_ResetsAllFlyoutFilters()
    {
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();
        ApplyStatusFilter(vm, FilingStatus.Paid);
        await vm.LoadPageCommand.SettleAsync();
        vm.PayingEntityFilter.WorkingText = "ACME";
        await vm.PayingEntityFilter.ApplyCommand.RunAsync();
        await vm.LoadPageCommand.SettleAsync();

        await vm.ClearFiltersCommand.RunAsync();

        vm.StatusFilter.IsActive.Should().BeFalse();
        vm.StatusFilter.GetCommittedValues().Should().BeNull();
        vm.PayingEntityFilter.IsActive.Should().BeFalse();
        vm.PayingEntityFilter.GetCommittedValue().Should().BeNull();
        vm.IncomeTypeFilter.IsActive.Should().BeFalse();
        vm.PaymentReferenceFilter.IsActive.Should().BeFalse();
        vm.DeadlineFilter.IsActive.Should().BeFalse();
        vm.HasActiveFilters.Should().BeFalse();
    }

    [Fact]
    public async Task ClearFiltersCommand_CanExecute_FalseWhenNoFilters()
    {
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();

        bool canExecute = false;
        vm.ClearFiltersCommand.CanExecute.Subscribe(v => canExecute = v);

        canExecute.Should().BeFalse();
    }

    [Fact]
    public async Task ClearFiltersCommand_CanExecute_TrueWhenFilterActive()
    {
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();

        ApplyStatusFilter(vm, FilingStatus.Paid);

        await vm.LoadPageCommand.SettleAsync();

        bool canExecute = false;
        vm.ClearFiltersCommand.CanExecute.Subscribe(v => canExecute = v);

        canExecute.Should().BeTrue();
    }

    [Fact]
    public async Task SetReportIdFilter_ClearsAllFlyoutFilters()
    {
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();
        ApplyStatusFilter(vm, FilingStatus.Paid);
        await vm.LoadPageCommand.SettleAsync();
        vm.PayingEntityFilter.WorkingText = "ACME";
        await vm.PayingEntityFilter.ApplyCommand.RunAsync();
        await vm.LoadPageCommand.SettleAsync();

        vm.ReportIdFilter = Guid.NewGuid();

        await vm.LoadPageCommand.SettleAsync();

        vm.StatusFilter.IsActive.Should().BeFalse();
        vm.PayingEntityFilter.IsActive.Should().BeFalse();
        vm.HasActiveFilters.Should().BeFalse();
    }

    [Fact]
    public async Task IsFilterRowEnabled_FalseWhenReportIdFilterSet()
    {
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();

        vm.ReportIdFilter = Guid.NewGuid();

        await vm.LoadPageCommand.SettleAsync();

        vm.IsFilterRowEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task IsFilterRowEnabled_TrueWhenReportIdFilterNull()
    {
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();

        vm.IsFilterRowEnabled.Should().BeTrue();
    }

    [Fact]
    public async Task ClearingReportIdFilter_ReEnablesFilterRow()
    {
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();
        vm.ReportIdFilter = Guid.NewGuid();
        await vm.LoadPageCommand.SettleAsync();

        vm.ReportIdFilter = null;

        await vm.LoadPageCommand.SettleAsync();

        vm.IsFilterRowEnabled.Should().BeTrue();
    }

    [Fact]
    public async Task HasActiveFilters_TrueWhenMultipleFiltersActive()
    {
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();

        ApplyStatusFilter(vm, FilingStatus.Paid);

        await vm.LoadPageCommand.SettleAsync();
        vm.IncomeTypeFilter.WorkingItems.First(i => i.Value == IncomeType.Interest).IsChecked = false;
        await vm.IncomeTypeFilter.ApplyCommand.RunAsync();
        await vm.LoadPageCommand.SettleAsync();

        vm.HasActiveFilters.Should().BeTrue();
    }

    [Fact]
    public async Task ApplyingOneFilter_DoesNotResetOtherFlyout()
    {
        var vm = CreateVm();
        using var _ = await vm.ActivateAsync();

        ApplyStatusFilter(vm, FilingStatus.Paid);

        await vm.LoadPageCommand.SettleAsync();
        vm.PayingEntityFilter.WorkingText = "ACME";
        await vm.PayingEntityFilter.ApplyCommand.RunAsync();
        await vm.LoadPageCommand.SettleAsync();

        vm.StatusFilter.IsOpen = true;
        await vm.StatusFilter.ApplyCommand.RunAsync();
        await vm.LoadPageCommand.SettleAsync();

        vm.PayingEntityFilter.GetCommittedValue().Should().Be("ACME");
        vm.PayingEntityFilter.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task ReportIdFilter_ReassignedSameValueWhileActive_ReloadsFirstPage()
    {
        var getFilings = MockGetFilings(new FilingsPageResult([MakeDto()], 40, 2));
        var vm = CreateVm(getFilings: getFilings);
        using var _ = await vm.ActivateAsync();
        await vm.NextPageCommand.RunAsync();
        getFilings.ClearReceivedCalls();

        vm.ReportIdFilter = null;

        await vm.LoadPageCommand.SettleAsync();

        await getFilings.Received(1).HandleAsync(
            Arg.Is<GetFilingsQuery>(q => q!.Page == 1), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void ReportIdFilter_AssignedWhileInactive_DoesNotQueryUntilActivated()
    {
        var getFilings = MockGetFilings();
        var vm = CreateVm(getFilings: getFilings);

        vm.ReportIdFilter = Guid.NewGuid();

        getFilings.DidNotReceive().HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>());
    }

    // Bindings only re-read on PropertyChanged, so these must be raised after IsLoading turns false.

    [Fact]
    public async Task IsEmpty_LoadReturnsNoRows_NotifiesTrueWhenLoadingEnds()
    {
        var vm = CreateVm(getFilings: MockGetFilings());
        var notified = new List<bool>();
        using var subscription = vm.WhenAnyValue(x => x.IsEmpty).Subscribe(notified.Add);

        using var _ = await vm.ActivateAsync();

        notified.Should().EndWith(true);
    }

    [Fact]
    public async Task HasNextPage_LoadReturnsMorePages_NotifiesTrueWhenLoadingEnds()
    {
        var vm = CreateVm(getFilings: MockGetFilings(new FilingsPageResult([MakeDto()], 40, 2)));
        var notified = new List<bool>();
        using var subscription = vm.WhenAnyValue(x => x.HasNextPage).Subscribe(notified.Add);

        using var _ = await vm.ActivateAsync();

        notified.Should().EndWith(true);
    }

    [Fact]
    public async Task NextPageCommand_AfterLoadWithMorePages_CanExecute()
    {
        var vm = CreateVm(getFilings: MockGetFilings(new FilingsPageResult([MakeDto()], 40, 2)));
        var canExecute = new List<bool>();
        using var subscription = vm.NextPageCommand.CanExecute.Subscribe(canExecute.Add);

        using var _ = await vm.ActivateAsync();

        canExecute.Should().EndWith(true);
    }

    [Fact]
    public async Task LoadPageCommand_Executed_InvokesHandlerOffTheCallerSynchronizationContext()
    {
        var probe = new UiThreadProbe();
        var getFilings = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        getFilings.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                probe.Capture();
                return Task.FromResult(Result<FilingsPageResult, Error>.Success(new FilingsPageResult([], 0, 1)));
            });
        var vm = CreateVm(getFilings: getFilings);

        probe.StartUnderMarker(() => vm.LoadPageCommand.Execute().Subscribe());

        await probe.AssertHandlerRanOffMarkerAsync();
        await vm.LoadPageCommand.SettleAsync();
    }

    private static ICommandHandler<TCommand, Result<TValue, Error>> Probed<TCommand, TValue>(UiThreadProbe probe, TValue value)
    {
        var handler = Substitute.For<ICommandHandler<TCommand, Result<TValue, Error>>>();
        handler.HandleAsync(Arg.Any<TCommand>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                probe.Capture();
                return Result<TValue, Error>.Success(value);
            });
        return handler;
    }

    [Fact]
    public async Task ExportCommand_RunsHandlerOffUiThread()
    {
        var probe = new UiThreadProbe();
        var vm = CreateVm(exportFiling: Probed<ExportFilingCommand, ExportFilingResult>(probe, new ExportFilingResult([], "a.xml")));

        probe.StartUnderMarker(() => vm.ExportCommand.Execute(Guid.NewGuid()).Subscribe());

        await probe.AssertHandlerRanOffMarkerAsync();
        await vm.ExportCommand.SettleAsync();
    }

    [Fact]
    public async Task ExportCommand_Success_OpensSaveDialogOnUiThread()
    {
        var probe = new UiThreadProbe();
        var openedOnUiThread = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fileSave = Substitute.For<IFileSaveService>();
        fileSave.SaveAsync(Arg.Any<FileSaveRequest>())
            .Returns(_ =>
            {
                openedOnUiThread.TrySetResult(probe.IsOnMarker);
                return Task.FromResult(true);
            });
        var vm = CreateVm(
            exportFiling: Probed<ExportFilingCommand, ExportFilingResult>(probe, new ExportFilingResult([], "a.xml")),
            fileSave: fileSave);

        probe.StartUnderMarker(() => vm.ExportCommand.Execute(Guid.NewGuid()).Subscribe());

        var onUiThread = await openedOnUiThread.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        onUiThread.Should().BeTrue();
        await vm.ExportCommand.SettleAsync();
    }

    [Fact]
    public async Task DeleteCommand_RunsHandlerOffUiThread()
    {
        var probe = new UiThreadProbe();
        var vm = CreateVm(
            deleteFiling: Probed<DeleteFilingCommand, VoidResult>(probe, VoidResult.Value),
            confirmation: DesktopTestDoubles.Confirmation(true));

        probe.StartUnderMarker(() => vm.DeleteCommand.Execute(Guid.NewGuid()).Subscribe());

        await probe.AssertHandlerRanOffMarkerAsync();
        await vm.DeleteCommand.SettleAsync();
    }

    [Fact]
    public async Task ExportCommand_HandlerThrowsOnThePool_ShowsTheError()
    {
        var export = Substitute.For<ICommandHandler<ExportFilingCommand, Result<ExportFilingResult, Error>>>();
        export.HandleAsync(Arg.Any<ExportFilingCommand>(), Arg.Any<CancellationToken>())
            .Returns<Task<Result<ExportFilingResult, Error>>>(_ => throw new InvalidOperationException("boom"));
        var vm = CreateVm(exportFiling: export);
        using var activation = await vm.ActivateAsync();
        var shown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(vm.ErrorMessage) && vm.ErrorMessage == "boom")
                shown.TrySetResult();
        };

        vm.ExportCommand.Execute(Guid.NewGuid()).Subscribe(_ => { }, _ => { });
        await shown.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        vm.ErrorMessage.Should().Be("boom");
    }

    [Fact]
    public async Task DeleteCommand_AsksForConfirmationOnUiThread()
    {
        var probe = new UiThreadProbe();
        var askedOnUiThread = false;
        var confirmation = Substitute.For<IConfirmationService>();
        confirmation.ConfirmAsync(Arg.Any<ConfirmationRequest>())
            .Returns(_ =>
            {
                askedOnUiThread = probe.IsOnMarker;
                return Task.FromResult(false);
            });
        var vm = CreateVm(confirmation: confirmation);

        probe.StartUnderMarker(() => vm.DeleteCommand.Execute(Guid.NewGuid()).Subscribe());
        await vm.DeleteCommand.SettleAsync();

        askedOnUiThread.Should().BeTrue();
    }
}
