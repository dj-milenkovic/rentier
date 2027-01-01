using ReactiveUI.Primitives.Concurrency;
using ReactiveUI.Primitives;
using FluentAssertions;
using NSubstitute;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Desktop.Services;
using Rentier.Desktop.ViewModels;
using Rentier.Domain.Enums;
using Xunit;

namespace Rentier.UnitTests;

public class FilingsViewModelBulkDeleteTests
{
    private static FilingRowDto MakeDto(Guid? id = null) =>
        new(id ?? Guid.NewGuid(), FilingStatus.Init, IncomeType.Dividend, "ACME Corp",
            new DateOnly(2024, 4, 30), 100m, null);

    private static IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>> MockGetFilings(
        params FilingRowDto[] rows)
    {
        var mock = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        mock.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<FilingsPageResult, Error>.Success(
                new FilingsPageResult(rows, rows.Length, 1)));
        return mock;
    }

    private static ICommandHandler<BulkDeleteFilingsCommand, Result<VoidResult, Error>> MockBulkDelete(
        bool success = true)
    {
        var mock = Substitute.For<ICommandHandler<BulkDeleteFilingsCommand, Result<VoidResult, Error>>>();
        mock.HandleAsync(Arg.Any<BulkDeleteFilingsCommand>(), Arg.Any<CancellationToken>())
            .Returns(success
                ? Result<VoidResult, Error>.Success(VoidResult.Value)
                : Result<VoidResult, Error>.Failure(new Error("FILING_BULK_DELETE_FAILED", "error")));
        return mock;
    }

    private static FilingsViewModel CreateVm(
        IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>? getFilings = null,
        ICommandHandler<BulkDeleteFilingsCommand, Result<VoidResult, Error>>? bulkDelete = null,
        IConfirmationService? confirmation = null)
    {
        return new FilingsViewModel(
            new FilingsHandlers(
                getFilings ?? MockGetFilings(),
                Substitute.For<ICommandHandler<UpdateFilingStatusCommand, Result<VoidResult, Error>>>(),
                Substitute.For<ICommandHandler<UpdatePaymentReferenceCommand, Result<VoidResult, Error>>>(),
                Substitute.For<ICommandHandler<DeleteFilingCommand, Result<VoidResult, Error>>>(),
                Substitute.For<ICommandHandler<ExportFilingCommand, Result<ExportFilingResult, Error>>>(),
                bulkDelete ?? MockBulkDelete(),
                Substitute.For<ICommandHandler<UpdateFilingPaymentNotesCommand, Result<VoidResult, Error>>>()),
            confirmation ?? DesktopTestDoubles.Confirmation(),
            DesktopTestDoubles.FileSave(),
            Substitute.For<INavigationService>(),
            ImmediateSequencer.Instance);
    }

    [Fact]
    public async Task SelectedCount_WhenNoRowsSelected_IsZero()
    {
        var dto = MakeDto();
        var vm = CreateVm(getFilings: MockGetFilings(dto));
        using var _ = await vm.ActivateAsync();

        vm.SelectedCount.Should().Be(0);
    }

    [Fact]
    public async Task SelectedCount_WhenRowIsSelected_UpdatesReactively()
    {
        var dto = MakeDto();
        var vm = CreateVm(getFilings: MockGetFilings(dto));
        using var _ = await vm.ActivateAsync();

        vm.Rows[0].IsSelected = true;

        vm.SelectedCount.Should().Be(1);
    }

    [Fact]
    public async Task HasSelection_IsFalseWhenNoRowsSelected()
    {
        var dto = MakeDto();
        var vm = CreateVm(getFilings: MockGetFilings(dto));
        using var _ = await vm.ActivateAsync();

        vm.HasSelection.Should().BeFalse();
    }

    [Fact]
    public async Task HasSelection_IsTrueWhenARowIsSelected()
    {
        var dto = MakeDto();
        var vm = CreateVm(getFilings: MockGetFilings(dto));
        using var _ = await vm.ActivateAsync();

        vm.Rows[0].IsSelected = true;

        vm.HasSelection.Should().BeTrue();
    }

    [Fact]
    public async Task DeleteSelectedLabel_ReflectsSelectedCount()
    {
        var dto1 = MakeDto();
        var dto2 = MakeDto();
        var vm = CreateVm(getFilings: MockGetFilings(dto1, dto2));
        using var _ = await vm.ActivateAsync();

        vm.Rows[0].IsSelected = true;
        vm.Rows[1].IsSelected = true;

        vm.DeleteSelectedLabel.Should().Contain("2");
    }

    [Fact]
    public async Task SelectAllCommand_SetsAllRowsSelected()
    {
        var vm = CreateVm(getFilings: MockGetFilings(MakeDto(), MakeDto(), MakeDto()));
        using var _ = await vm.ActivateAsync();

        await vm.SelectAllCommand.RunAsync();

        vm.Rows.Should().OnlyContain(r => r.IsSelected);
        vm.SelectedCount.Should().Be(3);
    }

    [Fact]
    public async Task ClearSelectionCommand_ClearsAllSelections()
    {
        var vm = CreateVm(getFilings: MockGetFilings(MakeDto(), MakeDto()));
        using var _ = await vm.ActivateAsync();

        vm.Rows[0].IsSelected = true;
        vm.Rows[1].IsSelected = true;
        await vm.ClearSelectionCommand.RunAsync();

        vm.Rows.Should().OnlyContain(r => !r.IsSelected);
        vm.SelectedCount.Should().Be(0);
    }

    [Fact]
    public async Task BulkDeleteCommand_WhenCancelled_DoesNotCallHandler()
    {
        var bulkDelete = MockBulkDelete();
        var vm = CreateVm(
            getFilings: MockGetFilings(MakeDto()),
            bulkDelete: bulkDelete,
            confirmation: DesktopTestDoubles.Confirmation(false));
        using var _ = await vm.ActivateAsync();

        vm.Rows[0].IsSelected = true;
        await vm.BulkDeleteCommand.RunAsync();

        await bulkDelete.DidNotReceive()
            .HandleAsync(Arg.Any<BulkDeleteFilingsCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BulkDeleteCommand_WhenConfirmed_DispatchesCommandWithCorrectIds()
    {
        var id1 = Guid.NewGuid();
        var id2 = Guid.NewGuid();
        var bulkDelete = MockBulkDelete();
        var vm = CreateVm(
            getFilings: MockGetFilings(MakeDto(id1), MakeDto(id2)),
            bulkDelete: bulkDelete,
            confirmation: DesktopTestDoubles.Confirmation(true));
        using var _ = await vm.ActivateAsync();

        vm.Rows[0].IsSelected = true;
        vm.Rows[1].IsSelected = true;
        await vm.BulkDeleteCommand.RunAsync();

        await bulkDelete.Received(1).HandleAsync(
            Arg.Is<BulkDeleteFilingsCommand>(c =>
                c!.FilingIds.Count == 2 &&
                c.FilingIds.Contains(id1) &&
                c.FilingIds.Contains(id2)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BulkDeleteCommand_OnSuccess_ReloadsAndClearsSelection()
    {
        var getFilings = MockGetFilings(MakeDto());
        var vm = CreateVm(
            getFilings: getFilings,
            bulkDelete: MockBulkDelete(success: true),
            confirmation: DesktopTestDoubles.Confirmation(true));
        using var _ = await vm.ActivateAsync();

        vm.Rows[0].IsSelected = true;
        await vm.BulkDeleteCommand.RunAsync();

        vm.SelectedCount.Should().Be(0);
    }

    [Fact]
    public async Task BulkDeleteCommand_OnFailure_SetsErrorMessage()
    {
        var vm = CreateVm(
            getFilings: MockGetFilings(MakeDto()),
            bulkDelete: MockBulkDelete(success: false),
            confirmation: DesktopTestDoubles.Confirmation(true));
        using var _ = await vm.ActivateAsync();

        vm.Rows[0].IsSelected = true;
        await vm.BulkDeleteCommand.RunAsync();

        vm.ErrorMessage.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task IsAllSelected_WhenNoRowsSelected_ReturnsFalse()
    {
        var vm = CreateVm(getFilings: MockGetFilings(MakeDto(), MakeDto(), MakeDto(), MakeDto(), MakeDto()));
        using var _ = await vm.ActivateAsync();

        vm.IsAllSelected.Should().BeFalse();
    }

    [Fact]
    public async Task IsAllSelected_WhenAllRowsSelected_ReturnsTrue()
    {
        var vm = CreateVm(getFilings: MockGetFilings(MakeDto(), MakeDto(), MakeDto(), MakeDto(), MakeDto()));
        using var _ = await vm.ActivateAsync();

        foreach (var row in vm.Rows) row.IsSelected = true;

        vm.IsAllSelected.Should().BeTrue();
    }

    [Fact]
    public async Task IsAllSelected_WhenSomeRowsSelected_ReturnsNull()
    {
        var vm = CreateVm(getFilings: MockGetFilings(MakeDto(), MakeDto(), MakeDto(), MakeDto(), MakeDto()));
        using var _ = await vm.ActivateAsync();

        vm.Rows[0].IsSelected = true;
        vm.Rows[1].IsSelected = true;

        vm.IsAllSelected.Should().BeNull();
    }

    [Fact]
    public async Task IsAllSelected_SetTrue_SelectsAllRows()
    {
        var vm = CreateVm(getFilings: MockGetFilings(MakeDto(), MakeDto(), MakeDto(), MakeDto(), MakeDto()));
        using var _ = await vm.ActivateAsync();

        vm.IsAllSelected = true;

        vm.SelectedCount.Should().Be(5);
        vm.IsAllSelected.Should().BeTrue();
    }

    [Fact]
    public async Task IsAllSelected_SetTrue_FromIndeterminate_SelectsAllRows()
    {
        var vm = CreateVm(getFilings: MockGetFilings(MakeDto(), MakeDto(), MakeDto(), MakeDto(), MakeDto()));
        using var _ = await vm.ActivateAsync();

        vm.Rows[0].IsSelected = true;
        vm.Rows[1].IsSelected = true;

        vm.IsAllSelected = true;

        vm.SelectedCount.Should().Be(5);
        vm.IsAllSelected.Should().BeTrue();
    }

    [Fact]
    public async Task IsAllSelected_SetFalse_DeselectsAllRows()
    {
        var vm = CreateVm(getFilings: MockGetFilings(MakeDto(), MakeDto(), MakeDto(), MakeDto(), MakeDto()));
        using var _ = await vm.ActivateAsync();

        foreach (var row in vm.Rows) row.IsSelected = true;

        vm.IsAllSelected = false;

        vm.SelectedCount.Should().Be(0);
        vm.IsAllSelected.Should().BeFalse();
    }

    [Fact]
    public async Task IsAllSelected_UpdatesWhenRowSelectionChanges()
    {
        var vm = CreateVm(getFilings: MockGetFilings(MakeDto(), MakeDto(), MakeDto(), MakeDto(), MakeDto()));
        using var _ = await vm.ActivateAsync();

        vm.IsAllSelected.Should().BeFalse();

        vm.Rows[0].IsSelected = true;
        vm.Rows[1].IsSelected = true;
        vm.IsAllSelected.Should().BeNull();

        vm.Rows[2].IsSelected = true;
        vm.Rows[3].IsSelected = true;
        vm.Rows[4].IsSelected = true;
        vm.IsAllSelected.Should().BeTrue();

        foreach (var row in vm.Rows) row.IsSelected = false;
        vm.IsAllSelected.Should().BeFalse();
    }

    [Fact]
    public async Task IsAllSelected_WhenNoRows_ReturnsFalse()
    {
        var vm = CreateVm(getFilings: MockGetFilings());
        using var _ = await vm.ActivateAsync();

        var ex = Record.Exception(() => vm.IsAllSelected);
        ex.Should().BeNull();
        vm.IsAllSelected.Should().BeFalse();
    }

    [Fact]
    public async Task IsAllSelected_RecalculatesAfterRowsReloaded()
    {
        var getFilings = MockGetFilings(MakeDto(), MakeDto(), MakeDto());
        var vm = CreateVm(getFilings: getFilings);
        using var _ = await vm.ActivateAsync();

        foreach (var row in vm.Rows) row.IsSelected = true;
        vm.IsAllSelected.Should().BeTrue();

        getFilings.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<FilingsPageResult, Error>.Success(
                new FilingsPageResult(
                    new[] { MakeDto(), MakeDto(), MakeDto() },
                    3, 1)));
        await vm.LoadPageCommand.RunAsync();

        vm.SelectedCount.Should().Be(0);
        vm.IsAllSelected.Should().BeFalse();
    }

    [Fact]
    public async Task BulkDeleteCommand_RowsReplacedWhileDeleting_StepsBackFromEmptiedPage()
    {
        FilingsViewModel vm = null!;
        var getFilings = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        getFilings.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<FilingsPageResult, Error>.Success(
                new FilingsPageResult([MakeDto(), MakeDto()], 32, 2)));
        var bulkDelete = Substitute.For<ICommandHandler<BulkDeleteFilingsCommand, Result<VoidResult, Error>>>();
        bulkDelete.HandleAsync(Arg.Any<BulkDeleteFilingsCommand>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                getFilings.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
                    .Returns(Result<FilingsPageResult, Error>.Success(
                        new FilingsPageResult([MakeDto(), MakeDto(), MakeDto()], 33, 2)));
                vm.LoadPageCommand.Execute().Subscribe();
                return Result<VoidResult, Error>.Success(VoidResult.Value);
            });
        vm = CreateVm(getFilings: getFilings, bulkDelete: bulkDelete,
            confirmation: DesktopTestDoubles.Confirmation(true));
        using var _ = await vm.ActivateAsync();
        await vm.NextPageCommand.RunAsync();
        await vm.SelectAllCommand.RunAsync();

        await vm.BulkDeleteCommand.RunAsync();

        vm.CurrentPage.Should().Be(1);
    }

    [Fact]
    public async Task BulkDeleteCommand_RunsHandlerOffUiThread()
    {
        var probe = new UiThreadProbe();
        var bulkDelete = MockBulkDelete();
        bulkDelete.HandleAsync(Arg.Any<BulkDeleteFilingsCommand>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                probe.Capture();
                return Result<VoidResult, Error>.Success(VoidResult.Value);
            });
        var vm = CreateVm(
            getFilings: MockGetFilings(MakeDto()),
            bulkDelete: bulkDelete,
            confirmation: DesktopTestDoubles.Confirmation(true));
        using var activation = await vm.ActivateAsync();
        vm.Rows[0].IsSelected = true;

        probe.StartUnderMarker(() => vm.BulkDeleteCommand.Execute().Subscribe());

        await probe.AssertHandlerRanOffMarkerAsync();
        await vm.BulkDeleteCommand.SettleAsync();
    }
}
