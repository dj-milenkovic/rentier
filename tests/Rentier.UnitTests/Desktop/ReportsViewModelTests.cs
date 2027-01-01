using System.Globalization;
using ReactiveUI.Primitives.Concurrency;
using ReactiveUI.Primitives;
using FluentAssertions;
using NSubstitute;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Desktop.Resources;
using Rentier.Desktop.Services;
using Rentier.Desktop.ViewModels;
using Rentier.Domain.Enums;
using Rentier.Tests.Common.Globalization;
using ReactiveUI;
using Xunit;

namespace Rentier.UnitTests;

public class ReportsViewModelTests
{
    /// <summary>The filter the page sends after <paramref name="text"/> is committed in <paramref name="box"/>.</summary>
    private static async Task<ReportColumnFilter?> FilterSent(Func<ReportsViewModel, TextFilterFlyoutViewModel> box, string text)
    {
        GetReportsQuery? captured = null;
        var getReports = Substitute.For<IQueryHandler<GetReportsQuery, Result<ReportsPageResult, Error>>>();
        getReports.HandleAsync(Arg.Do<GetReportsQuery>(q => captured = q), Arg.Any<CancellationToken>())
            .Returns(Result<ReportsPageResult, Error>.Success(new ReportsPageResult([], 0, 1)));
        var vm = CreateVm(getReports: getReports);
        using var _ = await vm.ActivateAsync();

        box(vm).WorkingText = text;
        await box(vm).ApplyCommand.RunAsync();
        await vm.LoadPageCommand.SettleAsync();

        return captured!.Filter;
    }

    [Fact]
    public async Task SortDescending_ChangedWhilePageIsLoading_ReloadsInNewOrder()
    {
        var queries = new List<GetReportsQuery>();
        var gate = new TaskCompletionSource<Result<ReportsPageResult, Error>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var getReports = Substitute.For<IQueryHandler<GetReportsQuery, Result<ReportsPageResult, Error>>>();
        getReports.HandleAsync(Arg.Do<GetReportsQuery>(queries.Add), Arg.Any<CancellationToken>())
            .Returns(_ => gate.Task);
        var vm = CreateVm(getReports: getReports);
        using var _ = vm.Activator.Activate();
        var initialOrder = vm.SortDescending;

        vm.SortDescending = !initialOrder;
        gate.SetResult(Result<ReportsPageResult, Error>.Success(new ReportsPageResult([], 0, 1)));
        await vm.LoadPageCommand.SettleAsync();

        queries.Should().HaveCount(2);
        queries[^1].SortDescending.Should().Be(!initialOrder);
    }

    private static IQueryHandler<GetReportsQuery, Result<ReportsPageResult, Error>> MakeGetReports(
        IReadOnlyList<ReportRowDto>? rows = null)
    {
        var h = Substitute.For<IQueryHandler<GetReportsQuery, Result<ReportsPageResult, Error>>>();
        var rowList = rows ?? Array.Empty<ReportRowDto>();
        var page = new ReportsPageResult(rowList, rowList.Count, rowList.Count > 0 ? 1 : 1);
        h.HandleAsync(Arg.Any<GetReportsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<ReportsPageResult, Error>.Success(page));
        return h;
    }

    private static ICommandHandler<ImportReportCommand, Result<Guid, Error>> MakeImportHandler(
        bool success = true)
    {
        var h = Substitute.For<ICommandHandler<ImportReportCommand, Result<Guid, Error>>>();
        h.HandleAsync(Arg.Any<ImportReportCommand>(), Arg.Any<CancellationToken>())
            .Returns(success
                ? Result<Guid, Error>.Success(Guid.NewGuid())
                : Result<Guid, Error>.Failure(new Error("REPORT_IMPORT_FAILED", "Import error")));
        return h;
    }

    private static ICommandHandler<DeleteReportCommand, Result<VoidResult, Error>> MakeDeleteHandler(
        bool success = true)
    {
        var h = Substitute.For<ICommandHandler<DeleteReportCommand, Result<VoidResult, Error>>>();
        h.HandleAsync(Arg.Any<DeleteReportCommand>(), Arg.Any<CancellationToken>())
            .Returns(success
                ? Result<VoidResult, Error>.Success(VoidResult.Value)
                : Result<VoidResult, Error>.Failure(new Error("REPORT_DELETE_FAILED", "Delete error")));
        return h;
    }

    private static ICommandHandler<BulkDeleteReportsCommand, Result<VoidResult, Error>> MockBulkDeleteReports() =>
        Substitute.For<ICommandHandler<BulkDeleteReportsCommand, Result<VoidResult, Error>>>();

    private static ReportRowDto MakeDto(string name = "report.csv") =>
        new(Guid.NewGuid(), name, new DateOnly(2024, 3, 1), null, "My Importer",
            ReportStatus.Processed, 3,
            $"My Importer \u2013 2024-03-01", null);

    private static ReportsViewModel CreateVm(
        IQueryHandler<GetReportsQuery, Result<ReportsPageResult, Error>>? getReports = null,
        ICommandHandler<ImportReportCommand, Result<Guid, Error>>? importHandler = null,
        ICommandHandler<DeleteReportCommand, Result<VoidResult, Error>>? deleteHandler = null,
        IConfirmationService? confirmation = null,
        IReportImportDialogService? importDialog = null,
        INavigationService? navigation = null,
        ICommandHandler<BulkDeleteReportsCommand, Result<VoidResult, Error>>? bulkDelete = null,
        ILocalizationService? localization = null,
        IQueryHandler<GetReportAttachmentQuery, Result<ReportAttachmentDto, Error>>? getAttachment = null,
        IFileSaveService? fileSave = null)
    {
        return new ReportsViewModel(
            new ReportsHandlers(
                getReports ?? MakeGetReports(),
                importHandler ?? MakeImportHandler(),
                deleteHandler ?? MakeDeleteHandler(),
                bulkDelete ?? MockBulkDeleteReports(),
                getAttachment ?? Substitute.For<IQueryHandler<GetReportAttachmentQuery, Result<ReportAttachmentDto, Error>>>()),
            confirmation ?? DesktopTestDoubles.Confirmation(),
            importDialog ?? DesktopTestDoubles.ImportDialog(),
            fileSave ?? DesktopTestDoubles.FileSave(),
            navigation ?? Substitute.For<INavigationService>(),
            ImmediateSequencer.Instance,
            localization);
    }

    private static LocalizationService Serbian()
    {
        var loc = new LocalizationService();
        loc.SetCulture("sr-Latn");
        return loc;
    }

    [Fact]
    public async Task OnActivation_TriggersLoadPageCommand()
    {
        var getReports = MakeGetReports();
        var vm = CreateVm(getReports: getReports);

        using var _activation = await vm.ActivateAsync();

        await getReports.Received(1).HandleAsync(
            Arg.Any<GetReportsQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LoadReports_WhenQuerySucceeds_PopulatesRowsAndClearsError()
    {
        var dto = MakeDto();
        var vm = CreateVm(getReports: MakeGetReports([dto]));

        using var _activation = await vm.ActivateAsync();

        vm.Rows.Should().HaveCount(1);
        vm.Rows[0].ReportName.Should().Be(dto.ReportName);
        vm.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task LoadReports_WhenQueryFails_SetsErrorMessageAndLeavesRowsEmpty()
    {
        var failingHandler = Substitute.For<IQueryHandler<GetReportsQuery, Result<ReportsPageResult, Error>>>();
        failingHandler.HandleAsync(Arg.Any<GetReportsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<ReportsPageResult, Error>.Failure(
                new Error("REPORT_QUERY_FAILED", "DB error")));

        var vm = CreateVm(getReports: failingHandler);

        using var _activation = await vm.ActivateAsync();

        vm.ErrorMessage.Should().Be("DB error");
        vm.Rows.Should().BeEmpty();
    }

    [Fact]
    public async Task IsEmpty_WhenRowsEmpty_IsTrue()
    {
        var vm = CreateVm(getReports: MakeGetReports([]));

        using var _activation = await vm.ActivateAsync();

        vm.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task ImportCommand_WhenDialogCancelled_DoesNotCallImportHandler()
    {
        var importHandler = MakeImportHandler();
        var vm = CreateVm(
            importHandler: importHandler,
            importDialog: DesktopTestDoubles.ImportDialog());

        await vm.ImportCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        await importHandler.DidNotReceive().HandleAsync(
            Arg.Any<ImportReportCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ImportCommand_WhenHandlerSucceeds_ReloadsList()
    {
        var importerId = Guid.NewGuid();
        var getReports = MakeGetReports([MakeDto()]);
        var vm = CreateVm(
            getReports: getReports,
            importHandler: MakeImportHandler(success: true),
            importDialog: DesktopTestDoubles.ImportDialog(
                new ReportImportSelection(importerId, "test.csv", [1, 2, 3])));

        await vm.ImportCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        await getReports.Received().HandleAsync(
            Arg.Any<GetReportsQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ImportCommand_WhenHandlerFails_SetsErrorMessage()
    {
        var importerId = Guid.NewGuid();
        var vm = CreateVm(
            importHandler: MakeImportHandler(success: false),
            importDialog: DesktopTestDoubles.ImportDialog(
                new ReportImportSelection(importerId, "bad.csv", [1, 2, 3])));

        await vm.ImportCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.ErrorMessage.Should().Be("Import error");
    }

    [Fact]
    public async Task ImportCommand_WhenHandlerFails_ShowsErrorBeforeLoadingEnds()
    {
        var vm = CreateVm(
            importHandler: MakeImportHandler(success: false),
            importDialog: DesktopTestDoubles.ImportDialog(
                new ReportImportSelection(Guid.NewGuid(), "bad.csv", [1, 2, 3])));
        var errorWhenLoadingEnded = "not observed";
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ReportsViewModel.IsLoading) && !vm.IsLoading)
                errorWhenLoadingEnded = vm.ErrorMessage;
        };

        await vm.ImportCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        errorWhenLoadingEnded.Should().Be("Import error");
    }

    private static async Task<string?> ImportDuplicate(string fileName, ILocalizationService? localization = null)
    {
        var importHandler = Substitute.For<ICommandHandler<ImportReportCommand, Result<Guid, Error>>>();
        importHandler.HandleAsync(Arg.Any<ImportReportCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<Guid, Error>.Failure(
                new Error(ErrorCodes.REPORT_IMPORT_DUPLICATE, "Handler message")));
        var vm = CreateVm(
            importHandler: importHandler,
            importDialog: DesktopTestDoubles.ImportDialog(
                new ReportImportSelection(Guid.NewGuid(), fileName, [1, 2, 3])),
            localization: localization);

        await vm.ImportCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        return vm.ErrorMessage;
    }

    [Fact]
    public async Task ImportCommand_DuplicateReport_ShowsLocalizedMessageWithFileName()
    {
        var message = await ImportDuplicate("statement.csv");

        message.Should().Be(
            "A report named \u201Cstatement.csv\u201D already exists for this importer. "
            + "If this is a different statement, rename the file and import it again.");
    }

    [Fact]
    public async Task ImportCommand_DuplicateReportInSerbian_ShowsSerbianMessageWithFileName()
    {
        var message = await ImportDuplicate("statement.csv", Serbian());

        message.Should().Be(
            "Izve\u0161taj sa nazivom \u201Estatement.csv\u201C ve\u0107 postoji za ovog uvoznika. "
            + "Ako je ovo drugi izve\u0161taj, preimenujte datoteku i ponovo je uvezite.");
    }

    [Fact]
    public async Task DeleteCommand_WhenUserCancels_DoesNotCallDeleteHandler()
    {
        var deleteHandler = MakeDeleteHandler();
        var vm = CreateVm(
            deleteHandler: deleteHandler,
            confirmation: DesktopTestDoubles.Confirmation(false));

        await vm.DeleteCommand.Execute(Guid.NewGuid()).FirstAsync(TestContext.Current.CancellationToken);

        await deleteHandler.DidNotReceive().HandleAsync(
            Arg.Any<DeleteReportCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteCommand_WhenUserConfirms_CallsDeleteHandlerAndReloads()
    {
        var reportId = Guid.NewGuid();
        var deleteHandler = MakeDeleteHandler(success: true);
        var getReports = MakeGetReports();
        var vm = CreateVm(
            deleteHandler: deleteHandler,
            getReports: getReports,
            confirmation: DesktopTestDoubles.Confirmation(true));

        await vm.DeleteCommand.Execute(reportId).FirstAsync(TestContext.Current.CancellationToken);

        await deleteHandler.Received(1).HandleAsync(
            Arg.Is<DeleteReportCommand>(c => c!.ReportId == reportId),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteCommand_WhenHandlerFails_SetsErrorMessage()
    {
        var vm = CreateVm(
            deleteHandler: MakeDeleteHandler(success: false),
            confirmation: DesktopTestDoubles.Confirmation(true));

        await vm.DeleteCommand.Execute(Guid.NewGuid()).FirstAsync(TestContext.Current.CancellationToken);

        vm.ErrorMessage.Should().Be("Delete error");
    }

    [Fact]
    public async Task ViewFilingsCommand_Executed_NavigatesToFilingsOfThatReport()
    {
        var reportId = Guid.NewGuid();
        var navigation = Substitute.For<INavigationService>();
        var vm = CreateVm(navigation: navigation);

        await vm.ViewFilingsCommand.Execute(reportId).FirstAsync(TestContext.Current.CancellationToken);

        navigation.Received(1).NavigateToFilings(reportId);
    }

    [Fact]
    public async Task ImportCommand_WithSelection_SendsSelectedImporterFileAndContent()
    {
        var importerId = Guid.NewGuid();
        byte[] content = [1, 2, 3];
        var importHandler = MakeImportHandler(success: true);
        var vm = CreateVm(
            importHandler: importHandler,
            importDialog: DesktopTestDoubles.ImportDialog(
                new ReportImportSelection(importerId, "test.csv", content)));

        await vm.ImportCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        await importHandler.Received(1).HandleAsync(
            Arg.Is<ImportReportCommand>(c =>
                c!.ImporterId == importerId && c.FileName == "test.csv" && c.CsvContent == content),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteCommand_Executed_AsksConfirmationWithLocalizedReportDeleteTexts()
    {
        var confirmation = DesktopTestDoubles.Confirmation();
        var vm = CreateVm(confirmation: confirmation);

        await vm.DeleteCommand.Execute(Guid.NewGuid()).FirstAsync(TestContext.Current.CancellationToken);

        await confirmation.Received(1).ConfirmAsync(new ConfirmationRequest(
            Strings.Reports_Delete_Confirmation_Title,
            Strings.Reports_Delete_Confirmation_Message,
            Strings.Reports_Delete_Confirm_Button,
            Strings.Reports_Delete_Cancel_Button));
    }

    [Fact]
    public void ReportsViewModel_Constructor_DoesNotRequireSyncHandler()
    {
        var vm = CreateVm();

        vm.IsLoading.Should().BeFalse();
        vm.ErrorMessage.Should().BeNull();
    }

    private static IQueryHandler<GetReportsQuery, Result<ReportsPageResult, Error>> MakePagedGetReports(
        int totalCount, int totalPages, IReadOnlyList<ReportRowDto>? rows = null)
    {
        var h = Substitute.For<IQueryHandler<GetReportsQuery, Result<ReportsPageResult, Error>>>();
        var rowList = rows ?? Array.Empty<ReportRowDto>();
        var page = new ReportsPageResult(rowList, totalCount, totalPages);
        h.HandleAsync(Arg.Any<GetReportsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<ReportsPageResult, Error>.Success(page));
        return h;
    }

    [Fact]
    public async Task Pagination_InitialState_CurrentPage1HasPreviousPageFalse()
    {
        var vm = CreateVm(getReports: MakePagedGetReports(75, 3, [MakeDto()]));
        using var _activation = await vm.ActivateAsync();

        vm.CurrentPage.Should().Be(1);
        vm.TotalPages.Should().Be(3);
        vm.HasPreviousPage.Should().BeFalse();
        vm.HasNextPage.Should().BeTrue();
    }

    [Fact]
    public async Task Pagination_PageIndicator_FormatsCorrectly()
    {
        var vm = CreateVm(getReports: MakePagedGetReports(75, 3, [MakeDto()]));
        using var _activation = await vm.ActivateAsync();

        vm.PageIndicator.Should().Be("Page 1 of 3");
    }

    [Fact]
    public async Task Pagination_PageIndicatorInSerbian_UsesTranslatedFormat()
    {
        var vm = CreateVm(getReports: MakePagedGetReports(75, 3, [MakeDto()]), localization: Serbian());
        using var _activation = await vm.ActivateAsync();

        vm.PageIndicator.Should().Be("Strana 1 od 3");
    }

    [Fact]
    public void StatusFilterLabels_InSerbian_AreTranslated()
    {
        var vm = CreateVm(localization: Serbian());

        vm.StatusFilter.WorkingItems.Select(i => i.Label)
            .Should().Contain(SrLatnStrings.All["ReportStatus_PartialError"]);
    }

    [Fact]
    public async Task Pagination_NextPageCommand_IncrementsPageAndReloads()
    {
        var getReports = MakePagedGetReports(75, 3, [MakeDto()]);
        var vm = CreateVm(getReports: getReports);
        using var _activation = await vm.ActivateAsync();

        await vm.NextPageCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.CurrentPage.Should().Be(2);
        // LoadPage: 1 activation + 1 next
        var __ = getReports.Received(2).HandleAsync(Arg.Any<GetReportsQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Pagination_WhenAdditionalPagesExist_NextPageCommandCanExecute()
    {
        var vm = CreateVm(getReports: MakePagedGetReports(75, 3, [MakeDto()]));
        using var _activation = await vm.ActivateAsync();

        bool? canExecute = null;
        using var subscription = vm.NextPageCommand.CanExecute.Subscribe(value => canExecute = value);

        canExecute.Should().BeTrue();
    }

    [Fact]
    public async Task Pagination_PreviousPageCommand_DecrementsPageAndReloads()
    {
        var getReports = MakePagedGetReports(75, 3, [MakeDto()]);
        var vm = CreateVm(getReports: getReports);
        using var _activation = await vm.ActivateAsync();

        await vm.NextPageCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);
        vm.CurrentPage.Should().Be(2);

        await vm.PreviousPageCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm.CurrentPage.Should().Be(1);
    }

    [Fact]
    public async Task Pagination_WhenOnSecondPage_PreviousPageCommandCanExecute()
    {
        var vm = CreateVm(getReports: MakePagedGetReports(75, 3, [MakeDto()]));
        using var _activation = await vm.ActivateAsync();

        bool? canExecute = null;
        using var subscription = vm.PreviousPageCommand.CanExecute.Subscribe(value => canExecute = value);

        await vm.NextPageCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        canExecute.Should().BeTrue();
    }

    [Fact]
    public async Task Pagination_OnLastPage_HasNextPageIsFalse()
    {
        var vm = CreateVm(getReports: MakePagedGetReports(5, 1, [MakeDto()]));
        using var _activation = await vm.ActivateAsync();

        vm.HasNextPage.Should().BeFalse();
        vm.HasPreviousPage.Should().BeFalse();
    }

    [Fact]
    public async Task Pagination_OnFirstPage_PreviousPageCommandDisabled()
    {
        var vm = CreateVm(getReports: MakePagedGetReports(75, 3, [MakeDto()]));
        using var _activation = await vm.ActivateAsync();

        vm.HasPreviousPage.Should().BeFalse();
    }

    [Fact]
    public async Task Pagination_DeleteLastItemOnNonFirstPage_DecrementsPage()
    {
        var deleteHandler = MakeDeleteHandler(success: true);

        var pageFor2 = new ReportsPageResult([MakeDto()], 31, 2);
        var getReports = Substitute.For<IQueryHandler<GetReportsQuery, Result<ReportsPageResult, Error>>>();
        getReports.HandleAsync(Arg.Any<GetReportsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<ReportsPageResult, Error>.Success(pageFor2));

        var vm = CreateVm(
            getReports: getReports,
            deleteHandler: deleteHandler,
            confirmation: DesktopTestDoubles.Confirmation(true));
        using var _activation = await vm.ActivateAsync();

        await vm.NextPageCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);
        vm.CurrentPage.Should().Be(2);

        var emptyPage = new ReportsPageResult([], 0, 1);
        getReports.HandleAsync(Arg.Any<GetReportsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<ReportsPageResult, Error>.Success(emptyPage));

        await vm.DeleteCommand.Execute(Guid.NewGuid()).FirstAsync(TestContext.Current.CancellationToken);

        vm.TotalPages.Should().Be(1);
    }

    [Fact]
    public async Task Pagination_BulkDeleteAllItemsOnNonFirstPage_DecrementsPage()
    {
        var dto = MakeDto();
        var pageFor2 = new ReportsPageResult([dto], 31, 2);
        var getReports = Substitute.For<IQueryHandler<GetReportsQuery, Result<ReportsPageResult, Error>>>();
        getReports.HandleAsync(Arg.Any<GetReportsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<ReportsPageResult, Error>.Success(pageFor2));

        var bulkDelete = Substitute.For<ICommandHandler<BulkDeleteReportsCommand, Result<VoidResult, Error>>>();
        bulkDelete.HandleAsync(Arg.Any<BulkDeleteReportsCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));

        var vm2 = CreateVm(
            getReports: getReports,
            confirmation: DesktopTestDoubles.Confirmation(true),
            bulkDelete: bulkDelete);

        using var activation = await vm2.ActivateAsync();

        await vm2.NextPageCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);
        vm2.CurrentPage.Should().Be(2);

        vm2.Rows.First().IsSelected = true;

        var emptyPage = new ReportsPageResult([], 0, 1);
        getReports.HandleAsync(Arg.Any<GetReportsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<ReportsPageResult, Error>.Success(emptyPage));

        await vm2.BulkDeleteCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        vm2.TotalPages.Should().Be(1);
    }

    [Fact]
    public async Task SortDescending_WhenChanged_ResetsPageTo1AndReloads()
    {
        var getReports = MakePagedGetReports(75, 3, [MakeDto()]);
        var vm = CreateVm(getReports: getReports);
        using var _activation = await vm.ActivateAsync();

        await vm.NextPageCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);
        vm.CurrentPage.Should().Be(2);

        vm.SortDescending = false;
        await vm.LoadPageCommand.SettleAsync();
        await vm.LoadPageCommand.SettleAsync();

        vm.CurrentPage.Should().Be(1);
        var __ = getReports.Received(3).HandleAsync(Arg.Any<GetReportsQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task IsEmpty_LoadReturnsNoRows_NotifiesTrueWhenLoadingEnds()
    {
        var vm = CreateVm(getReports: MakeGetReports());
        var notified = new List<bool>();
        using var subscription = vm.WhenAnyValue(x => x.IsEmpty).Subscribe(notified.Add);

        using var _ = await vm.ActivateAsync();

        notified.Should().EndWith(true);
    }

    [Fact]
    public async Task LoadPageCommand_Executed_InvokesHandlerOffTheCallerSynchronizationContext()
    {
        var probe = new UiThreadProbe();
        var getReports = Substitute.For<IQueryHandler<GetReportsQuery, Result<ReportsPageResult, Error>>>();
        getReports.HandleAsync(Arg.Any<GetReportsQuery>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                probe.Capture();
                return Task.FromResult(Result<ReportsPageResult, Error>.Success(new ReportsPageResult([], 0, 1)));
            });
        var vm = CreateVm(getReports: getReports);

        probe.StartUnderMarker(() => vm.LoadPageCommand.Execute().Subscribe());

        await probe.AssertHandlerRanOffMarkerAsync();
        await vm.LoadPageCommand.SettleAsync();
    }

    [Fact]
    public async Task ImportCommand_Executed_InvokesHandlerOffTheCallerSynchronizationContext()
    {
        var probe = new UiThreadProbe();
        var importHandler = Substitute.For<ICommandHandler<ImportReportCommand, Result<Guid, Error>>>();
        importHandler.HandleAsync(Arg.Any<ImportReportCommand>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                probe.Capture();
                return Task.FromResult(Result<Guid, Error>.Success(Guid.NewGuid()));
            });
        var vm = CreateVm(
            importHandler: importHandler,
            importDialog: DesktopTestDoubles.ImportDialog(
                new ReportImportSelection(Guid.NewGuid(), "test.csv", [1, 2, 3])));

        probe.StartUnderMarker(() => vm.ImportCommand.Execute().Subscribe());

        await probe.AssertHandlerRanOffMarkerAsync();
        await vm.ImportCommand.SettleAsync();
    }

    [Fact]
    public async Task DeleteCommand_Executed_InvokesHandlerOffTheCallerSynchronizationContext()
    {
        var probe = new UiThreadProbe();
        var deleteHandler = Substitute.For<ICommandHandler<DeleteReportCommand, Result<VoidResult, Error>>>();
        deleteHandler.HandleAsync(Arg.Any<DeleteReportCommand>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                probe.Capture();
                return Task.FromResult(Result<VoidResult, Error>.Success(VoidResult.Value));
            });
        var vm = CreateVm(deleteHandler: deleteHandler, confirmation: DesktopTestDoubles.Confirmation(true));

        probe.StartUnderMarker(() => vm.DeleteCommand.Execute(Guid.NewGuid()).Subscribe());

        await probe.AssertHandlerRanOffMarkerAsync();
        await vm.DeleteCommand.SettleAsync();
    }

    private static IQueryHandler<GetReportAttachmentQuery, Result<ReportAttachmentDto, Error>> MakeAttachmentHandler(
        Result<ReportAttachmentDto, Error> result)
    {
        var h = Substitute.For<IQueryHandler<GetReportAttachmentQuery, Result<ReportAttachmentDto, Error>>>();
        h.HandleAsync(Arg.Any<GetReportAttachmentQuery>(), Arg.Any<CancellationToken>()).Returns(result);
        return h;
    }

    private static Result<ReportAttachmentDto, Error> AttachmentOk(byte[]? content = null) =>
        Result<ReportAttachmentDto, Error>.Success(new ReportAttachmentDto("statement.csv", content ?? [1, 2, 3]));

    private static Result<ReportAttachmentDto, Error> AttachmentFailure(string code, string message = "handler message") =>
        Result<ReportAttachmentDto, Error>.Failure(new Error(code, message));

    [Fact]
    public async Task DownloadCommand_AttachmentFound_SavesContentNameAndCsvPattern()
    {
        var fileSave = DesktopTestDoubles.FileSave();
        var vm = CreateVm(getAttachment: MakeAttachmentHandler(AttachmentOk([9, 8, 7])), fileSave: fileSave);

        await vm.DownloadCommand.RunAsync(Guid.NewGuid());

        await fileSave.Received(1).SaveAsync(Arg.Is<FileSaveRequest>(r =>
            r.SuggestedFileName == "statement.csv" &&
            r.Content.SequenceEqual(new byte[] { 9, 8, 7 }) &&
            r.Patterns.SequenceEqual(new[] { "*.csv" })));
    }

    [Fact]
    public async Task DownloadCommand_UserCancelsSaveDialog_ShowsNoError()
    {
        var fileSave = Substitute.For<IFileSaveService>();
        fileSave.SaveAsync(Arg.Any<FileSaveRequest>()).Returns(false);
        var vm = CreateVm(getAttachment: MakeAttachmentHandler(AttachmentOk()), fileSave: fileSave);

        await vm.DownloadCommand.RunAsync(Guid.NewGuid());

        vm.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task DownloadCommand_ReportNotFound_ShowsLocalizedNotFoundError()
    {
        var fileSave = DesktopTestDoubles.FileSave();
        var vm = CreateVm(
            getAttachment: MakeAttachmentHandler(AttachmentFailure(ErrorCodes.REPORT_NOT_FOUND)), fileSave: fileSave);

        await vm.DownloadCommand.RunAsync(Guid.NewGuid());

        vm.ErrorMessage.Should().Be("Report not found.");
        await fileSave.DidNotReceive().SaveAsync(Arg.Any<FileSaveRequest>());
    }

    [Fact]
    public async Task DownloadCommand_NoAttachment_ShowsLocalizedNoAttachmentError()
    {
        var vm = CreateVm(getAttachment: MakeAttachmentHandler(AttachmentFailure(ErrorCodes.REPORT_ATTACHMENT_MISSING)));

        await vm.DownloadCommand.RunAsync(Guid.NewGuid());

        vm.ErrorMessage.Should().Be("This report has no CSV attachment.");
    }

    [Fact]
    public async Task DownloadCommand_NoAttachmentInSerbian_ShowsSerbianError()
    {
        var vm = CreateVm(
            getAttachment: MakeAttachmentHandler(AttachmentFailure(ErrorCodes.REPORT_ATTACHMENT_MISSING)),
            localization: Serbian());

        await vm.DownloadCommand.RunAsync(Guid.NewGuid());

        vm.ErrorMessage.Should().Be("Ovaj izveštaj nema CSV prilog.");
    }

    [Fact]
    public async Task DownloadCommand_SucceedsAfterAFailedDownload_ClearsThePreviousError()
    {
        var getAttachment = Substitute.For<IQueryHandler<GetReportAttachmentQuery, Result<ReportAttachmentDto, Error>>>();
        getAttachment.HandleAsync(Arg.Any<GetReportAttachmentQuery>(), Arg.Any<CancellationToken>())
            .Returns(AttachmentFailure(ErrorCodes.REPORT_ATTACHMENT_MISSING), AttachmentOk());
        var vm = CreateVm(getAttachment: getAttachment);
        await vm.DownloadCommand.RunAsync(Guid.NewGuid());

        await vm.DownloadCommand.RunAsync(Guid.NewGuid());

        vm.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task DownloadCommand_OtherFailure_ShowsHandlerMessage()
    {
        var vm = CreateVm(getAttachment: MakeAttachmentHandler(
            AttachmentFailure(ErrorCodes.REPORT_ATTACHMENT_QUERY_FAILED, "disk on fire")));

        await vm.DownloadCommand.RunAsync(Guid.NewGuid());

        vm.ErrorMessage.Should().Be("disk on fire");
    }

    [Fact]
    public async Task DownloadCommand_Executed_InvokesHandlerOffTheCallerSynchronizationContext()
    {
        var probe = new UiThreadProbe();
        var handler = Substitute.For<IQueryHandler<GetReportAttachmentQuery, Result<ReportAttachmentDto, Error>>>();
        handler.HandleAsync(Arg.Any<GetReportAttachmentQuery>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                probe.Capture();
                return Task.FromResult(AttachmentOk());
            });
        var vm = CreateVm(getAttachment: handler);

        probe.StartUnderMarker(() => vm.DownloadCommand.Execute(Guid.NewGuid()).Subscribe());

        await probe.AssertHandlerRanOffMarkerAsync();
        await vm.DownloadCommand.SettleAsync();
    }

    [Fact]
    public async Task ImportDateFilter_WholeDateInSerbianFormat_SearchesIsoDate()
    {
        using var _ = new CultureScope(DesktopTestDoubles.RegionFormat().CultureFor(RegionFormatPreference.Serbian));

        var filter = await FilterSent(vm => vm.ImportDateFilter, "01.03.2024.");

        filter!.ImportDateContains.Should().Be("2024-03-01");
    }

    [Fact]
    public async Task EmailDateFilter_WholeDateInSerbianFormat_SearchesIsoDate()
    {
        using var _ = new CultureScope(DesktopTestDoubles.RegionFormat().CultureFor(RegionFormatPreference.Serbian));

        var filter = await FilterSent(vm => vm.EmailDateFilter, "28.2.2024");

        filter!.EmailDateContains.Should().Be("2024-02-28");
    }

    [Fact]
    public async Task ImportDateFilter_RegionFormatChangedAfterApply_StillSearchesAppliedDate()
    {
        GetReportsQuery? captured = null;
        var getReports = Substitute.For<IQueryHandler<GetReportsQuery, Result<ReportsPageResult, Error>>>();
        getReports.HandleAsync(Arg.Do<GetReportsQuery>(q => captured = q), Arg.Any<CancellationToken>())
            .Returns(Result<ReportsPageResult, Error>.Success(new ReportsPageResult([], 0, 1)));
        var vm = CreateVm(getReports: getReports);
        using var _ = await vm.ActivateAsync();
        using (new CultureScope(DesktopTestDoubles.RegionCulture(RegionFormatPreference.Serbian)))
        {
            vm.ImportDateFilter.WorkingText = "01.03.2024.";
            await vm.ImportDateFilter.ApplyCommand.RunAsync();
            await vm.LoadPageCommand.SettleAsync();
        }

        using var english = new CultureScope(CultureInfo.GetCultureInfo("en-US"));
        await vm.LoadPageCommand.RunAsync();

        captured!.Filter!.ImportDateContains.Should().Be("2024-03-01");
    }

    [Fact]
    public async Task ImportDateFilter_PartOfIsoDate_SearchesTextAsTyped()
    {
        var filter = await FilterSent(vm => vm.ImportDateFilter, "2024-03");

        filter!.ImportDateContains.Should().Be("2024-03");
    }
}
