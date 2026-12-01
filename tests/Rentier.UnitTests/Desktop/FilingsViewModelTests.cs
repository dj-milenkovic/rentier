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
        INavigationService? navigation = null)
    {
        return new FilingsViewModel(
            new FilingsHandlers(
                getFilings ?? MockGetFilings(),
                updateStatus ?? MockUpdateStatus(),
                updateRef ?? MockUpdateRef(),
                deleteFiling ?? MockDelete(),
                exportFiling ?? MockExport(),
                MockBulkDeleteFilings()),
            confirmation ?? DesktopTestDoubles.Confirmation(),
            fileSave ?? DesktopTestDoubles.FileSave(),
            navigation ?? Substitute.For<INavigationService>(),
            ImmediateSequencer.Instance);
    }

    [Fact]
    public void OnActivation_TriggersLoadPageWithDefaultAllFilter()
    {
        var getFilings = MockGetFilings();
        var vm = CreateVm(getFilings: getFilings);

        using var _ = vm.Activator.Activate();

        getFilings.Received(1).HandleAsync(
            Arg.Is<GetFilingsQuery>(q => q!.Filter == FilingFilterMode.All),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public void LoadPage_WhenQuerySucceeds_PopulatesRowsAndClearsError()
    {
        var dto = MakeDto();
        var page = new FilingsPageResult([dto], 1, 1);
        var vm = CreateVm(getFilings: MockGetFilings(page));

        using var _ = vm.Activator.Activate();

        vm.Rows.Should().HaveCount(1);
        vm.Rows[0].Id.Should().Be(dto.Id);
        vm.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public void LoadPage_WhenQueryFails_SetsErrorMessageAndLeavesRowsEmpty()
    {
        var mock = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        mock.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<FilingsPageResult, Error>.Failure(
                new Error("INFRA", "DB connection lost")));
        var vm = CreateVm(getFilings: mock);

        using var _ = vm.Activator.Activate();

        vm.ErrorMessage.Should().Be("DB connection lost");
        vm.Rows.Should().BeEmpty();
    }

    [Fact]
    public void LoadPage_SetsIsLoadingFalseOnComplete()
    {
        var vm = CreateVm();
        using var _ = vm.Activator.Activate();

        vm.IsLoading.Should().BeFalse();
    }

    [Fact]
    public void IsEmpty_WhenNoRows_IsTrue()
    {
        var vm = CreateVm(getFilings: MockGetFilings());
        using var _ = vm.Activator.Activate();

        vm.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void IsEmpty_WhenRowsPresent_IsFalse()
    {
        var page = new FilingsPageResult([MakeDto()], 1, 1);
        var vm = CreateVm(getFilings: MockGetFilings(page));
        using var _ = vm.Activator.Activate();

        vm.IsEmpty.Should().BeFalse();
    }

    [Fact]
    public void AdvanceStatusCommand_WhenHandlerSucceeds_ReloadsPage()
    {
        var updateStatus = MockUpdateStatus();
        updateStatus.HandleAsync(Arg.Any<UpdateFilingStatusCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));

        var getFilings = MockGetFilings();
        var vm = CreateVm(getFilings: getFilings, updateStatus: updateStatus);
        using var _ = vm.Activator.Activate();

        vm.AdvanceStatusCommand.Execute((Guid.NewGuid(), FilingStatus.Filed)).Subscribe();

        getFilings.Received(2).HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void AdvanceStatusCommand_WhenHandlerFails_SetsErrorMessage()
    {
        var updateStatus = MockUpdateStatus();
        updateStatus.HandleAsync(Arg.Any<UpdateFilingStatusCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Failure(new Error("DOMAIN_ERROR", "Bad transition")));

        var vm = CreateVm(updateStatus: updateStatus);
        using var _ = vm.Activator.Activate();

        vm.AdvanceStatusCommand.Execute((Guid.NewGuid(), FilingStatus.Paid)).Subscribe();

        vm.ErrorMessage.Should().Be("Bad transition");
    }

    [Fact]
    public void DeleteCommand_ConfirmFalse_DoesNotCallDelete()
    {
        var deleteMock = MockDelete();
        var vm = CreateVm(
            deleteFiling: deleteMock,
            confirmation: DesktopTestDoubles.Confirmation(false));

        using var _ = vm.Activator.Activate();
        vm.DeleteCommand.Execute(Guid.NewGuid()).Subscribe();

        deleteMock.DidNotReceive().HandleAsync(Arg.Any<DeleteFilingCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void DeleteCommand_ConfirmTrue_CallsDeleteAndReloads()
    {
        var deleteMock = MockDelete();
        deleteMock.HandleAsync(Arg.Any<DeleteFilingCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));

        var getFilings = MockGetFilings();
        var vm = CreateVm(
            getFilings: getFilings,
            deleteFiling: deleteMock,
            confirmation: DesktopTestDoubles.Confirmation(true));

        using var _ = vm.Activator.Activate();
        vm.DeleteCommand.Execute(Guid.NewGuid()).Subscribe();

        deleteMock.Received(1).HandleAsync(Arg.Any<DeleteFilingCommand>(), Arg.Any<CancellationToken>());
        getFilings.Received(2).HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void DeleteCommand_LastItemOnPageBeyondOne_DecrementsPage()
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

        using var _ = vm.Activator.Activate();

        var emptyAfterDelete = new FilingsPageResult([], 0, 1);
        getFilings.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<FilingsPageResult, Error>.Success(emptyAfterDelete));

        vm.DeleteCommand.Execute(Guid.NewGuid()).Subscribe();

        vm.TotalPages.Should().Be(1);
    }

    [Fact]
    public void FilterToggle_ShowAllChange_ResetsPageToOneAndReloads()
    {
        var getFilings = MockGetFilings();
        var vm = CreateVm(getFilings: getFilings);
        using var _ = vm.Activator.Activate();

        vm.ShowAll = false;

        getFilings.Received(2).HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>());

        getFilings.Received(1).HandleAsync(
            Arg.Is<GetFilingsQuery>(q =>
                q!.Filter == FilingFilterMode.Unpaid && q.Page == 1),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public void InitialSortState_IsFilingDeadlineDescending()
    {
        var vm = CreateVm();

        vm.SortColumn.Should().Be(FilingSortColumn.FilingDeadline);
        vm.SortDescending.Should().BeTrue();
    }

    [Fact]
    public void LoadPage_ConstructsQueryWithCurrentSortState()
    {
        var getFilings = MockGetFilings();
        var vm = CreateVm(getFilings: getFilings);
        using var _ = vm.Activator.Activate();

        getFilings.Received(1).HandleAsync(
            Arg.Is<GetFilingsQuery>(q =>
                q!.SortColumn == FilingSortColumn.FilingDeadline &&
                q.SortDescending == true),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public void ApplySortCommand_SameColumn_AscendingToDescending()
    {
        var getFilings = MockGetFilings(new FilingsPageResult([MakeDto()], 40, 2));
        var vm = CreateVm(getFilings: getFilings);
        using var _ = vm.Activator.Activate();

        vm.ApplySortCommand.Execute(("TaxPayable", null)).Subscribe();
        vm.SortColumn.Should().Be(FilingSortColumn.TaxPayable);
        vm.SortDescending.Should().BeFalse();

        vm.ApplySortCommand.Execute(("TaxPayable", null)).Subscribe();

        vm.SortDescending.Should().BeTrue();
        vm.SortColumn.Should().Be(FilingSortColumn.TaxPayable);
    }

    [Fact]
    public void ApplySortCommand_SameColumn_TogglesDirectionKeepsPage()
    {
        var getFilings = MockGetFilings(new FilingsPageResult([MakeDto()], 40, 2));
        var vm = CreateVm(getFilings: getFilings);
        using var _ = vm.Activator.Activate();

        vm.ApplySortCommand.Execute(("TaxPayable", null)).Subscribe();

        var pageBefore = vm.CurrentPage;
        vm.ApplySortCommand.Execute(("TaxPayable", null)).Subscribe();

        vm.SortDescending.Should().BeTrue();
        vm.SortColumn.Should().Be(FilingSortColumn.TaxPayable);
        vm.CurrentPage.Should().Be(pageBefore);
    }

    [Fact]
    public void ApplySortCommand_SameColumn_ThirdClick_ClearsSortToUnsorted()
    {
        var getFilings = MockGetFilings(new FilingsPageResult([MakeDto()], 10, 1));
        var vm = CreateVm(getFilings: getFilings);
        using var _ = vm.Activator.Activate();

        vm.ApplySortCommand.Execute(("IncomeType", null)).Subscribe();
        vm.SortColumn.Should().Be(FilingSortColumn.IncomeType);
        vm.SortDescending.Should().BeFalse();

        vm.ApplySortCommand.Execute(("IncomeType", null)).Subscribe();
        vm.SortDescending.Should().BeTrue();

        vm.ApplySortCommand.Execute(("IncomeType", null)).Subscribe();

        vm.SortColumn.Should().BeNull("third click on the same column clears the sort");
        vm.SortDescending.Should().BeFalse();
    }

    [Fact]
    public void ApplySortCommand_UnsortedColumn_FirstClick_SetsAscending()
    {
        var getFilings = MockGetFilings(new FilingsPageResult([MakeDto()], 10, 1));
        var vm = CreateVm(getFilings: getFilings);
        using var _ = vm.Activator.Activate();

        vm.ApplySortCommand.Execute(("FilingDeadline", null)).Subscribe();
        vm.SortColumn.Should().BeNull();

        vm.ApplySortCommand.Execute(("TaxPayable", null)).Subscribe();

        vm.SortColumn.Should().Be(FilingSortColumn.TaxPayable);
        vm.SortDescending.Should().BeFalse("first click from unsorted sets ascending");
    }

    [Fact]
    public void ApplySortCommand_DifferentColumn_ResetsToAscendingOnNewColumn()
    {
        var getFilings = MockGetFilings(new FilingsPageResult([MakeDto()], 40, 2));
        var vm = CreateVm(getFilings: getFilings);
        using var _ = vm.Activator.Activate();

        vm.NextPageCommand.Execute().Subscribe();
        vm.CurrentPage.Should().Be(2);

        vm.ApplySortCommand.Execute(("IncomeType", null)).Subscribe();

        vm.SortColumn.Should().Be(FilingSortColumn.IncomeType, "arrow should move to new column");
        vm.SortDescending.Should().BeFalse("clicking a new column always starts ascending");
        vm.CurrentPage.Should().Be(1, "changing column resets pagination to page 1");
    }

    [Fact]
    public void ApplySortCommand_SameColumn_DoesNotResetCurrentPage()
    {
        var getFilings = MockGetFilings(new FilingsPageResult([MakeDto()], 40, 2));
        var vm = CreateVm(getFilings: getFilings);
        using var _ = vm.Activator.Activate();

        vm.NextPageCommand.Execute().Subscribe();
        vm.CurrentPage.Should().Be(2);

        vm.ApplySortCommand.Execute(("FilingDeadline", true)).Subscribe();

        vm.CurrentPage.Should().Be(2);
    }

    [Fact]
    public void ApplySortCommand_DifferentColumn_SetsNewColumnAscendingResetsPage()
    {
        var getFilings = MockGetFilings(new FilingsPageResult([MakeDto()], 40, 2));
        var vm = CreateVm(getFilings: getFilings);
        using var _ = vm.Activator.Activate();

        vm.NextPageCommand.Execute().Subscribe();
        vm.CurrentPage.Should().Be(2);

        vm.ApplySortCommand.Execute(("TaxPayable", null)).Subscribe();

        vm.SortColumn.Should().Be(FilingSortColumn.TaxPayable);
        vm.SortDescending.Should().BeFalse();
        vm.CurrentPage.Should().Be(1);
    }

    [Fact]
    public void ApplySortCommand_UnknownColumnTag_IsNoOp()
    {
        var getFilings = MockGetFilings();
        var vm = CreateVm(getFilings: getFilings);
        using var _ = vm.Activator.Activate();

        vm.ApplySortCommand.Execute(("UnknownColumn", null)).Subscribe();

        vm.SortColumn.Should().Be(FilingSortColumn.FilingDeadline);
        vm.SortDescending.Should().BeTrue();
    }

    [Fact]
    public void SavePaymentRefCommand_WhenSuccessful_ReloadsPage()
    {
        var updateRef = MockUpdateRef();
        updateRef.HandleAsync(Arg.Any<UpdatePaymentReferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));

        var getFilings = MockGetFilings();
        var vm = CreateVm(getFilings: getFilings, updateRef: updateRef);
        using var _ = vm.Activator.Activate();

        vm.SavePaymentRefCommand.Execute((Guid.NewGuid(), "REF123")).Subscribe();

        getFilings.Received(2).HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void SavePaymentRefCommand_WhenHandlerFails_SetsErrorMessage()
    {
        var updateRef = MockUpdateRef();
        updateRef.HandleAsync(Arg.Any<UpdatePaymentReferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Failure(new Error("UPDATE_FAILED", "Update failed")));

        var vm = CreateVm(updateRef: updateRef);
        using var _ = vm.Activator.Activate();

        vm.SavePaymentRefCommand.Execute((Guid.NewGuid(), "REF123")).Subscribe();

        vm.ErrorMessage.Should().Be("Update failed");
    }

    [Fact]
    public void ExportCommand_WhenSuccessful_SavesExportedBytesUnderSuggestedName()
    {
        byte[] bytes = [1, 2, 3];
        var exportHandler = MockExportSuccess(new ExportFilingResult(bytes, "test.xml"));
        var fileSave = DesktopTestDoubles.FileSave();

        var vm = CreateVm(exportFiling: exportHandler, fileSave: fileSave);
        using var _ = vm.Activator.Activate();

        vm.ExportCommand.Execute(Guid.NewGuid()).Subscribe();

        fileSave.Received(1).SaveAsync(Arg.Is<FileSaveRequest>(r =>
            r.SuggestedFileName == "test.xml" && r.Content == bytes));
    }

    [Fact]
    public void ExportCommand_WhenSuccessful_OffersXmlFileTypeWithLocalizedTexts()
    {
        var fileSave = DesktopTestDoubles.FileSave();
        var vm = CreateVm(exportFiling: MockExportSuccess(), fileSave: fileSave);
        using var _ = vm.Activator.Activate();

        vm.ExportCommand.Execute(Guid.NewGuid()).Subscribe();

        fileSave.Received(1).SaveAsync(Arg.Is<FileSaveRequest>(r =>
            r.Title == Strings.Filings_Export_SaveDialog_Title
            && r.FileTypeName == Strings.Filings_Export_Filter_Xml
            && r.Patterns.SequenceEqual(new[] { "*.xml" })));
    }

    [Fact]
    public void ExportCommand_WhenHandlerFails_DoesNotOpenSaveDialog()
    {
        var exportHandler = MockExport();
        exportHandler.HandleAsync(Arg.Any<ExportFilingCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<ExportFilingResult, Error>.Failure(new Error("EXPORT_FAILED", "boom")));
        var fileSave = DesktopTestDoubles.FileSave();
        var vm = CreateVm(exportFiling: exportHandler, fileSave: fileSave);
        using var _ = vm.Activator.Activate();

        vm.ExportCommand.Execute(Guid.NewGuid()).Subscribe();

        fileSave.DidNotReceive().SaveAsync(Arg.Any<FileSaveRequest>());
    }

    [Fact]
    public void DeleteCommand_Executed_AsksConfirmationWithLocalizedFilingDeleteTexts()
    {
        var confirmation = DesktopTestDoubles.Confirmation();
        var vm = CreateVm(confirmation: confirmation);
        using var _ = vm.Activator.Activate();

        vm.DeleteCommand.Execute(Guid.NewGuid()).Subscribe();

        confirmation.Received(1).ConfirmAsync(new ConfirmationRequest(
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
    public void ExportCommand_WhenHandlerFails_SetsErrorMessage()
    {
        var exportHandler = Substitute.For<ICommandHandler<ExportFilingCommand, Result<ExportFilingResult, Error>>>();
        exportHandler.HandleAsync(Arg.Any<ExportFilingCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<ExportFilingResult, Error>.Failure(new Error("EXPORT_FAILED", "Export failed")));

        var vm = CreateVm(exportFiling: exportHandler);
        using var _ = vm.Activator.Activate();

        vm.ExportCommand.Execute(Guid.NewGuid()).Subscribe();

        vm.ErrorMessage.Should().Be("Export failed");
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
    public void ClearReportFilterCommand_WhenExecuted_TriggersLoadPageCommand()
    {
        var getFilings = MockGetFilings();
        var vm = CreateVm(getFilings: getFilings);
        vm.ReportIdFilter = Guid.NewGuid();

        using var _ = vm.Activator.Activate();

        getFilings.ClearReceivedCalls();

        vm.ClearReportFilterCommand.Execute(RxVoid.Default).Subscribe();

        getFilings.Received().HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>());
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
    public void StatusFilter_Apply_SetsIsActiveAndTriggersLoadPage()
    {
        var getFilings = MockGetFilings();
        var vm = CreateVm(getFilings: getFilings);
        using var _ = vm.Activator.Activate();
        getFilings.ClearReceivedCalls();

        ApplyStatusFilter(vm, FilingStatus.Paid);

        vm.StatusFilter.IsActive.Should().BeTrue();
        vm.HasActiveFilters.Should().BeTrue();
        getFilings.Received().HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void StatusFilter_Apply_AllChecked_IsActiveFalseAndNoFilter()
    {
        var vm = CreateVm();
        using var _ = vm.Activator.Activate();

        vm.StatusFilter.ApplyCommand.Execute().Subscribe();

        vm.StatusFilter.IsActive.Should().BeFalse();
        vm.HasActiveFilters.Should().BeFalse();
    }

    [Fact]
    public void StatusFilter_LoadPage_PassesStatusesInColumnFilter()
    {
        GetFilingsQuery? capturedQuery = null;
        var mock = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        mock.HandleAsync(Arg.Do<GetFilingsQuery>(q => capturedQuery = q), Arg.Any<CancellationToken>())
            .Returns(Result<FilingsPageResult, Error>.Success(new FilingsPageResult([], 0, 1)));

        var vm = CreateVm(getFilings: mock);
        using var _ = vm.Activator.Activate();
        capturedQuery = null;

        ApplyStatusFilter(vm, FilingStatus.Paid);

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
    public void IncomeTypeFilter_Apply_SetsIsActiveAndTriggersLoad()
    {
        var getFilings = MockGetFilings();
        var vm = CreateVm(getFilings: getFilings);
        using var _ = vm.Activator.Activate();
        getFilings.ClearReceivedCalls();

        vm.IncomeTypeFilter.WorkingItems.First(i => i.Value == IncomeType.Interest).IsChecked = false;
        vm.IncomeTypeFilter.ApplyCommand.Execute().Subscribe();

        vm.IncomeTypeFilter.IsActive.Should().BeTrue();
        vm.HasActiveFilters.Should().BeTrue();
        getFilings.Received().HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void PayingEntityFilter_Apply_WithText_SetsIsActiveAndTriggersLoad()
    {
        var getFilings = MockGetFilings();
        var vm = CreateVm(getFilings: getFilings);
        using var _ = vm.Activator.Activate();
        getFilings.ClearReceivedCalls();

        vm.PayingEntityFilter.WorkingText = "ACME";
        vm.PayingEntityFilter.ApplyCommand.Execute().Subscribe();

        vm.PayingEntityFilter.IsActive.Should().BeTrue();
        vm.HasActiveFilters.Should().BeTrue();
        getFilings.Received().HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void PayingEntityFilter_Apply_WithEmpty_ClearsFilter()
    {
        var vm = CreateVm();
        using var _ = vm.Activator.Activate();
        vm.PayingEntityFilter.WorkingText = "ACME";
        vm.PayingEntityFilter.ApplyCommand.Execute().Subscribe();

        vm.PayingEntityFilter.IsOpen = true;
        vm.PayingEntityFilter.WorkingText = "";
        vm.PayingEntityFilter.ApplyCommand.Execute().Subscribe();

        vm.PayingEntityFilter.IsActive.Should().BeFalse();
    }

    [Fact]
    public void PaymentReferenceFilter_Apply_WithText_SetsIsActive()
    {
        var vm = CreateVm();
        using var _ = vm.Activator.Activate();

        vm.PaymentReferenceFilter.WorkingText = "REF-001";
        vm.PaymentReferenceFilter.ApplyCommand.Execute().Subscribe();

        vm.PaymentReferenceFilter.IsActive.Should().BeTrue();
        vm.HasActiveFilters.Should().BeTrue();
    }

    [Fact]
    public void DeadlineFilter_Apply_WithText_SetsIsActive()
    {
        var vm = CreateVm();
        using var _ = vm.Activator.Activate();

        vm.DeadlineFilter.WorkingText = "2025-07";
        vm.DeadlineFilter.ApplyCommand.Execute().Subscribe();

        vm.DeadlineFilter.IsActive.Should().BeTrue();
        vm.HasActiveFilters.Should().BeTrue();
    }

    [Fact]
    public void ClearFiltersCommand_ResetsAllFlyoutFilters()
    {
        var vm = CreateVm();
        using var _ = vm.Activator.Activate();
        ApplyStatusFilter(vm, FilingStatus.Paid);
        vm.PayingEntityFilter.WorkingText = "ACME";
        vm.PayingEntityFilter.ApplyCommand.Execute().Subscribe();

        vm.ClearFiltersCommand.Execute().Subscribe();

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
    public void ClearFiltersCommand_CanExecute_FalseWhenNoFilters()
    {
        var vm = CreateVm();
        using var _ = vm.Activator.Activate();

        bool canExecute = false;
        vm.ClearFiltersCommand.CanExecute.Subscribe(v => canExecute = v);

        canExecute.Should().BeFalse();
    }

    [Fact]
    public void ClearFiltersCommand_CanExecute_TrueWhenFilterActive()
    {
        var vm = CreateVm();
        using var _ = vm.Activator.Activate();

        ApplyStatusFilter(vm, FilingStatus.Paid);

        bool canExecute = false;
        vm.ClearFiltersCommand.CanExecute.Subscribe(v => canExecute = v);

        canExecute.Should().BeTrue();
    }

    [Fact]
    public void SetReportIdFilter_ClearsAllFlyoutFilters()
    {
        var vm = CreateVm();
        using var _ = vm.Activator.Activate();
        ApplyStatusFilter(vm, FilingStatus.Paid);
        vm.PayingEntityFilter.WorkingText = "ACME";
        vm.PayingEntityFilter.ApplyCommand.Execute().Subscribe();

        vm.ReportIdFilter = Guid.NewGuid();

        vm.StatusFilter.IsActive.Should().BeFalse();
        vm.PayingEntityFilter.IsActive.Should().BeFalse();
        vm.HasActiveFilters.Should().BeFalse();
    }

    [Fact]
    public void IsFilterRowEnabled_FalseWhenReportIdFilterSet()
    {
        var vm = CreateVm();
        using var _ = vm.Activator.Activate();

        vm.ReportIdFilter = Guid.NewGuid();

        vm.IsFilterRowEnabled.Should().BeFalse();
    }

    [Fact]
    public void IsFilterRowEnabled_TrueWhenReportIdFilterNull()
    {
        var vm = CreateVm();
        using var _ = vm.Activator.Activate();

        vm.IsFilterRowEnabled.Should().BeTrue();
    }

    [Fact]
    public void ClearingReportIdFilter_ReEnablesFilterRow()
    {
        var vm = CreateVm();
        using var _ = vm.Activator.Activate();
        vm.ReportIdFilter = Guid.NewGuid();

        vm.ReportIdFilter = null;

        vm.IsFilterRowEnabled.Should().BeTrue();
    }

    [Fact]
    public void HasActiveFilters_TrueWhenMultipleFiltersActive()
    {
        var vm = CreateVm();
        using var _ = vm.Activator.Activate();

        ApplyStatusFilter(vm, FilingStatus.Paid);
        vm.IncomeTypeFilter.WorkingItems.First(i => i.Value == IncomeType.Interest).IsChecked = false;
        vm.IncomeTypeFilter.ApplyCommand.Execute().Subscribe();

        vm.HasActiveFilters.Should().BeTrue();
    }

    [Fact]
    public void ApplyingOneFilter_DoesNotResetOtherFlyout()
    {
        var vm = CreateVm();
        using var _ = vm.Activator.Activate();

        ApplyStatusFilter(vm, FilingStatus.Paid);
        vm.PayingEntityFilter.WorkingText = "ACME";
        vm.PayingEntityFilter.ApplyCommand.Execute().Subscribe();

        vm.StatusFilter.IsOpen = true;
        vm.StatusFilter.ApplyCommand.Execute().Subscribe();

        vm.PayingEntityFilter.GetCommittedValue().Should().Be("ACME");
        vm.PayingEntityFilter.IsActive.Should().BeTrue();
    }

    [Fact]
    public void ReportIdFilter_ReassignedSameValueWhileActive_ReloadsFirstPage()
    {
        var getFilings = MockGetFilings(new FilingsPageResult([MakeDto()], 40, 2));
        var vm = CreateVm(getFilings: getFilings);
        using var _ = vm.Activator.Activate();
        vm.NextPageCommand.Execute().Subscribe();
        getFilings.ClearReceivedCalls();

        vm.ReportIdFilter = null;

        getFilings.Received(1).HandleAsync(
            Arg.Is<GetFilingsQuery>(q => q!.Page == 1), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void ShowAll_ReassignedSameValueWhileActive_ReloadsFirstPage()
    {
        var getFilings = MockGetFilings(new FilingsPageResult([MakeDto()], 40, 2));
        var vm = CreateVm(getFilings: getFilings);
        using var _ = vm.Activator.Activate();
        vm.NextPageCommand.Execute().Subscribe();
        getFilings.ClearReceivedCalls();

        vm.ShowAll = vm.ShowAll;

        getFilings.Received(1).HandleAsync(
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

    [Fact]
    public void IsEmpty_LoadReturnsNoRows_NotifiesTrueWhenLoadingEnds()
    {
        var vm = CreateVm(getFilings: MockGetFilings());
        var notified = new List<bool>();
        using var subscription = vm.WhenAnyValue(x => x.IsEmpty).Subscribe(notified.Add);

        using var _ = vm.Activator.Activate();

        notified.Should().EndWith(true);
    }

    [Fact]
    public void HasNextPage_LoadReturnsMorePages_NotifiesTrueWhenLoadingEnds()
    {
        var vm = CreateVm(getFilings: MockGetFilings(new FilingsPageResult([MakeDto()], 40, 2)));
        var notified = new List<bool>();
        using var subscription = vm.WhenAnyValue(x => x.HasNextPage).Subscribe(notified.Add);

        using var _ = vm.Activator.Activate();

        notified.Should().EndWith(true);
    }

    [Fact]
    public void NextPageCommand_AfterLoadWithMorePages_CanExecute()
    {
        var vm = CreateVm(getFilings: MockGetFilings(new FilingsPageResult([MakeDto()], 40, 2)));
        var canExecute = new List<bool>();
        using var subscription = vm.NextPageCommand.CanExecute.Subscribe(canExecute.Add);

        using var _ = vm.Activator.Activate();

        canExecute.Should().EndWith(true);
    }
}
