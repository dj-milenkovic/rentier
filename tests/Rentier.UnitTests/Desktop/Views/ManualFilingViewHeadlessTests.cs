using System.Globalization;
using ReactiveUI.Primitives.Concurrency;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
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
using Xunit;

namespace Rentier.UnitTests;

/// <summary>
/// Headless UI tests for <see cref="ManualFilingView"/>: the amount fields show the user's
/// number format and an unreadable amount is called out under its field (#262).
/// </summary>
[Trait("Category", "UI")]
public class ManualFilingViewHeadlessTests
{
    private static readonly CultureInfo Serbian = CultureInfo.GetCultureInfo("sr-Latn-RS");

    private static ManualFilingViewModel CreateVm(
        CultureInfo culture, Result<TaxpayerProfileDto?, Error>? profileResult = null)
    {
        var profile = Substitute.For<IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>>>();
        profile.HandleAsync(Arg.Any<GetTaxpayerProfileQuery>(), Arg.Any<CancellationToken>())
            .Returns(profileResult ?? Result<TaxpayerProfileDto?, Error>.Success(null));
        return new ManualFilingViewModel(
            new ManualFilingHandlers(
                Substitute.For<ICommandHandler<CalculateManualFilingCommand, Result<ManualFilingPreviewDto, Error>>>(),
                Substitute.For<ICommandHandler<CreateManualFilingCommand, Result<Guid, Error>>>(),
                profile),
            new ManualFilingServices(
                DesktopTestDoubles.Confirmation(),
                Substitute.For<INavigationService>(),
                NullLogger<ManualFilingViewModel>.Instance),
            ImmediateSequencer.Instance,
            culture: culture);
    }

    private static Window Show(ManualFilingViewModel vm)
    {
        var window = new Window { Content = new ManualFilingView { DataContext = vm }, Width = 800, Height = 900 };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    [AvaloniaFact]
    public void ManualFilingView_SerbianFormatEnglishStyleGross_ShowsFormatErrorUnderField()
    {
        var vm = CreateVm(Serbian);
        var window = Show(vm);

        vm.GrossAmountText = "1234.56";
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var expected = string.Format(Strings.ManualFiling_Error_AmountFormat, "1.234,56");
        window.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible)
            .Select(t => t.Text)
            .Should().Contain(expected);

        window.Close();
    }

    [AvaloniaFact]
    public void ManualFilingView_ValidGross_ShowsNoFormatError()
    {
        var vm = CreateVm(Serbian);
        var window = Show(vm);

        vm.GrossAmountText = "1.234,56";
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var error = string.Format(Strings.ManualFiling_Error_AmountFormat, "1.234,56");
        window.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible)
            .Select(t => t.Text)
            .Should().NotContain(error);

        window.Close();
    }

    [AvaloniaFact]
    public void ManualFilingView_SerbianFormat_AmountPlaceholdersShowSerbianExample()
    {
        var vm = CreateVm(Serbian);
        var window = Show(vm);

        var expected = string.Format(Strings.ManualFiling_Amount_Placeholder, "1.234,56");
        window.GetVisualDescendants().OfType<TextBox>()
            .Count(t => t.PlaceholderText == expected)
            .Should().Be(2);

        window.Close();
    }

    [AvaloniaFact]
    public void ManualFilingView_ProfileLoadFailed_ShowsLoadFailureCallout()
    {
        var failure = Result<TaxpayerProfileDto?, Error>.Failure(new Error(ErrorCodes.INFRASTRUCTURE_ERROR, "disk I/O error"));
        var vm = CreateVm(Serbian, failure);

        var window = Show(vm);
        vm.ProfileSettledAsync().PumpUntilCompleted();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        window.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible)
            .Select(t => t.Text)
            .Should().Contain(Strings.ManualFiling_Error_ProfileLoadFailed);

        window.Close();
    }

    [AvaloniaFact]
    public void ManualFilingView_NoProfile_HidesLoadFailureCallout()
    {
        var vm = CreateVm(Serbian);

        var window = Show(vm);
        vm.ProfileSettledAsync().PumpUntilCompleted();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        window.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible)
            .Select(t => t.Text)
            .Should().Contain(Strings.ManualFiling_Error_NoProfile)
            .And.NotContain(Strings.ManualFiling_Error_ProfileLoadFailed);

        window.Close();
    }
}
