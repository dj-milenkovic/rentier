using ReactiveUI.Primitives.Concurrency;
using ReactiveUI.Primitives;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Handlers;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Application.Repositories;
using Rentier.Desktop.ViewModels;
using Rentier.Tests.Common.Fakes;
using Xunit;

namespace Rentier.UnitTests;

public class HolidaySettingsViewModelTests
{
    private static IQueryHandler<GetHolidayConfQuery, Result<HolidayConfDto, Error>> MockQueryHandler()
        => Substitute.For<IQueryHandler<GetHolidayConfQuery, Result<HolidayConfDto, Error>>>();
    private static ICommandHandler<SaveHolidayConfCommand, Result<VoidResult, Error>> MockSaveHandler()
        => Substitute.For<ICommandHandler<SaveHolidayConfCommand, Result<VoidResult, Error>>>();
    private static ICommandHandler<FetchHolidaysFromWebCommand, Result<IReadOnlyList<HolidayEntryDto>, Error>> MockFetchHandler()
        => Substitute.For<ICommandHandler<FetchHolidaysFromWebCommand, Result<IReadOnlyList<HolidayEntryDto>, Error>>>();

    private static HolidaySettingsViewModel CreateVm(
        IQueryHandler<GetHolidayConfQuery, Result<HolidayConfDto, Error>>? query = null,
        ICommandHandler<SaveHolidayConfCommand, Result<VoidResult, Error>>? save = null,
        ICommandHandler<FetchHolidaysFromWebCommand, Result<IReadOnlyList<HolidayEntryDto>, Error>>? fetch = null)
        => new(query ?? MockQueryHandler(), save ?? MockSaveHandler(), fetch ?? MockFetchHandler(), ImmediateSequencer.Instance);

    [Fact]
    public void OnActivate_LoadsHolidays()
    {
        var queryHandler = MockQueryHandler();
        queryHandler.HandleAsync(Arg.Any<GetHolidayConfQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<HolidayConfDto, Error>.Success(new HolidayConfDto(new List<HolidayEntryDto> { new(new DateOnly(2025, 1, 1), "New Year") }, 2025, 2028)));
        var vm = CreateVm(query: queryHandler);
        using var _ = vm.Activator.Activate();
        vm.Entries.Count.Should().Be(1);
        vm.StartYear.Should().Be(2025);
        vm.EndYear.Should().Be(2028);
    }

    [Fact]
    public void AddRow_AppendsBlankEntry()
    {
        var queryHandler = MockQueryHandler();
        queryHandler.HandleAsync(Arg.Any<GetHolidayConfQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<HolidayConfDto, Error>.Success(new HolidayConfDto(new List<HolidayEntryDto>(), 2025, 2028)));
        var vm = CreateVm(query: queryHandler);
        using var _ = vm.Activator.Activate();
        var countBefore = vm.Entries.Count;
        vm.AddRowCommand.Execute().Subscribe();
        vm.Entries.Count.Should().Be(countBefore + 1);
    }

    [Fact]
    public void DeleteRow_RemovesEntry()
    {
        var queryHandler = MockQueryHandler();
        queryHandler.HandleAsync(Arg.Any<GetHolidayConfQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<HolidayConfDto, Error>.Success(new HolidayConfDto(new List<HolidayEntryDto> { new(new DateOnly(2025, 1, 1), "Test") }, 2025, 2028)));
        var vm = CreateVm(query: queryHandler);
        using var _ = vm.Activator.Activate();
        var entry = vm.Entries[0];
        vm.SelectedEntry = entry;
        vm.DeleteRowCommand.Execute(entry).Subscribe();
        vm.Entries.Should().NotContain(entry);
    }

    [Fact]
    public async Task SaveCommand_DispatchesSaveHolidayConfCommand()
    {
        var queryHandler = MockQueryHandler();
        queryHandler.HandleAsync(Arg.Any<GetHolidayConfQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<HolidayConfDto, Error>.Success(new HolidayConfDto(new List<HolidayEntryDto>(), 2025, 2028)));
        var saveHandler = MockSaveHandler();
        saveHandler.HandleAsync(Arg.Any<SaveHolidayConfCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));
        var vm = CreateVm(query: queryHandler, save: saveHandler);
        using var _ = vm.Activator.Activate();
        vm.Entries.Add(new HolidayEntryViewModel { Date = new DateOnly(2025, 1, 1), Name = "Nova godina" });
        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);
        await saveHandler.Received(1).HandleAsync(
            Arg.Is<SaveHolidayConfCommand>(c => c!.Holidays.Any(h => h.Name == "Nova godina")),
            Arg.Any<CancellationToken>());
    }

    private static readonly HolidayConfDto LoadedConf = new(
        new List<HolidayEntryDto> { new(new DateOnly(2027, 4, 30), "Good Friday", Rentier.Domain.Enums.HolidaySource.Web) },
        2027, 2027);

    private static (HolidaySettingsViewModel Vm, ICommandHandler<SaveHolidayConfCommand, Result<VoidResult, Error>> Save)
        CreateLoadedVm(Result<VoidResult, Error> saveResult)
    {
        var queryHandler = MockQueryHandler();
        queryHandler.HandleAsync(Arg.Any<GetHolidayConfQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<HolidayConfDto, Error>.Success(LoadedConf));
        var saveHandler = MockSaveHandler();
        saveHandler.HandleAsync(Arg.Any<SaveHolidayConfCommand>(), Arg.Any<CancellationToken>())
            .Returns(saveResult);
        return (CreateVm(query: queryHandler, save: saveHandler), saveHandler);
    }

    [Fact]
    public async Task SaveCommand_AfterLoad_SendsTheRevisionOfTheLoadedRows()
    {
        var (vm, saveHandler) = CreateLoadedVm(Result<VoidResult, Error>.Success(VoidResult.Value));
        using var _ = vm.Activator.Activate();

        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        await saveHandler.Received(1).HandleAsync(
            Arg.Is<SaveHolidayConfCommand>(c => c!.ExpectedRevision == LoadedConf.Revision),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SaveCommand_SecondSave_SendsTheRevisionOfTheFirstSave()
    {
        var (vm, saveHandler) = CreateLoadedVm(Result<VoidResult, Error>.Success(VoidResult.Value));
        using var _ = vm.Activator.Activate();
        vm.Entries.Add(new HolidayEntryViewModel { Date = new DateOnly(2027, 6, 1), Name = "Company day off" });
        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);
        var firstSaved = HolidayRevision.Of(vm.Entries.Select(e => e.ToDto()));

        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        await saveHandler.Received(1).HandleAsync(
            Arg.Is<SaveHolidayConfCommand>(c => c!.ExpectedRevision == firstSaved),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SaveCommand_HolidaysChangedSinceLoad_ShowsTheErrorAndKeepsUnsavedChanges()
    {
        var (vm, _) = CreateLoadedVm(Result<VoidResult, Error>.Failure(
            new Error(ErrorCodes.HOLIDAY_SAVE_STALE, "The holidays were updated since this page was opened.")));
        using var _ = vm.Activator.Activate();
        vm.AddRowCommand.Execute().Subscribe();

        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        (vm.ErrorMessage, vm.HasUnsavedChanges).Should().Be(
            ("The holidays were updated since this page was opened.", true));
    }

    [Fact]
    public void HolidayEntryViewModel_DateProperty_CanBeSetAndRead()
    {
        var entry = new HolidayEntryViewModel();
        var expected = new DateOnly(2026, 6, 15);
        entry.Date = expected;
        entry.Date.Should().Be(expected);
    }

    [Fact]
    public void AddRowCommand_WhenIsLoadingTrue_CannotExecute()
    {
        var vm = CreateVmWithSaveInFlight();
        bool? can = null;
        vm.AddRowCommand.CanExecute.Subscribe(v => can = v);
        can.Should().BeFalse();
    }

    [Fact]
    public void SaveCommand_WhenIsLoadingTrue_CannotExecute()
    {
        var vm = CreateVmWithSaveInFlight();
        bool? can = null;
        vm.SaveCommand.CanExecute.Subscribe(v => can = v);
        can.Should().BeFalse();
    }

    [Fact]
    public void FetchFromWebCommand_WhenIsLoadingTrue_CannotExecute()
    {
        var vm = CreateVmWithSaveInFlight();
        bool? can = null;
        vm.FetchFromWebCommand.CanExecute.Subscribe(v => can = v);
        can.Should().BeFalse();
    }

    [Fact]
    public void DeleteRowCommand_WhenIsLoadingTrue_CannotExecute()
    {
        var vm = CreateVmWithSaveInFlight();
        vm.SelectedEntry = new HolidayEntryViewModel();
        bool? can = null;
        vm.DeleteRowCommand.CanExecute.Subscribe(v => can = v);
        can.Should().BeFalse();
    }

    [Fact]
    public void HasItems_WhenEntriesEmpty_ReturnsFalse()
    {
        var vm = CreateVm();
        vm.HasItems.Should().BeFalse();
    }

    [Fact]
    public void HasItems_AfterAddingEntry_ReturnsTrue()
    {
        var vm = CreateVm();
        vm.Entries.Add(new HolidayEntryViewModel { Date = new DateOnly(2025, 1, 1), Name = "Test" });
        vm.HasItems.Should().BeTrue();
    }

    [Fact]
    public void HasItems_RaisesPropertyChanged_WhenEntriesCountChanges()
    {
        var queryHandler = MockQueryHandler();
        queryHandler.HandleAsync(Arg.Any<GetHolidayConfQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<HolidayConfDto, Error>.Success(
                new HolidayConfDto(new List<HolidayEntryDto>(), 2025, 2025)));
        var vm = CreateVm(query: queryHandler);
        using var _ = vm.Activator.Activate();

        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        vm.Entries.Add(new HolidayEntryViewModel());
        raised.Should().Contain(nameof(HolidaySettingsViewModel.HasItems));
    }

    // Characterisation tests for the S3267 loop→Where refactor: lock in today's
    // filtering behaviour so the rewrite cannot silently change it.
    [Fact]
    public void RebuildFilteredEntries_EntryOutsideYearRange_IsExcluded()
    {
        var queryHandler = MockQueryHandler();
        queryHandler.HandleAsync(Arg.Any<GetHolidayConfQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<HolidayConfDto, Error>.Success(new HolidayConfDto(new List<HolidayEntryDto>(), 2024, 2024)));
        var vm = CreateVm(query: queryHandler);
        using var _ = vm.Activator.Activate();

        vm.StartYear = 2024;
        vm.EndYear = 2024;
        vm.Entries.Clear();
        vm.Entries.Add(HolidayEntryViewModel.FromDto(new HolidayEntryDto(new DateOnly(2024, 1, 1), "In range")));
        vm.Entries.Add(HolidayEntryViewModel.FromDto(new HolidayEntryDto(new DateOnly(2023, 1, 1), "Out of range")));

        vm.FilteredEntries.Select(e => e.Date).Should().ContainSingle()
            .Which.Should().Be(new DateOnly(2024, 1, 1));
    }

    [Fact]
    public void RebuildFilteredEntries_UnsetDateRow_IsAlwaysIncluded()
    {
        var queryHandler = MockQueryHandler();
        queryHandler.HandleAsync(Arg.Any<GetHolidayConfQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<HolidayConfDto, Error>.Success(new HolidayConfDto(new List<HolidayEntryDto>(), 2024, 2024)));
        var vm = CreateVm(query: queryHandler);
        using var _ = vm.Activator.Activate();

        vm.StartYear = 2024;
        vm.EndYear = 2024;
        vm.Entries.Clear();
        vm.Entries.Add(HolidayEntryViewModel.FromDto(new HolidayEntryDto(DateOnly.MinValue, "New row")));

        vm.FilteredEntries.Should().ContainSingle();
    }

    /// <summary>A ViewModel whose save never completes, so it stays loading.</summary>
    private static HolidaySettingsViewModel CreateVmWithSaveInFlight()
    {
        var save = MockSaveHandler();
        save.HandleAsync(Arg.Any<SaveHolidayConfCommand>(), Arg.Any<CancellationToken>())
            .Returns(new TaskCompletionSource<Result<VoidResult, Error>>().Task);
        var vm = CreateVm(save: save);
        vm.SaveCommand.Execute().Subscribe();
        vm.IsLoading.Should().BeTrue("the gating tests need a save in flight");
        return vm;
    }

    [Fact]
    public void Load_RepositoryThrows_ShowsError()
    {
        var repository = Substitute.For<IHolidayRepository>();
        repository.GetHolidayConfAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("Database is locked"));
        var vm = CreateVm(query: new GetHolidayConfQueryHandler(
            repository, TestClock.Provider(), NullLogger<GetHolidayConfQueryHandler>.Instance));

        using var _ = vm.Activator.Activate();

        vm.ErrorMessage.Should().Be("Database is locked");
    }
}
