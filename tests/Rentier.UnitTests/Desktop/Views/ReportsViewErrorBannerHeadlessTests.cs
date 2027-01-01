using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using NSubstitute;
using ReactiveUI.Primitives.Concurrency;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Desktop.Services;
using Rentier.Desktop.ViewModels;
using Rentier.Desktop.Views;
using Xunit;

namespace Rentier.UnitTests;

/// <summary>
/// The Reports error banner shows a long import rejection in full and keeps Dismiss in reach. 780 is
/// the width left for the page in the smallest main window (1000 minus the 220 sidebar).
/// </summary>
[Trait("Category", "UI")]
public class ReportsViewErrorBannerHeadlessTests
{
    private const double SMALLEST_PAGE_WIDTH = 780;
    private const double NORMAL_PAGE_WIDTH = 1200;

    private static ILocalizationService UseCulture(string code)
    {
        var localizer = (ILocalizationService)Avalonia.Application.Current!.Resources["Localizer"]!;
        localizer.SetCulture(code);
        return localizer;
    }

    private static ReportsViewModel CreateVmWithRejectedImport(ILocalizationService localization)
    {
        var getReports = Substitute.For<IQueryHandler<GetReportsQuery, Result<ReportsPageResult, Error>>>();
        getReports.HandleAsync(Arg.Any<GetReportsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<ReportsPageResult, Error>.Success(new ReportsPageResult([], 0, 1)));
        var importReport = Substitute.For<ICommandHandler<ImportReportCommand, Result<Guid, Error>>>();
        importReport.HandleAsync(Arg.Any<ImportReportCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<Guid, Error>.Failure(new Error(ErrorCodes.REPORT_PROCESS_ACCOUNT_MISSING, "raw")));

        return new ReportsViewModel(
            new ReportsHandlers(
                getReports,
                importReport,
                Substitute.For<ICommandHandler<DeleteReportCommand, Result<VoidResult, Error>>>(),
                Substitute.For<ICommandHandler<BulkDeleteReportsCommand, Result<VoidResult, Error>>>(),
                Substitute.For<IQueryHandler<GetReportAttachmentQuery, Result<ReportAttachmentDto, Error>>>()),
            DesktopTestDoubles.Confirmation(),
            DesktopTestDoubles.ImportDialog(new ReportImportSelection(Guid.NewGuid(), "statement.csv", [1])),
            DesktopTestDoubles.FileSave(),
            Substitute.For<INavigationService>(),
            ImmediateSequencer.Instance,
            localization);
    }

    /// <summary>Shows the page after a rejected import and hands the banner's text and Dismiss button to the check.</summary>
    private static async Task WithBannerAsync(
        string culture, double width, Action<Window, ReportsViewModel, TextBlock, Button> check)
    {
        try
        {
            var vm = CreateVmWithRejectedImport(UseCulture(culture));
            var window = new Window { Content = new ReportsView { DataContext = vm }, Width = width, Height = 600 };
            window.Show();
            using var activation = vm.ActivateAndPump();
            await vm.ImportCommand.RunAsync();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            var descendants = window.GetVisualDescendants().ToList();
            check(
                window,
                vm,
                descendants.OfType<TextBlock>().Single(t => !string.IsNullOrEmpty(t.Text) && t.Text == vm.ErrorMessage),
                descendants.OfType<Button>().Single(b => b.Command == vm.ClearErrorCommand));

            window.Close();
        }
        finally
        {
            UseCulture("en");
        }
    }

    private static Rect BoundsIn(Window window, Visual visual)
        => new(visual.TranslatePoint(default, window)!.Value, visual.Bounds.Size);

    [AvaloniaFact]
    public Task ErrorBanner_Message_IsAnAssertiveLiveRegion()
        => WithBannerAsync("en", NORMAL_PAGE_WIDTH, (_, _, text, _) =>
            AutomationProperties.GetLiveSetting(text).Should().Be(AutomationLiveSetting.Assertive));

    [AvaloniaTheory]
    [InlineData("en", "Dismiss")]
    [InlineData("sr-Latn", "Zatvori")]
    public Task ErrorBanner_DismissButton_HasLocalizedAutomationName(string culture, string expected)
        => WithBannerAsync(culture, NORMAL_PAGE_WIDTH, (_, _, _, dismiss) =>
            AutomationProperties.GetName(dismiss).Should().Be(expected));

    [AvaloniaTheory]
    [InlineData("en", NORMAL_PAGE_WIDTH)]
    [InlineData("en", SMALLEST_PAGE_WIDTH)]
    [InlineData("sr-Latn", NORMAL_PAGE_WIDTH)]
    [InlineData("sr-Latn", SMALLEST_PAGE_WIDTH)]
    public Task ErrorBanner_LongRejection_WrapsInsideWindow(string culture, double width)
        => WithBannerAsync(culture, width, (window, _, text, dismiss) =>
        {
            var page = new Rect(window.ClientSize);
            page.Contains(BoundsIn(window, text)).Should().BeTrue();
            text.TextLayout.TextLines.Should().HaveCountGreaterThan(1);
            text.TextLayout.TextLines.Should().OnlyContain(line => line.Width <= text.Bounds.Width);
            BoundsIn(window, text).Intersects(BoundsIn(window, dismiss)).Should().BeFalse();
        });

    [AvaloniaTheory]
    [InlineData("en", NORMAL_PAGE_WIDTH)]
    [InlineData("en", SMALLEST_PAGE_WIDTH)]
    [InlineData("sr-Latn", NORMAL_PAGE_WIDTH)]
    [InlineData("sr-Latn", SMALLEST_PAGE_WIDTH)]
    public Task ErrorBanner_LongRejection_KeepsDismissInsideWindow(string culture, double width)
        => WithBannerAsync(culture, width, (window, _, _, dismiss) =>
        {
            dismiss.IsEffectivelyVisible.Should().BeTrue();
            new Rect(window.ClientSize).Contains(BoundsIn(window, dismiss)).Should().BeTrue();
        });

    [AvaloniaTheory]
    [InlineData("en", NORMAL_PAGE_WIDTH)]
    [InlineData("en", SMALLEST_PAGE_WIDTH)]
    [InlineData("sr-Latn", NORMAL_PAGE_WIDTH)]
    [InlineData("sr-Latn", SMALLEST_PAGE_WIDTH)]
    public Task ErrorBanner_TabToDismissAndPressSpace_ClearsError(string culture, double width)
        => WithBannerAsync(culture, width, (window, vm, _, dismiss) =>
        {
            var focusable = window.GetVisualDescendants().OfType<InputElement>().Count(e => e.Focusable);
            for (var presses = 0; presses < focusable && !dismiss.IsFocused; presses++)
                window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            dismiss.IsFocused.Should().BeTrue();

            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            vm.ErrorMessage.Should().BeNull();
        });
}
