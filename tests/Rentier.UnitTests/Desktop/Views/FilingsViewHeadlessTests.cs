using System.Collections;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Concurrency;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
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
using Rentier.Desktop.Views;
using Rentier.Domain.Enums;
using Xunit;

namespace Rentier.UnitTests;

/// <summary>
/// Headless UI tests that verify views can be instantiated and rendered
/// without crashing. Keeps tests narrow — only test what cannot be tested
/// at the ViewModel level.
/// </summary>
[Trait("Category", "UI")]
public class FilingsViewHeadlessTests
{
    [AvaloniaFact]
    public void Window_WhenShown_DoesNotThrow()
    {
        var window = new Window
        {
            Title = "Test Window",
            Width = 400,
            Height = 300
        };
        window.Show();

        window.IsVisible.Should().BeTrue();

        window.Close();
    }

    [AvaloniaFact]
    public void FilingsView_WhenCreated_DoesNotThrow()
    {
        var view = new FilingsView();

        view.Should().NotBeNull();
    }

    [AvaloniaFact]
    public void FilingsView_WithMockedViewModel_RendersWithoutErrors()
    {
        var vm = CreateMinimalFilingsViewModel();
        var view = new FilingsView
        {
            DataContext = vm
        };

        var window = new Window
        {
            Content = view,
            Width = 800,
            Height = 600
        };

        window.Show();

        view.DataContext.Should().Be(vm);
        window.IsVisible.Should().BeTrue();

        window.Close();
    }

    [AvaloniaFact]
    public async Task FilingsView_WhenNoFilingsLoaded_ShowsEmptyState()
    {
        var vm = CreateMinimalFilingsViewModel();
        var view = new FilingsView
        {
            DataContext = vm
        };

        var window = new Window
        {
            Content = view,
            Width = 800,
            Height = 600
        };
        window.Show();

        using var activation = await vm.ActivateAsync();

        vm.IsEmpty.Should().BeTrue();
        vm.Rows.Should().BeEmpty();

        window.Close();
    }

    [AvaloniaFact]
    public void FilingsView_WhenFilingsLoaded_DataGridHasCorrectRowCount()
    {
        var rows = new[] { MakeFilingRowDto(), MakeFilingRowDto(), MakeFilingRowDto() };
        var getFilings = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        getFilings.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<FilingsPageResult, Error>.Success(new FilingsPageResult(rows, 3, 1)));

        var vm = CreateFilingsViewModelWith(getFilings);
        var view = new FilingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();

        using var activation = vm.ActivateAndPump();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var dataGrid = window.GetVisualDescendants().OfType<DataGrid>().First();
        ((IEnumerable)dataGrid.ItemsSource!).Cast<object>().Count().Should().Be(3);
        vm.HasItems.Should().BeTrue();

        window.Close();
    }

    [AvaloniaFact]
    public void FilingsView_WhenIsLoading_ProgressBarIsVisible()
    {
        var tcs = new TaskCompletionSource<Result<FilingsPageResult, Error>>();
        var getFilings = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        getFilings.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(_ => tcs.Task);

        var vm = CreateFilingsViewModelWith(getFilings);
        var view = new FilingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();

        vm.LoadPageCommand.Execute().Subscribe();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var progressBar = window.GetVisualDescendants().OfType<ProgressBar>().First();
        progressBar.IsVisible.Should().BeTrue();

        tcs.TrySetCanceled();
        window.Close();
    }

    [AvaloniaFact]
    public void FilingsView_WhenErrorOccurs_ErrorBannerIsVisible()
    {
        var getFilings = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        getFilings.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<FilingsPageResult, Error>.Failure(Error.Infrastructure("Test error")));

        var vm = CreateFilingsViewModelWith(getFilings);
        var view = new FilingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();

        using var activation = vm.ActivateAndPump();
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
    public void FilingsView_WhenHasItems_DataGridIsVisible()
    {
        var rows = new[] { MakeFilingRowDto(), MakeFilingRowDto(), MakeFilingRowDto() };
        var getFilings = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        getFilings.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<FilingsPageResult, Error>.Success(new FilingsPageResult(rows, 3, 1)));

        var vm = CreateFilingsViewModelWith(getFilings);
        var view = new FilingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();

        using var activation = vm.ActivateAndPump();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        vm.HasItems.Should().BeTrue();

        var dataGrid = window.GetVisualDescendants()
            .OfType<DataGrid>()
            .FirstOrDefault(g => g.IsVisible);
        dataGrid.Should().NotBeNull();

        window.Close();
    }

    [AvaloniaFact]
    public void FilingsView_ActionAndHeaderColumns_RenderQaFixes()
    {
        var rows = new[] { MakeFilingRowDto() };
        var getFilings = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        getFilings.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<FilingsPageResult, Error>.Success(new FilingsPageResult(rows, 1, 1)));

        var vm = CreateFilingsViewModelWith(getFilings);
        var view = new FilingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 1000, Height = 600 };
        window.Show();

        using var activation = vm.ActivateAndPump();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var dataGrid = window.GetVisualDescendants().OfType<DataGrid>().First();
        var statusHeaderPanel = dataGrid.Columns[1].Header as Avalonia.Controls.StackPanel;
        statusHeaderPanel.Should().NotBeNull("Status column header is a StackPanel with a label and filter button");
        var statusLabelBlock = statusHeaderPanel!.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault();
        statusLabelBlock.Should().NotBeNull();
        statusLabelBlock!.Text.Should().Be(Strings.Filings_Col_Status);

        var selectAllCheckbox = window.GetVisualDescendants()
            .OfType<CheckBox>()
            .FirstOrDefault(checkBox => checkBox.IsThreeState);
        selectAllCheckbox.Should().NotBeNull();
        selectAllCheckbox!.IsVisible.Should().BeTrue();

        var exportButton = window.GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(button => Avalonia.Controls.ToolTip.GetTip(button) as string == GetLocalizedText("Filings_Tooltip_Export"));
        exportButton.Should().NotBeNull();
        var exportIcons = exportButton!.GetVisualDescendants().OfType<PathIcon>().ToList();
        exportIcons.Should().ContainSingle();
        exportIcons[0].Data.Should().NotBeNull();

        var advanceButton = window.GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(button => Avalonia.Controls.ToolTip.GetTip(button) as string == vm.Rows[0].AdvanceStatusTooltip);
        advanceButton.Should().NotBeNull();

        window.Close();
    }

    [AvaloniaFact]
    public void DataGrid_IsAlwaysVisible_WhenViewModelHasZeroRows()
    {
        var vm = CreateMinimalFilingsViewModel();
        var view = new FilingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();

        using var activation = vm.ActivateAndPump();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        vm.IsEmpty.Should().BeTrue();
        vm.Rows.Should().BeEmpty();

        var dataGrid = window.GetVisualDescendants()
            .OfType<DataGrid>()
            .FirstOrDefault(g => g.Name == "FilingsGrid");
        dataGrid.Should().NotBeNull("FilingsGrid must exist in the visual tree");
        dataGrid!.IsVisible.Should().BeTrue("DataGrid must always be visible regardless of row count");

        window.Close();
    }

    [AvaloniaFact]
    public void EmptyStateMessage_IsVisibleBelowGrid_WhenNoFilings()
    {
        var vm = CreateMinimalFilingsViewModel();
        var view = new FilingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();

        using var activation = vm.ActivateAndPump();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        vm.IsEmpty.Should().BeTrue("ViewModel must report IsEmpty when Rows is empty and not loading");

        var dataGrid = window.GetVisualDescendants()
            .OfType<DataGrid>()
            .FirstOrDefault(g => g.Name == "FilingsGrid");
        dataGrid.Should().NotBeNull();
        dataGrid!.IsVisible.Should().BeTrue("DataGrid must be visible regardless of row count");

        var emptyTextBlock = window.GetVisualDescendants()
            .OfType<TextBlock>()
            .FirstOrDefault(tb => tb.Name == "EmptyStateHint");
        emptyTextBlock.Should().NotBeNull("EmptyStateHint TextBlock must be present in the visual tree below the DataGrid");

        window.Close();
    }

    [AvaloniaFact]
    public void EmptyStateMessage_IsHidden_WhenFilingsExist()
    {
        var rows = new[] { MakeFilingRowDto() };
        var getFilings = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        getFilings.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<FilingsPageResult, Error>.Success(new FilingsPageResult(rows, 1, 1)));

        var vm = CreateFilingsViewModelWith(getFilings);
        var view = new FilingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();

        using var activation = vm.ActivateAndPump();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        vm.HasItems.Should().BeTrue();

        var emptyTextBlock = window.GetVisualDescendants()
            .OfType<TextBlock>()
            .FirstOrDefault(tb => tb.Name == "EmptyStateHint");
        emptyTextBlock.Should().NotBeNull("EmptyStateHint TextBlock must be present in the visual tree");
        emptyTextBlock!.IsVisible.Should().BeFalse("EmptyStateHint must be hidden (IsVisible=false) when filings exist");

        window.Close();
    }

    [AvaloniaFact]
    public void DataGrid_RemainsVisible_DuringLoadingState()
    {
        var tcs = new TaskCompletionSource<Result<FilingsPageResult, Error>>();
        var getFilings = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        getFilings.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(_ => tcs.Task);

        var vm = CreateFilingsViewModelWith(getFilings);
        var view = new FilingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();

        vm.LoadPageCommand.Execute().Subscribe();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var dataGrid = window.GetVisualDescendants()
            .OfType<DataGrid>()
            .FirstOrDefault(g => g.Name == "FilingsGrid");
        dataGrid.Should().NotBeNull();
        dataGrid!.IsVisible.Should().BeTrue("DataGrid must remain visible during loading state");

        vm.IsEmpty.Should().BeFalse("IsEmpty must be false when IsLoading is true");

        tcs.TrySetCanceled();
        window.Close();
    }

    [AvaloniaFact]
    public void SelectAllCheckbox_IsDisabled_WhenNoFilings()
    {
        var vm = CreateMinimalFilingsViewModel();
        var view = new FilingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();

        using var activation = vm.ActivateAndPump();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        vm.HasItems.Should().BeFalse();

        var selectAllCheckbox = window.GetVisualDescendants()
            .OfType<CheckBox>()
            .FirstOrDefault(cb => cb.IsThreeState);
        selectAllCheckbox.Should().NotBeNull("three-state select-all CheckBox must be present in the visual tree");
        selectAllCheckbox!.IsEnabled.Should().BeFalse("select-all CheckBox must be disabled when HasItems is false");

        window.Close();
    }

    [AvaloniaFact]
    public void FilterChip_WhenReportFilterActive_IsVisible()
    {
        var vm = CreateMinimalFilingsViewModel();
        vm.ReportIdFilter = Guid.NewGuid();

        var view = new FilingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var chipBorder = FindChipBorder(window);

        chipBorder.Should().NotBeNull("chip Border should be present in visual tree when ReportIdFilter is set");
        chipBorder!.IsVisible.Should().BeTrue();

        window.Close();
    }

    [AvaloniaFact]
    public void FilterChip_WhenNoReportFilter_IsNotVisible()
    {
        var vm = CreateMinimalFilingsViewModel();

        var view = new FilingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var chipBorder = FindChipBorder(window);

        var isChipVisible = chipBorder?.IsVisible ?? false;
        isChipVisible.Should().BeFalse("chip Border should not be visible when no ReportIdFilter is active");

        window.Close();
    }

    [AvaloniaFact]
    public void FilterChip_DismissButton_WhenClicked_ChipDisappears()
    {
        var vm = CreateMinimalFilingsViewModel();
        vm.ReportIdFilter = Guid.NewGuid();

        var view = new FilingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var chipBorder = FindChipBorder(window);
        chipBorder.Should().NotBeNull();
        chipBorder!.IsVisible.Should().BeTrue();

        vm.ClearReportFilterCommand.Execute(RxVoid.Default).Subscribe();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        chipBorder.IsVisible.Should().BeFalse("chip should collapse after ClearReportFilterCommand executes");

        window.Close();
    }

    [AvaloniaFact]
    public void FilingsView_SortableColumnHeaders_ContainArrowPathIcon()
    {
        var vm = CreateMinimalFilingsViewModel();
        var view = new FilingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();

        using var activation = vm.ActivateAndPump();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var dataGrid = window.GetVisualDescendants().OfType<DataGrid>().First();

        var sortableIndices = new[] { 2, 3, 4, 5 };
        foreach (var idx in sortableIndices)
        {
            var header = dataGrid.Columns[idx].Header;
            header.Should().BeOfType<StackPanel>(
                $"sortable column {idx} header must be a StackPanel");
            var sp = (StackPanel)header;
            sp.Children.OfType<PathIcon>().Should().ContainSingle(
                $"sortable column {idx} header must contain exactly one PathIcon for the sort arrow");
        }

        window.Close();
    }

    [AvaloniaFact]
    public void FilingsView_WhenRendered_RadioButtonsNotPresent()
    {
        var vm = CreateMinimalFilingsViewModel();
        var view = new FilingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();

        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var radioButtons = window.GetVisualDescendants().OfType<RadioButton>().ToList();
        radioButtons.Should().BeEmpty(
            "the Unpaid/All filter RadioButton controls must be removed from the toolbar (feature 046, FR-007)");

        window.Close();
    }

    [AvaloniaFact]
    public void FilingsView_NonSortableColumns_DoNotHaveArrowIcons()
    {
        var vm = CreateMinimalFilingsViewModel();
        var view = new FilingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();

        using var activation = vm.ActivateAndPump();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var dataGrid = window.GetVisualDescendants().OfType<DataGrid>().First();

        var nonSortableIndices = new[] { 0, 1, 6, 7 };
        foreach (var idx in nonSortableIndices)
        {
            var header = dataGrid.Columns[idx].Header;
            if (header is StackPanel sp)
            {
                sp.Children.OfType<PathIcon>().Should().BeEmpty(
                    $"non-sortable column {idx} header must not contain a PathIcon sort arrow");
            }
            else
            {
                header.Should().NotBeOfType<StackPanel>(
                    $"non-sortable column {idx} should not use a sort-arrow StackPanel header");
            }
        }

        window.Close();
    }

    /// <summary>Filed and Paid rows must expose a TextBox that actually accepts keystrokes.</summary>
    [AvaloniaTheory]
    [InlineData(FilingStatus.Filed)]
    [InlineData(FilingStatus.Paid)]
    public void PaymentReferenceCell_WhenFiledOrPaid_AcceptsTypedInput(FilingStatus status)
    {
        var window = ShowFilingsRow(status, "REF-1", out var vm);
        var box = FindPaymentRefTextBox(window, "REF-1");
        box.Should().NotBeNull($"a {status} row must render an editable payment-reference TextBox");
        box!.Focus();
        Dispatcher.UIThread.RunJobs();

        window.KeyTextInput("X");
        Dispatcher.UIThread.RunJobs();

        box.Text.Should().Be("XREF-1");

        window.Close();
        vm.SavePaymentRefCommand.SettleAsync().PumpUntilCompleted();
        vm.LoadPageCommand.SettleAsync().PumpUntilCompleted();
    }

    /// <summary>
    /// Issue #65 regression: an Init row must NOT render a focusable TextBox, because a
    /// read-only TextBox looks editable and silently discards everything the user types.
    /// </summary>
    [AvaloniaFact]
    public void PaymentReferenceCell_WhenInit_DoesNotRenderAnEditableTextBox()
    {
        var window = ShowFilingsRow(FilingStatus.Init, "REF-1", out _);

        FindPaymentRefTextBox(window, "REF-1").Should().BeNull(
            "an Init row must not present a TextBox that accepts focus but discards input");

        window.Close();
    }

    /// <summary>The locked Init cell still shows the stored reference as static text.</summary>
    [AvaloniaFact]
    public void PaymentReferenceCell_WhenInit_ShowsReferenceAsStaticText()
    {
        var window = ShowFilingsRow(FilingStatus.Init, "REF-1", out _);

        window.GetVisualDescendants()
            .OfType<TextBlock>()
            .Any(t => t.IsVisible && t.Text == "REF-1")
            .Should().BeTrue("a locked cell must still display the stored reference");

        window.Close();
    }

    /// <summary>
    /// Issue #65 regression: in production an Init row's payment reference is almost
    /// always null (the field only becomes editable at Filed+), so this is the realistic
    /// case the other Init tests (which use "REF-1") don't cover.
    /// </summary>
    [AvaloniaFact]
    public void PaymentReferenceCell_WhenInitWithNoReference_DoesNotRenderAnEditableTextBox()
    {
        var window = ShowFilingsRow(FilingStatus.Init, null, out _);
        window.GetVisualDescendants().OfType<TextBox>()
            .Any(t => t.IsVisible && t.DataContext is FilingRowViewModel)
            .Should().BeFalse("an Init row must never render a focusable payment-reference TextBox");
        window.Close();
    }

    /// <summary>
    /// Issue #65: pressing Enter on a Paid row sends the typed reference to the
    /// Application layer, so a reference missed during Filed can still be recorded.
    /// </summary>
    [AvaloniaFact]
    public void PaymentReferenceCell_WhenPaidAndEnterPressed_SendsTypedReferenceToHandler()
    {
        var updateRef = Substitute.For<ICommandHandler<UpdatePaymentReferenceCommand, Result<VoidResult, Error>>>();
        updateRef.HandleAsync(Arg.Any<UpdatePaymentReferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));

        var window = ShowFilingsRowWithUpdateHandler(FilingStatus.Paid, "REF-1", updateRef);
        var box = FindPaymentRefTextBox(window, "REF-1");
        box.Should().NotBeNull("a Paid row must render an editable payment-reference TextBox");
        box!.Focus();
        Dispatcher.UIThread.RunJobs();

        window.KeyTextInput("X");
        Dispatcher.UIThread.RunJobs();

        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();

        updateRef.Received(1).HandleAsync(
            Arg.Is<UpdatePaymentReferenceCommand>(c => c!.PaymentReference == "XREF-1"),
            Arg.Any<CancellationToken>());

        window.Close();
    }

    /// <summary>
    /// Issue #65: clicking away from the payment-reference TextBox without pressing Enter
    /// (the natural way to finish editing a grid cell) must still persist the typed value —
    /// previously only KeyDown(Enter) saved, so a click-away edit was silently discarded.
    /// </summary>
    [AvaloniaFact]
    public void PaymentReferenceCell_WhenFocusLostAfterEdit_SendsTypedReferenceToHandler()
    {
        var updateRef = Substitute.For<ICommandHandler<UpdatePaymentReferenceCommand, Result<VoidResult, Error>>>();
        updateRef.HandleAsync(Arg.Any<UpdatePaymentReferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));

        var window = ShowFilingsRowWithUpdateHandler(FilingStatus.Paid, "REF-1", updateRef);
        var box = FindPaymentRefTextBox(window, "REF-1");
        box.Should().NotBeNull("a Paid row must render an editable payment-reference TextBox");
        box!.Focus();
        Dispatcher.UIThread.RunJobs();

        window.KeyTextInput("X");
        Dispatcher.UIThread.RunJobs();

        TopLevel.GetTopLevel(box)!.FocusManager!.Focus(null, NavigationMethod.Unspecified, KeyModifiers.None);
        Dispatcher.UIThread.RunJobs();

        updateRef.Received(1).HandleAsync(
            Arg.Is<UpdatePaymentReferenceCommand>(c => c!.PaymentReference == "XREF-1"),
            Arg.Any<CancellationToken>());

        window.Close();
    }

    // Helpers

    /// <summary>
    /// Finds the report filter chip <see cref="Border"/> in the visual tree.
    /// The chip is the Border whose direct child is a StackPanel containing a TextBlock and a Button (✕).
    /// </summary>

    [AvaloniaFact]
    public void FilingsView_LoadReturnsNoRows_ShowsEmptyStateHint()
    {
        var vm = CreateMinimalFilingsViewModel();
        var window = new Window { Content = new FilingsView { DataContext = vm }, Width = 1200, Height = 600 };
        window.Show();

        using var activation = vm.ActivateAndPump();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        window.GetVisualDescendants().OfType<TextBlock>()
            .Single(t => t.Name == "EmptyStateHint").IsVisible.Should().BeTrue();
        window.Close();
    }

    /// <summary>Issue #266 — the table must reach the pagination footer, like the Reports table.</summary>
    [AvaloniaFact]
    public void FilingsView_Empty_GridFillsHeightDownToPaginationBar()
    {
        var vm = CreateMinimalFilingsViewModel();
        var view = new FilingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 1200, Height = 600 };
        window.Show();

        using var activation = vm.ActivateAndPump();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var grid = window.GetVisualDescendants().OfType<DataGrid>().Single(g => g.Name == "FilingsGrid");
        var pager = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == vm.PageIndicator);
        var gridBottom = Avalonia.VisualExtensions.TranslatePoint(grid, new Avalonia.Point(0, grid.Bounds.Height), window)!.Value.Y;
        var pagerTop = Avalonia.VisualExtensions.TranslatePoint(pager, new Avalonia.Point(0, 0), window)!.Value.Y;

        (pagerTop - gridBottom).Should().BeLessThan(24, "the table must stretch down to the pagination footer");
        window.Close();
    }

    [AvaloniaFact]
    public void FilingsView_LoadReturnsMorePages_EnablesNextPageButton()
    {
        var getFilings = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        getFilings.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<FilingsPageResult, Error>.Success(
                new FilingsPageResult([MakeFilingRowDto()], 40, 2)));
        var vm = CreateFilingsViewModelWith(getFilings);
        var window = new Window { Content = new FilingsView { DataContext = vm }, Width = 1200, Height = 600 };
        window.Show();

        using var activation = vm.ActivateAndPump();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        window.GetVisualDescendants().OfType<Button>()
            .Single(b => ReferenceEquals(b.Command, vm.NextPageCommand)).IsEffectivelyEnabled.Should().BeTrue();
        window.Close();
    }

    private static Border? FindChipBorder(Window window)
    {
        return window.GetVisualDescendants()
            .OfType<Border>()
            .FirstOrDefault(b =>
                b.Child is StackPanel sp &&
                sp.Children.OfType<TextBlock>().Any() &&
                sp.Children.OfType<Button>().Any(btn =>
                    btn.Content is TextBlock tb && tb.Text == "✕"));
    }

    /// <summary>
    /// Shows a FilingsView containing exactly one row with the given status and payment
    /// reference, activated and laid out. Caller must Close() the returned window.
    /// </summary>
    private static Window ShowFilingsRow(FilingStatus status, string? reference, out FilingsViewModel vm)
    {
        var dto = new FilingRowDto(
            Guid.NewGuid(), status, IncomeType.Dividend, "ACME Corp",
            new DateOnly(2025, 4, 30), 100.00m, reference);

        var getFilings = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        getFilings.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<FilingsPageResult, Error>.Success(new FilingsPageResult([dto], 1, 1)));

        vm = CreateFilingsViewModelWith(getFilings);
        var view = new FilingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 1200, Height = 600 };
        window.Show();

        vm.ActivateAndPump();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        return window;
    }

    /// <summary>Finds the visible payment-reference TextBox by its text, or null when absent.</summary>
    private static TextBox? FindPaymentRefTextBox(Window window, string text) =>
        window.GetVisualDescendants()
            .OfType<TextBox>()
            .FirstOrDefault(t => t.IsVisible && t.Text == text);

    /// <summary>
    /// Shows a single-row FilingsView wired to a caller-supplied update-reference handler,
    /// so a test can assert what the save path actually sends. Caller must Close() the window.
    /// </summary>
    private static Window ShowFilingsRowWithUpdateHandler(
        FilingStatus status,
        string? reference,
        ICommandHandler<UpdatePaymentReferenceCommand, Result<VoidResult, Error>> updateRef)
    {
        var dto = new FilingRowDto(
            Guid.NewGuid(), status, IncomeType.Dividend, "ACME Corp",
            new DateOnly(2025, 4, 30), 100.00m, reference);

        var getFilings = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        getFilings.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<FilingsPageResult, Error>.Success(new FilingsPageResult([dto], 1, 1)));

        var vm = new FilingsViewModel(
            new FilingsHandlers(
                getFilings,
                Substitute.For<ICommandHandler<UpdateFilingStatusCommand, Result<VoidResult, Error>>>(),
                updateRef,
                Substitute.For<ICommandHandler<DeleteFilingCommand, Result<VoidResult, Error>>>(),
                Substitute.For<ICommandHandler<ExportFilingCommand, Result<ExportFilingResult, Error>>>(),
                Substitute.For<ICommandHandler<BulkDeleteFilingsCommand, Result<VoidResult, Error>>>(),
                Substitute.For<ICommandHandler<UpdateFilingPaymentNotesCommand, Result<VoidResult, Error>>>()),
            confirmation: DesktopTestDoubles.Confirmation(),
            fileSave: DesktopTestDoubles.FileSave(),
            navigation: Substitute.For<INavigationService>(),
            scheduler: ImmediateSequencer.Instance);

        var view = new FilingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 1200, Height = 600 };
        window.Show();

        vm.ActivateAndPump();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        return window;
    }

    private const string STORED_NOTES = "Isplata dividende";

    private static (Window Window, FilingsViewModel Vm, IDisposable Activation) ShowNotesView(
        Result<VoidResult, Error>? saveAnswer = null, double width = 800, string storedNotes = STORED_NOTES,
        Task<Result<VoidResult, Error>>? pendingSave = null)
    {
        IReadOnlyList<FilingRowDto> rows =
        [
            MakeFilingRowDto() with { PaymentNotes = storedNotes, CanEditPaymentNotes = true },
            MakeFilingRowDto() with { Status = FilingStatus.Filed },
        ];
        var getFilings = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        getFilings.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<FilingsPageResult, Error>.Success(new FilingsPageResult(rows, 2, 1)));
        var vm = CreateFilingsViewModelWith(getFilings, saveAnswer, pendingSave);
        var window = new Window { Content = new FilingsView { DataContext = vm }, Width = width, Height = 600 };
        window.Show();
        var activation = vm.ActivateAndPump();
        Pump(window);
        return (window, vm, activation);
    }

    private static void Pump(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    private static void OpenNotes(Window window, FilingsViewModel vm)
    {
        vm.Rows[0].EditNotesCommand.Execute().Subscribe();
        Pump(window);
    }

    private static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    [AvaloniaFact]
    public void FilingsView_LockedRow_HidesEditNotesButton()
    {
        var (window, _, activation) = ShowNotesView();
        using var _ = activation;

        var buttons = window.GetVisualDescendants().OfType<Button>().Where(b => b.Name == "EditNotesButton").ToList();

        buttons.Select(b => b.IsVisible).Should().BeEquivalentTo([true, false]);
        window.Close();
    }

    [AvaloniaFact]
    public void FilingsView_NotesEditorOpened_FocusesTextBoxAndDisablesGrid()
    {
        var (window, vm, activation) = ShowNotesView();
        using var _ = activation;

        OpenNotes(window, vm);

        var textBox = Named<TextBox>(window, "NotesTextBox");
        textBox.Text.Should().Be(STORED_NOTES);
        textBox.IsFocused.Should().BeTrue();
        Named<DataGrid>(window, "FilingsGrid").IsEffectivelyEnabled.Should().BeFalse();
        window.Close();
    }

    [AvaloniaFact]
    public void FilingsView_EscapeInNotesEditor_ClosesItAndReturnsFocusToGrid()
    {
        var (window, vm, activation) = ShowNotesView();
        using var _ = activation;
        OpenNotes(window, vm);

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Pump(window);

        vm.IsNotesEditorOpen.Should().BeFalse();
        var grid = Named<DataGrid>(window, "FilingsGrid");
        grid.IsEffectivelyEnabled.Should().BeTrue();
        grid.IsKeyboardFocusWithin.Should().BeTrue();
        window.Close();
    }

    [AvaloniaFact]
    public void FilingsView_NotesSaveRefused_ShowsErrorAndReturnsFocusToTextBox()
    {
        var (window, vm, activation) = ShowNotesView(
            Result<VoidResult, Error>.Failure(new Error(ErrorCodes.FILING_NOTES_STALE, "raw")));
        using var _ = activation;
        OpenNotes(window, vm);
        var editor = vm.NotesEditor!;
        Named<Button>(window, "NotesSaveButton").Focus();

        var settled = editor.SaveCommand.IsExecuting.Where(x => !x).Skip(1).Take(1).ToTask();
        editor.SaveCommand.Execute().Subscribe();
        settled.PumpUntilCompleted();
        Pump(window);

        Named<TextBlock>(window, "NotesError").Text.Should().Be(editor.ErrorMessage).And.NotBeNullOrEmpty();
        Named<TextBox>(window, "NotesTextBox").IsFocused.Should().BeTrue();
        window.Close();
    }

    [AvaloniaFact]
    public void FilingsView_NotesEditor_TabMovesFromTextBoxToSaveThenCancel()
    {
        var (window, vm, activation) = ShowNotesView();
        using var _ = activation;
        OpenNotes(window, vm);

        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        Pump(window);
        var first = window.FocusManager!.GetFocusedElement();
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        Pump(window);
        var second = window.FocusManager!.GetFocusedElement();

        first.Should().BeSameAs(Named<Button>(window, "NotesSaveButton"));
        second.Should().BeOfType<Button>().Which.Content
            .Should().Be(GetLocalizedText(nameof(Strings.Common_Cancel)));
        window.Close();
    }

    [AvaloniaFact]
    public void FilingsView_NotesWithControlCharacter_OpenAndCancelWritesNothing()
    {
        var (window, vm, activation) = ShowNotesView(storedNotes: "Isplata\u000Bdividende");
        using var _ = activation;
        OpenNotes(window, vm);
        var editor = vm.NotesEditor!;

        var shown = Named<TextBox>(window, "NotesTextBox").Text;
        editor.CancelCommand.Execute().Subscribe();
        Pump(window);

        shown.Should().Be("Isplata\u000Bdividende");
        vm.IsNotesEditorOpen.Should().BeFalse();
        vm.Rows[0].PaymentNotes.Should().Be("Isplata\u000Bdividende");
        window.Close();
    }

    [AvaloniaFact]
    public void FilingsView_NotesEditor_HasAutomationNames()
    {
        var (window, vm, activation) = ShowNotesView();
        using var _ = activation;
        OpenNotes(window, vm);

        var textBox = Named<TextBox>(window, "NotesTextBox");
        var rowButton = window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "EditNotesButton");

        ControlAutomationPeer.CreatePeerForElement(textBox).GetName()
            .Should().Be(GetLocalizedText(nameof(Strings.ManualFiling_PaymentNotes_Label)));
        AutomationProperties.GetName(rowButton).Should().Be(GetLocalizedText(nameof(Strings.Filings_Tooltip_EditNotes)));
        AutomationProperties.GetLiveSetting(Named<TextBlock>(window, "NotesError"))
            .Should().Be(AutomationLiveSetting.Polite);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("en")]
    [InlineData("sr-Latn")]
    public void MainWindow_FilingsAtMinimumSize_ShowsEveryRowActionWithoutScrolling(string culture)
    {
        IReadOnlyList<FilingRowDto> rows =
        [
            .. Enumerable.Range(0, 20).Select(_ => MakeFilingRowDto() with
            {
                PayingEntity = "Vanguard Total International Stock Index Fund ETF",
                TaxPayable = 1_234_567.89m,
                CanEditPaymentNotes = true,
            }),
        ];
        var getFilings = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        getFilings.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<FilingsPageResult, Error>.Success(new FilingsPageResult(rows, rows.Count, 1)));
        var filings = CreateFilingsViewModelWith(getFilings);
        var localization = new LocalizationService();
        localization.SetCulture(culture);
        using var localizer = new LocalizerScope(localization);
        var navigation = new NavigationService();
        var shell = new ShellNavigation(
            [new NavigationEntry("Filings", filings)], () => ShellTestPages.ManualFiling(navigation));
        var window = new MainWindow(new MainWindowViewModel(
            shell, localization, DesktopTestDoubles.UpdateService(), Substitute.For<IAppVersionService>(),
            navigation, Substitute.For<IReleaseNotesDialogService>()));
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        window.Show();
        using var activation = filings.ActivateAndPump();
        Pump(window);

        var grid = window.GetVisualDescendants().OfType<DataGrid>().Single();
        var scrollBar = grid.GetVisualDescendants().OfType<ScrollBar>()
            .Single(b => b.Name == "PART_VerticalScrollbar");
        var visibleRight = scrollBar.TranslatePoint(default, grid)!.Value.X;
        var buttons = grid.GetVisualDescendants().OfType<Button>().First(b => b.Name == "EditNotesButton")
            .GetVisualAncestors().OfType<DataGridCell>().First()
            .GetVisualDescendants().OfType<Button>().ToList();
        var rightEdges = buttons.ToDictionary(
            b => AutomationProperties.GetName(b)!,
            b => b.TranslatePoint(new Point(b.Bounds.Width, 0), grid)!.Value.X);

        scrollBar.IsEffectivelyVisible.Should().BeTrue();
        rightEdges.Should().HaveCount(4);
        rightEdges.Values.Should().OnlyContain(
            right => right <= visibleRight, "grid is {0} wide, edges are {1}",
            grid.Bounds.Width, string.Join(", ", rightEdges.Select(e => $"{e.Key}={e.Value}")));
        window.Close();
    }

    [AvaloniaFact]
    public void FilingsView_ActionsColumn_HoldsAllFourButtons()
    {
        var (window, _, activation) = ShowNotesView(width: 780);
        using var _ = activation;

        var edit = window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "EditNotesButton");
        var cell = edit.GetVisualAncestors().OfType<DataGridCell>().First();
        var buttons = cell.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).ToList();

        buttons.Should().HaveCount(4);
        buttons.Should().OnlyContain(b =>
            b.TranslatePoint(default, cell)!.Value.X >= 0
            && b.TranslatePoint(new Point(b.Bounds.Width, 0), cell)!.Value.X <= cell.Bounds.Width);
        edit.Bounds.Width.Should().BeGreaterThanOrEqualTo(24);
        edit.Bounds.Height.Should().BeGreaterThanOrEqualTo(24);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(PhysicalKey.Space)]
    [InlineData(PhysicalKey.Enter)]
    public void FilingsView_EditNotesButtonPressedByKeyboard_OpensEditor(PhysicalKey key)
    {
        var (window, vm, activation) = ShowNotesView();
        using var _ = activation;
        window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "EditNotesButton")
            .Focus(NavigationMethod.Tab);

        window.KeyPressQwerty(key, RawInputModifiers.None);
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
        Pump(window);

        vm.IsNotesEditorOpen.Should().BeTrue();
        window.Close();
    }

    [AvaloniaFact]
    public void FilingsView_LongTextInNotesEditor_IsNotCutByTheTextBox()
    {
        var (window, vm, activation) = ShowNotesView();
        using var _ = activation;
        OpenNotes(window, vm);
        Named<TextBox>(window, "NotesTextBox").SelectAll();

        window.KeyTextInput(new string('A', 5000));
        Pump(window);

        vm.NotesEditor!.NotesText.Should().HaveLength(5000);
        window.Close();
    }

    [AvaloniaFact]
    public void FilingsView_RecreatedWhileNotesEditorOpen_ShowsTypedTextAndFocusesIt()
    {
        var (window, vm, activation) = ShowNotesView();
        using var _ = activation;
        OpenNotes(window, vm);
        vm.NotesEditor!.NotesText = "Typed";

        window.Content = new TextBlock();
        Pump(window);
        window.Content = new FilingsView { DataContext = vm };
        Pump(window);

        var textBox = Named<TextBox>(window, "NotesTextBox");
        textBox.Text.Should().Be("Typed");
        textBox.IsFocused.Should().BeTrue();
        window.Close();
    }

    [AvaloniaFact]
    public void FilingsView_NotesSaveInProgress_DisablesEditorAndIgnoresEscape()
    {
        var pending = new TaskCompletionSource<Result<VoidResult, Error>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (window, vm, activation) = ShowNotesView(pendingSave: pending.Task);
        using var _ = activation;
        OpenNotes(window, vm);
        var editor = vm.NotesEditor!;
        var textBox = Named<TextBox>(window, "NotesTextBox");

        editor.SaveCommand.Execute().Subscribe();
        Pump(window);
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Pump(window);
        var openDuringSave = vm.IsNotesEditorOpen;
        var textBoxEnabled = textBox.IsEffectivelyEnabled;
        var saveEnabled = Named<Button>(window, "NotesSaveButton").IsEffectivelyEnabled;
        var settled = editor.SaveCommand.IsExecuting.Where(x => !x).Take(1).ToTask();
        pending.SetResult(Result<VoidResult, Error>.Success(VoidResult.Value));
        settled.PumpUntilCompleted();
        Pump(window);

        openDuringSave.Should().BeTrue();
        textBoxEnabled.Should().BeFalse();
        saveEnabled.Should().BeFalse();
        vm.IsNotesEditorOpen.Should().BeFalse();
        window.Close();
    }

    /// <summary>
    /// Creates a minimal FilingsViewModel with all dependencies mocked.
    /// Returns empty filings page by default.
    /// </summary>
    private static FilingsViewModel CreateMinimalFilingsViewModel()
    {
        var getFilings = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
        getFilings.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<FilingsPageResult, Error>.Success(new FilingsPageResult([], 0, 1)));

        return CreateFilingsViewModelWith(getFilings);
    }

    /// <summary>
    /// Creates a FilingsViewModel with a given getFilings handler and all other dependencies mocked.
    /// </summary>
    private static FilingsViewModel CreateFilingsViewModelWith(
        IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>> getFilings,
        Result<VoidResult, Error>? saveNotesAnswer = null,
        Task<Result<VoidResult, Error>>? pendingSave = null)
    {
        var updateNotes = Substitute.For<ICommandHandler<UpdateFilingPaymentNotesCommand, Result<VoidResult, Error>>>();
        updateNotes.HandleAsync(Arg.Any<UpdateFilingPaymentNotesCommand>(), Arg.Any<CancellationToken>())
            .Returns(pendingSave
                ?? Task.FromResult(saveNotesAnswer ?? Result<VoidResult, Error>.Success(VoidResult.Value)));

        var updateStatus = Substitute.For<ICommandHandler<UpdateFilingStatusCommand, Result<VoidResult, Error>>>();

        var updateRef = Substitute.For<ICommandHandler<UpdatePaymentReferenceCommand, Result<VoidResult, Error>>>();
        updateRef.HandleAsync(Arg.Any<UpdatePaymentReferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));

        var deleteFiling = Substitute.For<ICommandHandler<DeleteFilingCommand, Result<VoidResult, Error>>>();
        var exportFiling = Substitute.For<ICommandHandler<ExportFilingCommand, Result<ExportFilingResult, Error>>>();
        var bulkDelete = Substitute.For<ICommandHandler<BulkDeleteFilingsCommand, Result<VoidResult, Error>>>();

        return new FilingsViewModel(
            new FilingsHandlers(
                getFilings,
                updateStatus,
                updateRef,
                deleteFiling,
                exportFiling,
                bulkDelete,
                updateNotes),
            confirmation: DesktopTestDoubles.Confirmation(),
            fileSave: DesktopTestDoubles.FileSave(),
            navigation: Substitute.For<INavigationService>(),
            scheduler: ImmediateSequencer.Instance);
    }

    /// <summary>Creates a sample <see cref="FilingRowDto"/> for test data.</summary>
    private static FilingRowDto MakeFilingRowDto(Guid? id = null) => new(
        id ?? Guid.NewGuid(),
        FilingStatus.Init,
        IncomeType.Dividend,
        "ACME Corp",
        new DateOnly(2025, 4, 30),
        100.00m,
        null);

    private sealed class LocalizerScope : IDisposable
    {
        private readonly Avalonia.Application _app = Avalonia.Application.Current!;
        private readonly object? _previous;

        public LocalizerScope(ILocalizationService localization)
        {
            _previous = _app.Resources["Localizer"];
            _app.Resources["Localizer"] = localization;
        }

        public void Dispose() => _app.Resources["Localizer"] = _previous;
    }

    private static string GetLocalizedText(string key)
    {
        if (Avalonia.Application.Current?.TryGetResource("Localizer",
            Avalonia.Styling.ThemeVariant.Default, out var localizer) == true
            && localizer is Rentier.Desktop.Services.ILocalizationService loc)
            return loc[key];
        return typeof(Rentier.Desktop.Resources.Strings)
            .GetProperty(key, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            ?.GetValue(null) as string ?? $"[{key}]";
    }
}
