using System.Collections;
using ReactiveUI.Primitives.Concurrency;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using NSubstitute;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Desktop.ViewModels;
using Rentier.Desktop.Views;
using Xunit;

namespace Rentier.UnitTests;

[Trait("Category", "UI")]
public class HolidaySettingsViewHeadlessTests
{
    [AvaloniaFact]
    public void HolidaySettingsView_WhenCreated_RendersWithoutError()
    {
        var vm = CreateMinimalHolidaySettingsViewModel();
        var view = new HolidaySettingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };

        window.Show();

        view.Should().NotBeNull();
        window.IsVisible.Should().BeTrue();

        window.Close();
    }

    [AvaloniaFact]
    public void HolidaySettingsView_WhenHolidaysLoaded_GridShowsCorrectRowCount()
    {
        var holidays = new[]
        {
            MakeHolidayEntryDto(2024),
            MakeHolidayEntryDto(2024, month: 6, day: 15),
            MakeHolidayEntryDto(2025, month: 1, day: 1),
        };
        var conf = new HolidayConfDto(holidays, 2024, 2025);

        var queryHandler = Substitute.For<IQueryHandler<GetHolidayConfQuery, Result<HolidayConfDto, Error>>>();
        queryHandler.HandleAsync(Arg.Any<GetHolidayConfQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<HolidayConfDto, Error>.Success(conf));

        var vm = CreateMinimalHolidaySettingsViewModel(queryHandler);

        using var activation = vm.Activator.Activate();
        Dispatcher.UIThread.RunJobs();

        var view = new HolidaySettingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        vm.FilteredEntries.Should().HaveCount(3);

        var holidaysGrid = window.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault();
        holidaysGrid.Should().NotBeNull();
        ((IEnumerable)holidaysGrid!.ItemsSource!).Cast<object>().Count().Should().Be(3);

        window.Close();
    }

    [AvaloniaFact]
    public void HolidaySettingsView_WhenNoHolidays_NoItemsMessageIsVisible()
    {
        var vm = CreateMinimalHolidaySettingsViewModel();

        using var activation = vm.Activator.Activate();
        Dispatcher.UIThread.RunJobs();

        var view = new HolidaySettingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        vm.HasItems.Should().BeFalse();

        var noItemsBlock = window.GetVisualDescendants()
            .OfType<TextBlock>()
            .FirstOrDefault(tb => tb.IsVisible && Math.Abs(tb.Opacity - 0.6) < 0.01 && !string.IsNullOrEmpty(tb.Text));
        noItemsBlock.Should().NotBeNull();

        window.Close();
    }

    [AvaloniaFact]
    public void HolidaySettingsView_WhenNoEntrySelected_DeleteButtonIsDisabled()
    {
        var vm = CreateMinimalHolidaySettingsViewModel();

        var view = new HolidaySettingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        vm.SelectedEntry.Should().BeNull();

        var deleteBtn = window.GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(b => b.Command == vm.DeleteRowCommand);

        deleteBtn.Should().NotBeNull("the Delete button should be bound to DeleteRowCommand");
        deleteBtn!.Command?.CanExecute(deleteBtn.CommandParameter).Should().BeFalse(
            "no entry is selected so canDelete should be false");

        window.Close();
    }

    [AvaloniaFact]
    public void HolidaySettingsView_WhenLoadFails_ErrorMessageIsVisible()
    {
        var queryHandler = Substitute.For<IQueryHandler<GetHolidayConfQuery, Result<HolidayConfDto, Error>>>();
        queryHandler.HandleAsync(Arg.Any<GetHolidayConfQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<HolidayConfDto, Error>.Failure(Error.Infrastructure("Load failed")));

        var vm = CreateMinimalHolidaySettingsViewModel(queryHandler);

        using var activation = vm.Activator.Activate();
        Dispatcher.UIThread.RunJobs();

        vm.ErrorMessage.Should().NotBeNullOrEmpty();
    }

    [AvaloniaFact]
    public void HolidaySettingsView_WhenEntriesOutsideYearRange_FilteredEntriesIsEmpty()
    {
        var holidays = new[]
        {
            MakeHolidayEntryDto(year: 2020),
            MakeHolidayEntryDto(year: 2020, month: 7, day: 4),
        };
        var conf = new HolidayConfDto(holidays, 2024, 2025);

        var queryHandler = Substitute.For<IQueryHandler<GetHolidayConfQuery, Result<HolidayConfDto, Error>>>();
        queryHandler.HandleAsync(Arg.Any<GetHolidayConfQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<HolidayConfDto, Error>.Success(conf));

        var vm = CreateMinimalHolidaySettingsViewModel(queryHandler);

        using var activation = vm.Activator.Activate();
        Dispatcher.UIThread.RunJobs();

        vm.Entries.Should().HaveCount(2);
        vm.FilteredEntries.Should().BeEmpty();
        vm.IsFilteredEmpty.Should().BeTrue();
    }

    private static HolidaySettingsViewModel CreateMinimalHolidaySettingsViewModel(
        IQueryHandler<GetHolidayConfQuery, Result<HolidayConfDto, Error>>? queryHandler = null)
    {
        queryHandler ??= CreateEmptyHolidayQueryHandler();
        var saveHandler = Substitute.For<ICommandHandler<SaveHolidayConfCommand, Result<VoidResult, Error>>>();
        var fetchHandler = Substitute.For<ICommandHandler<FetchHolidaysFromWebCommand, Result<IReadOnlyList<HolidayEntryDto>, Error>>>();
        return new HolidaySettingsViewModel(
            queryHandler,
            saveHandler,
            fetchHandler,
            scheduler: ImmediateSequencer.Instance);
    }

    private static IQueryHandler<GetHolidayConfQuery, Result<HolidayConfDto, Error>> CreateEmptyHolidayQueryHandler()
    {
        var h = Substitute.For<IQueryHandler<GetHolidayConfQuery, Result<HolidayConfDto, Error>>>();
        h.HandleAsync(Arg.Any<GetHolidayConfQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<HolidayConfDto, Error>.Success(new HolidayConfDto([], 2024, 2025)));
        return h;
    }

    private static HolidayEntryDto MakeHolidayEntryDto(int year = 2024, int month = 1, int day = 1) =>
        new(new DateOnly(year, month, day), "New Year");
}
