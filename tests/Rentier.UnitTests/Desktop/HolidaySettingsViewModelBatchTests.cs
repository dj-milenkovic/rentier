using System.Collections.Specialized;
using FluentAssertions;
using NSubstitute;
using ReactiveUI.Primitives.Concurrency;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Desktop.ViewModels;
using Xunit;

namespace Rentier.UnitTests;

public class HolidaySettingsViewModelBatchTests
{
    private const int AllowedOverhead = 2;

    private static List<HolidayEntryDto> MakeHolidays(int count, int skip = 0) =>
        Enumerable.Range(skip, count)
            .Select(i => new HolidayEntryDto(new DateOnly(2024, 1, 1).AddDays(i), $"Holiday {i}"))
            .ToList();

    private static HolidaySettingsViewModel CreateVm(
        IReadOnlyList<HolidayEntryDto> loaded,
        IReadOnlyList<HolidayEntryDto>? fetched = null)
    {
        var query = Substitute.For<IQueryHandler<GetHolidayConfQuery, Result<HolidayConfDto, Error>>>();
        query.HandleAsync(Arg.Any<GetHolidayConfQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<HolidayConfDto, Error>.Success(new HolidayConfDto(loaded, 2024, 2024)));
        var save = Substitute.For<ICommandHandler<SaveHolidayConfCommand, Result<VoidResult, Error>>>();
        var fetch = Substitute.For<ICommandHandler<FetchHolidaysFromWebCommand, Result<IReadOnlyList<HolidayEntryDto>, Error>>>();
        fetch.HandleAsync(Arg.Any<FetchHolidaysFromWebCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<IReadOnlyList<HolidayEntryDto>, Error>.Success(fetched ?? []));
        return new HolidaySettingsViewModel(query, save, fetch, ImmediateSequencer.Instance);
    }

    private static Func<int> CountFilteredChanges(HolidaySettingsViewModel vm)
    {
        var changes = 0;
        vm.FilteredEntries.CollectionChanged += (_, _) => changes++;
        return () => changes;
    }

    [Fact]
    public void Activate_FirstVisit_RebuildsVisibleListOnce()
    {
        var vm = CreateVm(MakeHolidays(36));
        var changes = CountFilteredChanges(vm);

        using var _ = vm.Activator.Activate();

        changes().Should().BeLessThanOrEqualTo(36 + AllowedOverhead);
        vm.FilteredEntries.Should().HaveCount(36);
    }

    [Fact]
    public void Activate_PageReopened_RebuildsVisibleListOnce()
    {
        var vm = CreateVm(MakeHolidays(36));
        vm.Activator.Activate().Dispose();
        var changes = CountFilteredChanges(vm);

        using var _ = vm.Activator.Activate();

        changes().Should().BeLessThanOrEqualTo(36 + AllowedOverhead);
        vm.FilteredEntries.Should().HaveCount(36);
    }

    [Fact]
    public async Task FetchFromWebCommand_ManyNewHolidays_RebuildsVisibleListOnce()
    {
        var vm = CreateVm(MakeHolidays(12), MakeHolidays(24, skip: 12));
        using var _ = vm.Activator.Activate();
        var changes = CountFilteredChanges(vm);

        await vm.FetchFromWebCommand.RunAsync();

        changes().Should().BeLessThanOrEqualTo(36 + AllowedOverhead);
        vm.FilteredEntries.Should().HaveCount(36);
    }

    [Fact]
    public async Task FetchFromWebCommand_NoNewHolidays_LeavesVisibleListUntouched()
    {
        var vm = CreateVm(MakeHolidays(12), MakeHolidays(12));
        using var _ = vm.Activator.Activate();
        var changes = CountFilteredChanges(vm);

        await vm.FetchFromWebCommand.RunAsync();

        changes().Should().Be(0);
    }

    [Fact]
    public void Activate_PageReopened_KeepsStoredOrder()
    {
        var loaded = MakeHolidays(5).OrderByDescending(h => h.Date).ToList();
        var vm = CreateVm(loaded);
        vm.Activator.Activate().Dispose();

        using var _ = vm.Activator.Activate();

        vm.FilteredEntries.Select(e => e.ToDto()).Should().Equal(loaded);
    }

    [Fact]
    public void Activate_HolidaysLoaded_RaisesDerivedPropertyNotifications()
    {
        var vm = CreateVm(MakeHolidays(3));
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        using var _ = vm.Activator.Activate();

        raised.Should().Contain(
        [
            nameof(vm.HasItems),
            nameof(vm.IsFilteredEmpty),
            nameof(vm.YearRangeValidationMessage)
        ]);
    }

    [Fact]
    public async Task FetchFromWebCommand_BatchThrows_LaterEditsStillRefreshVisibleList()
    {
        var vm = CreateVm(MakeHolidays(2), MakeHolidays(3, skip: 2));
        using var _ = vm.Activator.Activate();
        NotifyCollectionChangedEventHandler throwing = (_, _) => throw new InvalidOperationException("boom");
        vm.Entries.CollectionChanged += throwing;
        await vm.FetchFromWebCommand.RunAsync();
        vm.Entries.CollectionChanged -= throwing;

        await vm.AddRowCommand.RunAsync();

        vm.FilteredEntries.Should().Equal(vm.Entries);
    }
}
