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
using ReactiveUI.Primitives.Signals;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.Interfaces;
using Rentier.Desktop.Services;
using Rentier.Desktop.ViewModels;
using Rentier.Desktop.Views;
using Xunit;

namespace Rentier.UnitTests;

/// <summary>Headless tests for the Language radios of <see cref="AppearanceSettingsView"/>.</summary>
[Trait("Category", "UI")]
public class AppearanceSettingsViewHeadlessTests
{
    private static Window ShowWithApplyFailingForEnglish()
    {
        var themeService = Substitute.For<IThemeService>();
        themeService.GetPreference().Returns(ThemePreference.System);

        var localization = Substitute.For<ILocalizationService>();
        localization.CurrentCultureCode.Returns("sr-Latn");
        localization.CultureChanged.Returns(Signal.Never<string>());
        localization[Arg.Any<string>()].Returns(call => call.Arg<string>());
        localization.When(x => x.SetCulture("en")).Do(_ => throw new InvalidOperationException("bad culture"));

        var handler = Substitute.For<ICommandHandler<SetUserPreferenceCommand, Result<VoidResult, Error>>>();
        handler.HandleAsync(Arg.Any<SetUserPreferenceCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<VoidResult, Error>.Success(VoidResult.Value));

        var vm = new AppearanceSettingsViewModel(
            themeService, localization, handler, DesktopTestDoubles.RegionFormat(), ImmediateSequencer.Instance);
        var window = new Window { Content = new AppearanceSettingsView { DataContext = vm }, Width = 800, Height = 600 };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static RadioButton Radio(Window window, string label) =>
        window.GetVisualDescendants().OfType<RadioButton>().First(r => Equals(r.Content, label));

    private static void Click(Window window, Control control)
    {
        var topLeft = control.TranslatePoint(new Point(0, 0), window)!.Value;
        var center = new Point(topLeft.X + control.Bounds.Width / 2, topLeft.Y + control.Bounds.Height / 2);
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void LanguageRadio_ClickFailsToApply_RechecksAppliedLanguageRadio()
    {
        var window = ShowWithApplyFailingForEnglish();

        Click(window, Radio(window, "English"));
        var isChecked = Radio(window, "Srpski").IsChecked;

        window.Close();

        isChecked.Should().BeTrue();
    }

    [AvaloniaFact]
    public void LanguageError_Shown_IsAPoliteLiveRegion()
    {
        var window = ShowWithApplyFailingForEnglish();

        Click(window, Radio(window, "English"));
        var error = window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "Language_ApplyFailed");
        var liveSetting = AutomationProperties.GetLiveSetting(error);

        window.Close();

        liveSetting.Should().Be(AutomationLiveSetting.Polite);
    }

    [AvaloniaFact]
    public void LanguageRadio_ClickFailsToApply_UnchecksClickedRadio()
    {
        var window = ShowWithApplyFailingForEnglish();

        Click(window, Radio(window, "English"));
        var isChecked = Radio(window, "English").IsChecked;

        window.Close();

        isChecked.Should().BeFalse();
    }
}
