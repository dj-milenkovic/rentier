using System.Collections;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using NSubstitute;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Desktop.Services;
using Rentier.Desktop.ViewModels;
using Rentier.Desktop.Views;
using Rentier.Domain.Enums;
using Xunit;

namespace Rentier.UnitTests;

[Trait("Category", "UI")]
public class DashboardViewHeadlessTests
{
    [AvaloniaFact]
    public void DashboardView_WhenCreated_RendersWithoutError()
    {
        var vm = CreateMinimalDashboardViewModel();
        var view = new DashboardView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };

        window.Show();

        view.Should().NotBeNull();
        window.IsVisible.Should().BeTrue();

        window.Close();
    }

    [AvaloniaFact]
    public void DashboardView_WhenIsLoading_ProgressBarIsVisible()
    {
        var tcs = new TaskCompletionSource<Result<DashboardDto, Error>>();
        var handler = Substitute.For<IQueryHandler<GetDashboardQuery, Result<DashboardDto, Error>>>();
        handler.HandleAsync(Arg.Any<GetDashboardQuery>(), Arg.Any<CancellationToken>())
            .Returns(_ => tcs.Task);

        var vm = CreateDashboardViewModelWith(handler);
        var view = new DashboardView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();

        vm.LoadCommand.Execute().Subscribe();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var progressBar = window.GetVisualDescendants().OfType<ProgressBar>().First();
        progressBar.IsVisible.Should().BeTrue();

        tcs.TrySetCanceled();
        window.Close();
    }

    [AvaloniaFact]
    public void DashboardView_WhenUpcomingDeadlinesLoaded_GridShowsCorrectRowCount()
    {
        var deadlines = new[]
        {
            MakeUpcomingDeadline(),
            MakeUpcomingDeadline(),
            MakeUpcomingDeadline()
        };
        var dto = new DashboardDto(deadlines, [], 3, 0, 0, 0m, null);

        var handler = Substitute.For<IQueryHandler<GetDashboardQuery, Result<DashboardDto, Error>>>();
        handler.HandleAsync(Arg.Any<GetDashboardQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<DashboardDto, Error>.Success(dto));

        var vm = CreateDashboardViewModelWith(handler);
        var view = new DashboardView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();

        using var activation = vm.Activator.Activate();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        vm.UpcomingDeadlines.Should().HaveCount(3);

        var grid = window.GetVisualDescendants()
            .OfType<DataGrid>()
            .FirstOrDefault(g => g.Name == "UpcomingGrid");
        grid.Should().NotBeNull();
        ((IEnumerable)grid!.ItemsSource!).Cast<object>().Count().Should().Be(3);

        window.Close();
    }

    [AvaloniaFact]
    public void DashboardView_WhenErrorOccurs_ErrorTextBlockIsVisible()
    {
        var handler = Substitute.For<IQueryHandler<GetDashboardQuery, Result<DashboardDto, Error>>>();
        handler.HandleAsync(Arg.Any<GetDashboardQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<DashboardDto, Error>.Failure(Error.Infrastructure("Dashboard load failed")));

        var vm = CreateDashboardViewModelWith(handler);
        var view = new DashboardView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();

        using var activation = vm.Activator.Activate();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        vm.ErrorMessage.Should().NotBeNullOrEmpty();

        var errorTextBlock = window.GetVisualDescendants()
            .OfType<TextBlock>()
            .FirstOrDefault(tb => tb.IsVisible && tb.Text == vm.ErrorMessage);
        errorTextBlock.Should().NotBeNull();

        window.Close();
    }

    [AvaloniaFact]
    public void DashboardView_WhenOverdueFilingsPresent_OverdueSectionIsVisible()
    {
        var overdue = new[]
        {
            MakeOverdueFiling(),
            MakeOverdueFiling()
        };
        var dto = new DashboardDto([], overdue, 0, 0, 0, 0m, null);

        var handler = Substitute.For<IQueryHandler<GetDashboardQuery, Result<DashboardDto, Error>>>();
        handler.HandleAsync(Arg.Any<GetDashboardQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<DashboardDto, Error>.Success(dto));

        var vm = CreateDashboardViewModelWith(handler);
        var view = new DashboardView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();

        using var activation = vm.Activator.Activate();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        vm.HasOverdueFilings.Should().BeTrue();
        vm.OverdueFilings.Should().HaveCount(2);

        var overduePanels = window.GetVisualDescendants()
            .OfType<StackPanel>()
            .Where(sp => sp.IsVisible)
            .ToList();
        overduePanels.Should().NotBeEmpty();

        window.Close();
    }

    private static DashboardViewModel CreateMinimalDashboardViewModel()
    {
        var handler = Substitute.For<IQueryHandler<GetDashboardQuery, Result<DashboardDto, Error>>>();
        handler.HandleAsync(Arg.Any<GetDashboardQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<DashboardDto, Error>.Success(EmptyDashboard()));

        return CreateDashboardViewModelWith(handler);
    }

    private static DashboardViewModel CreateDashboardViewModelWith(
        IQueryHandler<GetDashboardQuery, Result<DashboardDto, Error>> handler)
    {
        return new DashboardViewModel(
            handler,
            navigation: Substitute.For<INavigationService>(),
            scheduler: ImmediateSequencer.Instance);
    }

    private static DashboardDto EmptyDashboard() => new([], [], 0, 0, 0, 0m, null);

    private static UpcomingDeadlineDto MakeUpcomingDeadline() => new(
        Guid.NewGuid(),
        "ACME Corp",
        new DateOnly(2025, 4, 30),
        100.00m,
        FilingStatus.Init,
        IncomeType.Dividend);

    private static OverdueFilingDto MakeOverdueFiling() => new(
        Guid.NewGuid(),
        "ACME Corp",
        new DateOnly(2025, 3, 31),
        200.00m,
        FilingStatus.Init);
}
