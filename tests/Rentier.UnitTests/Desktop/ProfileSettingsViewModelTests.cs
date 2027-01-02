using Rentier.Tests.Common.Async;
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
using Xunit;

namespace Rentier.UnitTests.Desktop;

public class ProfileSettingsViewModelTests
{
    private static IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>> MockGetHandler(
        TaxpayerProfileDto? dto = null)
    {
        var mock = Substitute.For<IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>>>();
        mock.HandleAsync(Arg.Any<GetTaxpayerProfileQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<TaxpayerProfileDto?, Error>.Success(dto));
        return mock;
    }

    private static ICommandHandler<SaveTaxpayerProfileCommand, Result<VoidResult, Error>> MockSaveHandler(
        bool success = true,
        string? errorMessage = null)
    {
        var mock = Substitute.For<ICommandHandler<SaveTaxpayerProfileCommand, Result<VoidResult, Error>>>();
        mock.HandleAsync(Arg.Any<SaveTaxpayerProfileCommand>(), Arg.Any<CancellationToken>())
            .Returns(success
                ? Result<VoidResult, Error>.Success(VoidResult.Value)
                : Result<VoidResult, Error>.Failure(new Error("DOMAIN_ERROR", errorMessage ?? "Save failed")));
        return mock;
    }

    private static ProfileSettingsViewModel CreateVm(
        ICommandHandler<SaveTaxpayerProfileCommand, Result<VoidResult, Error>>? saveHandler = null,
        IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>>? getHandler = null)
    {
        return new ProfileSettingsViewModel(
            saveHandler ?? MockSaveHandler(),
            getHandler ?? MockGetHandler());
    }

    /// <summary>
    /// Activation loads the profile in the background. The load has finished once the query was
    /// sent and IsLoading is false again (it is set before the query and cleared after the fields).
    /// </summary>
    private static Task WaitForLoadAsync(
        ProfileSettingsViewModel vm,
        IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>> getHandler) =>
        Eventually.UntilAsync(
            () => getHandler.ReceivedCalls().Any() && !vm.IsLoading,
            "the profile load to finish",
            cancellationToken: TestContext.Current.CancellationToken);

    [Fact]
    public void Constructor_InitializesWithEmptyFieldsAndNoError()
    {
        var vm = CreateVm();

        vm.Jmbg.Should().BeEmpty();
        vm.FullName.Should().BeEmpty();
        vm.Address.Should().BeEmpty();
        vm.OpstinaCode.Should().BeEmpty();
        vm.PhoneNumber.Should().BeEmpty();
        vm.Email.Should().BeEmpty();
        vm.IsLoading.Should().BeFalse();
        vm.ErrorMessage.Should().BeNull();
        vm.SuccessMessage.Should().BeNull();
    }

    [Fact]
    public async Task OnActivation_LoadsExistingProfile()
    {
        var dto = new TaxpayerProfileDto(
            Id: Guid.NewGuid(),
            Jmbg: "1234567890123",
            FullName: "John Doe",
            Address: "123 Main St",
            OpstinaCode: "018",
            PhoneNumber: "555-1234",
            Email: "john@example.com");

        var getHandler = MockGetHandler(dto);
        var vm = CreateVm(getHandler: getHandler);

        using var _ = vm.Activator.Activate();
        await WaitForLoadAsync(vm, getHandler);

        vm.Jmbg.Should().Be("1234567890123");
        vm.FullName.Should().Be("John Doe");
        vm.Address.Should().Be("123 Main St");
        vm.OpstinaCode.Should().Be("018");
        vm.PhoneNumber.Should().Be("555-1234");
        vm.Email.Should().Be("john@example.com");
    }

    [Fact]
    public async Task OnActivation_WhenNoProfileExists_FieldsRemainEmpty()
    {
        var getHandler = MockGetHandler(null);
        var vm = CreateVm(getHandler: getHandler);

        using var _ = vm.Activator.Activate();
        await WaitForLoadAsync(vm, getHandler);

        vm.Jmbg.Should().BeEmpty();
        vm.FullName.Should().BeEmpty();
        vm.Address.Should().BeEmpty();
        vm.OpstinaCode.Should().BeEmpty();
    }

    [Fact]
    public void SaveCommand_WithValidData_CallsSaveHandlerAndSetsSuccessMessage()
    {
        var saveHandler = MockSaveHandler(success: true);
        var vm = CreateVm(saveHandler: saveHandler);

        vm.Jmbg = "1234567890123";
        vm.FullName = "John Doe";
        vm.Address = "123 Main St";
        vm.OpstinaCode = "018";

        vm.SaveCommand.Execute().Subscribe();

        saveHandler.Received(1).HandleAsync(
            Arg.Is<SaveTaxpayerProfileCommand>(c =>
                c!.Jmbg == "1234567890123" &&
                c.FullName == "John Doe" &&
                c.Address == "123 Main St" &&
                c.OpstinaCode == "018"),
            Arg.Any<CancellationToken>());

        vm.SuccessMessage.Should().NotBeEmpty();
        vm.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public void SaveCommand_WithHandlerFailure_SetsErrorMessage()
    {
        var saveHandler = MockSaveHandler(success: false, errorMessage: "Profile validation failed");
        var vm = CreateVm(saveHandler: saveHandler);

        vm.Jmbg = "1234567890123";
        vm.FullName = "John Doe";
        vm.Address = "123 Main St";
        vm.OpstinaCode = "018";

        vm.SaveCommand.Execute().Subscribe();

        vm.ErrorMessage.Should().Be("Profile validation failed");
        vm.SuccessMessage.Should().BeNull();
    }

    [Fact]
    public async Task SaveCommand_CannotExecute_WhenJmbgIsNotThirteenDigits()
    {
        var vm = CreateVm();
        await vm.LoadAsync(TestContext.Current.CancellationToken);

        vm.Jmbg = "123";
        vm.FullName = "John Doe";
        vm.Address = "123 Main St";
        vm.OpstinaCode = "018";

        bool canExecute = false;
        vm.SaveCommand.CanExecute.Subscribe(x => canExecute = x);

        canExecute.Should().BeFalse();
    }

    [Fact]
    public async Task SaveCommand_CannotExecute_WhenRequiredFieldEmpty()
    {
        var vm = CreateVm();
        await vm.LoadAsync(TestContext.Current.CancellationToken);

        vm.Jmbg = "1234567890123";
        vm.FullName = "";
        vm.Address = "123 Main St";
        vm.OpstinaCode = "018";

        bool canExecute = false;
        vm.SaveCommand.CanExecute.Subscribe(x => canExecute = x);

        canExecute.Should().BeFalse();
    }

    [Fact]
    public async Task SaveCommand_CannotExecute_WhenJmbgContainsNonDigits()
    {
        var vm = CreateVm();
        await vm.LoadAsync(TestContext.Current.CancellationToken);

        vm.Jmbg = "12345678901AB";
        vm.FullName = "John Doe";
        vm.Address = "123 Main St";
        vm.OpstinaCode = "018";

        bool canExecute = false;
        vm.SaveCommand.CanExecute.Subscribe(x => canExecute = x);

        canExecute.Should().BeFalse();
    }

    [Fact]
    public async Task SaveCommand_CanExecute_WhenAllRequiredFieldsValid()
    {
        var vm = CreateVm();
        await vm.LoadAsync(TestContext.Current.CancellationToken);

        vm.Jmbg = "1234567890123";
        vm.FullName = "John Doe";
        vm.Address = "123 Main St";
        vm.OpstinaCode = "018";

        bool canExecute = false;
        vm.SaveCommand.CanExecute.Subscribe(x => canExecute = x);

        canExecute.Should().BeTrue();
    }
    [Fact]
    public async Task LoadAsync_OnFailure_SetsErrorMessage()
    {
        var getHandler = Substitute.For<IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>>>();
        getHandler.HandleAsync(Arg.Any<GetTaxpayerProfileQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<TaxpayerProfileDto?, Error>.Failure(new Error("DB_ERROR", "Profile could not be read")));
        var vm = CreateVm(getHandler: getHandler);

        await vm.LoadAsync(TestContext.Current.CancellationToken);

        vm.ErrorMessage.Should().Be("Profile could not be read");
    }

    [Fact]
    public async Task LoadAsync_AfterFailedSave_ClearsStaleError()
    {
        var vm = CreateVm(saveHandler: MockSaveHandler(success: false, errorMessage: "Save failed"));
        vm.Jmbg = "1234567890123";
        vm.FullName = "John Doe";
        vm.Address = "123 Main St";
        vm.OpstinaCode = "018";
        await vm.SaveCommand.Execute().FirstAsync(TestContext.Current.CancellationToken);

        await vm.LoadAsync(TestContext.Current.CancellationToken);

        vm.ErrorMessage.Should().BeNull();
    }

    private static IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>> FailingThenSucceedingGetHandler()
    {
        var mock = Substitute.For<IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>>>();
        mock.HandleAsync(Arg.Any<GetTaxpayerProfileQuery>(), Arg.Any<CancellationToken>())
            .Returns(
                Result<TaxpayerProfileDto?, Error>.Failure(new Error("DB_ERROR", "Profile could not be read")),
                Result<TaxpayerProfileDto?, Error>.Success(null));
        return mock;
    }

    private static void FillRequiredFields(ProfileSettingsViewModel vm)
    {
        vm.Jmbg = "1234567890123";
        vm.FullName = "John Doe";
        vm.Address = "123 Main St";
        vm.OpstinaCode = "018";
    }

    private static bool CanSave(ProfileSettingsViewModel vm)
    {
        var canExecute = false;
        using var _ = vm.SaveCommand.CanExecute.Subscribe(x => canExecute = x);
        return canExecute;
    }

    [Fact]
    public async Task LoadAsync_RepositoryThrows_ShowsError()
    {
        var repository = Substitute.For<ITaxpayerProfileRepository>();
        repository.GetAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("Database is locked"));
        var vm = CreateVm(getHandler: new GetTaxpayerProfileQueryHandler(
            repository, NullLogger<GetTaxpayerProfileQueryHandler>.Instance));

        await vm.LoadAsync(TestContext.Current.CancellationToken);

        vm.ErrorMessage.Should().Be("Database is locked");
    }

    [Fact]
    public async Task LoadAsync_Fails_BlocksSaveEvenWithValidFields()
    {
        var vm = CreateVm(getHandler: FailingThenSucceedingGetHandler());
        await vm.LoadAsync(TestContext.Current.CancellationToken);

        FillRequiredFields(vm);

        CanSave(vm).Should().BeFalse();
    }

    [Fact]
    public async Task LoadAsync_NoProfileYet_AllowsSave()
    {
        var vm = CreateVm();
        await vm.LoadAsync(TestContext.Current.CancellationToken);

        FillRequiredFields(vm);

        CanSave(vm).Should().BeTrue();
    }

    [Fact]
    public async Task LoadAsync_SucceedsAfterFailure_AllowsSave()
    {
        var vm = CreateVm(getHandler: FailingThenSucceedingGetHandler());
        await vm.LoadAsync(TestContext.Current.CancellationToken);
        FillRequiredFields(vm);

        await vm.LoadAsync(TestContext.Current.CancellationToken);

        CanSave(vm).Should().BeTrue();
    }

    [Fact]
    public async Task LoadAsync_FailsAfterSuccess_BlocksSave()
    {
        var getHandler = MockGetHandler();
        var vm = CreateVm(getHandler: getHandler);
        await vm.LoadAsync(TestContext.Current.CancellationToken);
        FillRequiredFields(vm);
        getHandler.HandleAsync(Arg.Any<GetTaxpayerProfileQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<TaxpayerProfileDto?, Error>.Failure(new Error("DB_ERROR", "Profile could not be read")));

        await vm.LoadAsync(TestContext.Current.CancellationToken);

        CanSave(vm).Should().BeFalse();
    }
}
