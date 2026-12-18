using ReactiveUI.Primitives;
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
public class ProfileSettingsViewHeadlessTests
{
    [AvaloniaFact]
    public void ProfileSettingsView_WhenCreated_RendersWithoutError()
    {
        var vm = CreateMinimalProfileViewModel();
        var view = new ProfileSettingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };

        window.Show();

        view.Should().NotBeNull();
        window.IsVisible.Should().BeTrue();

        window.Close();
    }

    [AvaloniaFact]
    public void ProfileSettingsView_WhenJmbgIsEmpty_SaveButtonIsDisabled()
    {
        var vm = CreateMinimalProfileViewModel();
        vm.Jmbg = string.Empty;
        vm.FullName = "Test User";
        vm.Address = "Test Address";
        vm.OpstinaCode = "018";

        var view = new ProfileSettingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var saveButton = window.GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(b => b.Command == vm.SaveCommand);

        saveButton.Should().NotBeNull("the Save button should be bound to SaveCommand");
        saveButton!.Command?.CanExecute(saveButton.CommandParameter).Should().BeFalse(
            "JMBG is empty so canSave should be false");

        window.Close();
    }

    [AvaloniaFact]
    public void ProfileSettingsView_WhenRequiredFieldsAreValid_SaveButtonIsEnabled()
    {
        var vm = CreateMinimalProfileViewModel();
        vm.Jmbg = "1234567890123"; // exactly 13 digits
        vm.FullName = "Test User";
        vm.Address = "Test Address";
        vm.OpstinaCode = "018";

        var view = new ProfileSettingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var saveButton = window.GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(b => b.Command == vm.SaveCommand);

        saveButton.Should().NotBeNull();
        saveButton!.IsEnabled.Should().BeTrue();

        window.Close();
    }

    [AvaloniaFact]
    public void ProfileSettingsView_WhenJmbgHasInvalidLength_SaveButtonIsDisabled()
    {
        var vm = CreateMinimalProfileViewModel();
        vm.Jmbg = "018";
        vm.FullName = "Test User";
        vm.Address = "Test Address";
        vm.OpstinaCode = "018";

        var view = new ProfileSettingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var saveButton = window.GetVisualDescendants()
            .OfType<Button>()
            .FirstOrDefault(b => b.Command == vm.SaveCommand);

        saveButton.Should().NotBeNull("the Save button should be bound to SaveCommand");
        saveButton!.Command?.CanExecute(saveButton.CommandParameter).Should().BeFalse(
            "JMBG has only 5 digits so canSave should be false");

        window.Close();
    }

    [AvaloniaFact]
    public void ProfileSettingsView_WhenLoadSucceeds_FieldsArePopulated()
    {
        var expectedProfile = new TaxpayerProfileDto(
            Guid.NewGuid(),
            "1234567890123",
            "Test User",
            "Test Address",
            "018",
            null,
            null);

        var getHandler = Substitute.For<IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>>>();
        getHandler.HandleAsync(Arg.Any<GetTaxpayerProfileQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<TaxpayerProfileDto?, Error>.Success(expectedProfile));

        var vm = CreateMinimalProfileViewModel(getHandler: getHandler);

        using var activation = vm.Activator.Activate();
        Dispatcher.UIThread.RunJobs();

        vm.Jmbg.Should().Be("1234567890123");
        vm.FullName.Should().Be("Test User");
    }

    [AvaloniaFact]
    public void ProfileSettingsView_WhenIsLoading_ProgressBarIsVisible()
    {
        var tcs = new TaskCompletionSource<Result<VoidResult, Error>>();
        var saveHandler = Substitute.For<ICommandHandler<SaveTaxpayerProfileCommand, Result<VoidResult, Error>>>();
        saveHandler.HandleAsync(Arg.Any<SaveTaxpayerProfileCommand>(), Arg.Any<CancellationToken>())
            .Returns(_ => tcs.Task);

        var vm = CreateMinimalProfileViewModel(saveHandler: saveHandler);

        using var activation = vm.Activator.Activate();

        vm.Jmbg = "1234567890123";
        vm.FullName = "Test User";
        vm.Address = "Test Address";
        vm.OpstinaCode = "018";

        var view = new ProfileSettingsView { DataContext = vm };
        var window = new Window { Content = view, Width = 800, Height = 600 };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        vm.SaveCommand.Execute().Subscribe();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        var progressBar = window.GetVisualDescendants().OfType<ProgressBar>().First();
        progressBar.IsVisible.Should().BeTrue();

        tcs.TrySetResult(Result<VoidResult, Error>.Failure(Error.Infrastructure("test cleanup")));
        window.Close();
    }

    private static ProfileSettingsViewModel CreateMinimalProfileViewModel(
        ICommandHandler<SaveTaxpayerProfileCommand, Result<VoidResult, Error>>? saveHandler = null,
        IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>>? getHandler = null)
    {
        saveHandler ??= Substitute.For<ICommandHandler<SaveTaxpayerProfileCommand, Result<VoidResult, Error>>>();

        if (getHandler == null)
        {
            getHandler = Substitute.For<IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>>>();
            getHandler.HandleAsync(Arg.Any<GetTaxpayerProfileQuery>(), Arg.Any<CancellationToken>())
                .Returns(Result<TaxpayerProfileDto?, Error>.Success(null));
        }

        return new ProfileSettingsViewModel(saveHandler, getHandler);
    }
}
