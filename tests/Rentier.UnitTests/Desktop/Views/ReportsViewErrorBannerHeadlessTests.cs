using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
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

    private static ReportsViewModel CreateVmWithRejectedImport(
        ILocalizationService localization,
        string errorCode = ErrorCodes.REPORT_PROCESS_ACCOUNT_MISSING,
        string fileName = "statement.csv")
    {
        var getReports = Substitute.For<IQueryHandler<GetReportsQuery, Result<ReportsPageResult, Error>>>();
        getReports.HandleAsync(Arg.Any<GetReportsQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<ReportsPageResult, Error>.Success(new ReportsPageResult([], 0, 1)));
        var importReport = Substitute.For<ICommandHandler<ImportReportCommand, Result<Guid, Error>>>();
        importReport.HandleAsync(Arg.Any<ImportReportCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<Guid, Error>.Failure(new Error(errorCode, "raw")));

        return new ReportsViewModel(
            new ReportsHandlers(
                getReports,
                importReport,
                Substitute.For<ICommandHandler<DeleteReportCommand, Result<VoidResult, Error>>>(),
                Substitute.For<ICommandHandler<BulkDeleteReportsCommand, Result<VoidResult, Error>>>(),
                Substitute.For<IQueryHandler<GetReportAttachmentQuery, Result<ReportAttachmentDto, Error>>>()),
            DesktopTestDoubles.Confirmation(),
            DesktopTestDoubles.ImportDialog(new ReportImportSelection(Guid.NewGuid(), fileName, [1])),
            DesktopTestDoubles.FileSave(),
            Substitute.For<INavigationService>(),
            ImmediateSequencer.Instance,
            localization);
    }

    /// <summary>Shows the page after a rejected import and hands the banner's text and Dismiss button to the check.</summary>
    private static async Task WithBannerAsync(
        string culture,
        double width,
        Action<Window, ReportsViewModel, TextBlock, Button> check,
        string errorCode = ErrorCodes.REPORT_PROCESS_ACCOUNT_MISSING,
        string fileName = "statement.csv")
    {
        try
        {
            var vm = CreateVmWithRejectedImport(UseCulture(culture), errorCode, fileName);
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

    /// <summary>
    /// A live region is announced when the name of an element already in the automation tree changes,
    /// so the message must be there, without taking space, before the first error.
    /// </summary>
    [AvaloniaFact]
    public async Task ErrorBanner_FirstError_ChangesNameOfElementAlreadyInAutomationTree()
    {
        var vm = CreateVmWithRejectedImport(UseCulture("en"));
        var window = new Window { Content = new ReportsView { DataContext = vm }, Width = NORMAL_PAGE_WIDTH, Height = 600 };
        window.Show();
        using var activation = vm.ActivateAndPump();
        window.UpdateLayout();
        var text = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "ErrorText");
        var peer = ControlAutomationPeer.CreatePeerForElement(text);
        var announced = new List<string?>();
        peer.PropertyChanged += (_, e) =>
        {
            if (e.Property == AutomationElementIdentifiers.NameProperty)
                announced.Add(e.NewValue as string);
        };
        var inTreeBefore = PeersUnder(ControlAutomationPeer.CreatePeerForElement(window)).Contains(peer);
        var heightBefore = text.Bounds.Height;

        await vm.ImportCommand.RunAsync();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        inTreeBefore.Should().BeTrue();
        heightBefore.Should().Be(0);
        text.Bounds.Height.Should().BeGreaterThan(0);
        announced.Should().ContainSingle().Which.Should().Be(vm.ErrorMessage);
        window.Close();
    }

    private static IEnumerable<AutomationPeer> PeersUnder(AutomationPeer peer)
        => peer.GetChildren().SelectMany(child => PeersUnder(child).Prepend(child));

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

    private const string DOWNLOADED_NAME = "Interactive_Brokers_2024-01-15_3f5c9a5b.csv";

    private static readonly string LongName = new string('a', 96) + ".csv";

    public static TheoryData<string, string> DuplicateReportCases => new()
    {
        { "en", DOWNLOADED_NAME },
        { "en", LongName },
        { "sr-Latn", DOWNLOADED_NAME },
        { "sr-Latn", LongName },
    };

    [AvaloniaTheory]
    [MemberData(nameof(DuplicateReportCases))]
    public Task ErrorBanner_DuplicateReport_ShowsWholeMessageInsideWindow(string culture, string fileName)
        => WithBannerAsync(culture, SMALLEST_PAGE_WIDTH, (window, vm, text, _) =>
        {
            vm.ErrorMessage.Should().Contain(fileName);
            new Rect(window.ClientSize).Contains(BoundsIn(window, text)).Should().BeTrue();
            text.TextLayout.TextLines.Should().OnlyContain(line => line.Width <= text.Bounds.Width);
            text.TextLayout.TextLines.Sum(line => line.Length).Should().BeGreaterThanOrEqualTo(vm.ErrorMessage!.Length);
            text.TextLayout.Height.Should().BeLessThanOrEqualTo(text.Bounds.Height);
        }, ErrorCodes.REPORT_IMPORT_DUPLICATE, fileName);

    [AvaloniaTheory]
    [MemberData(nameof(DuplicateReportCases))]
    public Task ErrorBanner_DuplicateReport_KeepsDismissInsideWindow(string culture, string fileName)
        => WithBannerAsync(culture, SMALLEST_PAGE_WIDTH, (window, _, text, dismiss) =>
        {
            dismiss.IsEffectivelyVisible.Should().BeTrue();
            new Rect(window.ClientSize).Contains(BoundsIn(window, dismiss)).Should().BeTrue();
            BoundsIn(window, text).Intersects(BoundsIn(window, dismiss)).Should().BeFalse();
        }, ErrorCodes.REPORT_IMPORT_DUPLICATE, fileName);
}
