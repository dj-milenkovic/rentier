using ReactiveUI.Primitives.Concurrency;
using ReactiveUI.Primitives;
using ReactiveUI.Primitives.Signals;
using System.Globalization;
using System.Threading.Channels;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using ReactiveUI;
using Rentier.Application.Commands;
using Rentier.Application.Common;
using Rentier.Application.DTOs;
using Rentier.Application.Interfaces;
using Rentier.Application.Queries;
using Rentier.Desktop.Logging;
using Rentier.Desktop.Resources;
using Rentier.Desktop.Services;
using Rentier.Desktop.ViewModels;
using Rentier.Domain.Enums;
using Rentier.Tests.Common.Fakes;
using Rentier.Tests.Common.Globalization;
using Rentier.UnitTests.Desktop.Logging;
using Serilog;
using Serilog.Core;
using Serilog.Extensions.Logging;
using Xunit;

namespace Rentier.UnitTests;

public class ManualFilingViewModelTests
{
    private static readonly Guid ProfileId = Guid.NewGuid();
    private static readonly DateOnly TestDate = new(2024, 6, 17);

    private static TaxpayerProfileDto MakeProfileDto()
        => new TaxpayerProfileDto(ProfileId, "1234567890123", "Test User", "Test Address", "00001", null, null);

    private static ICommandHandler<CalculateManualFilingCommand, Result<ManualFilingPreviewDto, Error>>
        MockCalculateHandler(ManualFilingPreviewDto? dto = null)
    {
        var h = Substitute.For<ICommandHandler<CalculateManualFilingCommand, Result<ManualFilingPreviewDto, Error>>>();
        h.HandleAsync(Arg.Any<CalculateManualFilingCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<ManualFilingPreviewDto, Error>.Success(
                dto ?? MakePreviewDto()));
        return h;
    }

    private static ICommandHandler<CreateManualFilingCommand, Result<Guid, Error>>
        MockCreateHandler(bool success = true)
    {
        var h = Substitute.For<ICommandHandler<CreateManualFilingCommand, Result<Guid, Error>>>();
        h.HandleAsync(Arg.Any<CreateManualFilingCommand>(), Arg.Any<CancellationToken>())
            .Returns(success
                ? Result<Guid, Error>.Success(Guid.NewGuid())
                : Result<Guid, Error>.Failure(new Error("FILING_CREATE_DUPLICATE", "A filing with the same details already exists")));
        return h;
    }

    private static IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>>
        MockProfileQueryHandler(TaxpayerProfileDto? dto = null)
    {
        var h = Substitute.For<IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>>>();
        h.HandleAsync(Arg.Any<GetTaxpayerProfileQuery>(), Arg.Any<CancellationToken>())
            .Returns(Result<TaxpayerProfileDto?, Error>.Success(dto ?? MakeProfileDto()));
        return h;
    }

    private static IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>>
        ProfileQueryAnswering(Task<Result<TaxpayerProfileDto?, Error>> answer)
    {
        var h = Substitute.For<IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>>>();
        h.HandleAsync(Arg.Any<GetTaxpayerProfileQuery>(), Arg.Any<CancellationToken>()).Returns(answer);
        return h;
    }

    private static IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>> NoProfile() =>
        ProfileQueryAnswering(Task.FromResult(Result<TaxpayerProfileDto?, Error>.Success(null)));

    private static IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>> ProfileQueryFailing() =>
        ProfileQueryAnswering(Task.FromResult(Result<TaxpayerProfileDto?, Error>.Failure(
            new Error(ErrorCodes.INFRASTRUCTURE_ERROR, "jmbg 1234567890123"))));

    private static IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>> ProfileQueryThrowing(
        Exception? exception = null) =>
        ProfileQueryAnswering(Task.FromException<Result<TaxpayerProfileDto?, Error>>(
            exception ?? new InvalidOperationException("jmbg 1234567890123")));

    private static ManualFilingPreviewDto MakePreviewDto()
        => new ManualFilingPreviewDto(
            GrossIncomeRsd: 10850.00m,
            WhtPaidRsd: 1627.50m,
            GrossTaxPayableRsd: 1627.50m,
            TaxPayableRsd: 0.00m,
            FilingDeadline: new DateOnly(2024, 7, 17),
            ExchangeRateValue: 108.50m,
            ExchangeRateSourceDate: TestDate,
            ExchangeRateSourceType: ExchangeRateSourceType.Exact);

    /// <summary>Creates the page and activates it, as navigation does, so the taxpayer profile is loaded.</summary>
    private static ManualFilingViewModel CreateVm(
        ICommandHandler<CalculateManualFilingCommand, Result<ManualFilingPreviewDto, Error>>? calcHandler = null,
        ICommandHandler<CreateManualFilingCommand, Result<Guid, Error>>? createHandler = null,
        IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>>? profileQueryHandler = null,
        INavigationService? navigation = null,
        IConfirmationService? confirmation = null,
        CultureInfo? culture = null,
        ILocalizationService? localization = null,
        ILogger<ManualFilingViewModel>? logger = null)
    {
        var vm = CreateInactiveVm(
            calcHandler, createHandler, profileQueryHandler, navigation, confirmation, culture, localization, logger);
        vm.ActivateAndLoadProfile();
        return vm;
    }

    private static ManualFilingViewModel CreateInactiveVm(
        ICommandHandler<CalculateManualFilingCommand, Result<ManualFilingPreviewDto, Error>>? calcHandler = null,
        ICommandHandler<CreateManualFilingCommand, Result<Guid, Error>>? createHandler = null,
        IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>>? profileQueryHandler = null,
        INavigationService? navigation = null,
        IConfirmationService? confirmation = null,
        CultureInfo? culture = null,
        ILocalizationService? localization = null,
        ILogger<ManualFilingViewModel>? logger = null) =>
        new ManualFilingViewModel(
            new ManualFilingHandlers(
                calcHandler ?? MockCalculateHandler(),
                createHandler ?? MockCreateHandler(),
                profileQueryHandler ?? MockProfileQueryHandler()),
            new ManualFilingServices(
                confirmation ?? DesktopTestDoubles.Confirmation(),
                navigation ?? Substitute.For<INavigationService>(),
                logger ?? NullLogger<ManualFilingViewModel>.Instance),
            ImmediateSequencer.Instance,
            localization,
            culture: culture ?? CultureInfo.GetCultureInfo("en-US"));

    private static ManualFilingViewModel CreateFilledVm(
        ICommandHandler<CalculateManualFilingCommand, Result<ManualFilingPreviewDto, Error>>? calcHandler = null,
        ICommandHandler<CreateManualFilingCommand, Result<Guid, Error>>? createHandler = null,
        IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>>? profileQueryHandler = null,
        INavigationService? navigation = null,
        IConfirmationService? confirmation = null,
        CultureInfo? culture = null)
    {
        var vm = CreateVm(calcHandler, createHandler, profileQueryHandler, navigation, confirmation, culture);
        vm.Ticker = "AAPL";
        vm.IncomeDate = new DateTimeOffset(TestDate.ToDateTime(TimeOnly.MinValue));
        var amountCulture = culture ?? CultureInfo.GetCultureInfo("en-US");
        vm.GrossAmountText = 100m.ToString("F2", amountCulture);
        vm.NetReceivedText = 85m.ToString("F2", amountCulture);
        return vm;
    }

    [Fact]
    public void IncomeDateMaxYear_FixedClock_IsEndOfCurrentYear()
    {
        var vm = new ManualFilingViewModel(
            new ManualFilingHandlers(MockCalculateHandler(), MockCreateHandler(), MockProfileQueryHandler()),
            new ManualFilingServices(
                DesktopTestDoubles.Confirmation(),
                Substitute.For<INavigationService>(),
                NullLogger<ManualFilingViewModel>.Instance),
            ImmediateSequencer.Instance, timeProvider: TestClock.Provider());

        vm.IncomeDateMaxYear.Should().Be(new DateTimeOffset(TestClock.TODAY.Year, 12, 31, 0, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public void Constructor_InitialState_PreviewIsNull()
    {
        var vm = CreateVm();
        vm.Preview.Should().BeNull();
    }

    [Fact]
    public void Constructor_InitialState_ErrorMessageIsNull()
    {
        var vm = CreateVm();
        vm.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public void Constructor_InitialState_IsLoadingIsFalse()
    {
        var vm = CreateVm();
        vm.IsLoading.Should().BeFalse();
    }

    [Fact]
    public void Constructor_InitialState_SaveCommandCannotExecute()
    {
        var vm = CreateVm();
        bool canSave = false;
        vm.SaveCommand.CanExecute.Subscribe(x => canSave = x);

        canSave.Should().BeFalse();
    }

    [Fact]
    public void Constructor_EmptyTicker_CalculateCommandCannotExecute()
    {
        var vm = CreateVm();
        bool canCalc = true;
        vm.CalculateCommand.CanExecute.Subscribe(x => canCalc = x);
        canCalc.Should().BeFalse();
    }

    [Fact]
    public async Task CalculateCommand_Execute_SetsPreviewOnSuccess()
    {
        var vm = CreateFilledVm();

        await vm.CalculateCommand.Execute();

        vm.Preview.Should().NotBeNull();
    }

    [Fact]
    public async Task CalculateCommand_Execute_EnablesSaveCommand()
    {
        var vm = CreateFilledVm();
        bool canSave = false;

        await vm.CalculateCommand.Execute();
        vm.SaveCommand.CanExecute.Subscribe(x => canSave = x);

        canSave.Should().BeTrue();
    }

    [Fact]
    public async Task CalculateCommand_Execute_PreviewHasAllFields()
    {
        var dto = MakePreviewDto();
        var vm = CreateFilledVm(calcHandler: MockCalculateHandler(dto));

        await vm.CalculateCommand.Execute();

        vm.Preview.Should().NotBeNull();
        vm.Preview!.GrossIncomeRsd.Should().Be(dto.GrossIncomeRsd);
        vm.Preview.WhtPaidRsd.Should().Be(dto.WhtPaidRsd);
        vm.Preview.GrossTaxPayableRsd.Should().Be(dto.GrossTaxPayableRsd);
        vm.Preview.TaxPayableRsd.Should().Be(dto.TaxPayableRsd);
        vm.Preview.FilingDeadline.Should().Be(dto.FilingDeadline);
        vm.Preview.ExchangeRateValue.Should().Be(dto.ExchangeRateValue);
        vm.Preview.ExchangeRateSourceDate.Should().Be(dto.ExchangeRateSourceDate);
        vm.Preview.ExchangeRateSourceType.Should().Be(dto.ExchangeRateSourceType);
    }

    [Fact]
    public async Task CalculateCommand_Execute_SetsIsLoadingDuringExecution()
    {
        var loadingStates = new List<bool>();
        var tcs = new TaskCompletionSource<Result<ManualFilingPreviewDto, Error>>();
        var calcHandler = Substitute.For<ICommandHandler<CalculateManualFilingCommand, Result<ManualFilingPreviewDto, Error>>>();
        calcHandler.HandleAsync(Arg.Any<CalculateManualFilingCommand>(), Arg.Any<CancellationToken>())
            .Returns(_ => tcs.Task);

        var vm = CreateFilledVm(calcHandler: calcHandler);
        vm.WhenAnyValue(x => x.IsLoading).Subscribe(v => loadingStates.Add(v));

        var execTask = vm.CalculateCommand.Execute().ToTask(TestContext.Current.CancellationToken);
        tcs.SetResult(Result<ManualFilingPreviewDto, Error>.Success(MakePreviewDto()));
        await execTask;

        loadingStates.Should().Contain(true);
        vm.IsLoading.Should().BeFalse();
    }

    [Fact]
    public async Task CalculateCommand_HandlerReturnsError_SetsErrorMessage()
    {
        var calcHandler = Substitute.For<ICommandHandler<CalculateManualFilingCommand, Result<ManualFilingPreviewDto, Error>>>();
        calcHandler.HandleAsync(Arg.Any<CalculateManualFilingCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<ManualFilingPreviewDto, Error>.Failure(new Error("RATE_NOT_FOUND", "No rate available")));

        var vm = CreateFilledVm(calcHandler: calcHandler);

        await vm.CalculateCommand.Execute();

        vm.ErrorMessage.Should().Be("No rate available");
        vm.Preview.Should().BeNull();
    }

    [Fact]
    public async Task SaveCommand_Execute_NavigatesBackToAllFilings()
    {
        var navigation = Substitute.For<INavigationService>();
        var vm = CreateFilledVm(navigation: navigation);

        await vm.CalculateCommand.Execute();
        await vm.SaveCommand.Execute();

        navigation.Received(1).NavigateToFilings(null);
    }

    [Fact]
    public async Task SaveCommand_Execute_CallsCreateHandler()
    {
        var createHandler = MockCreateHandler(success: true);
        var vm = CreateFilledVm(createHandler: createHandler);

        await vm.CalculateCommand.Execute();
        await vm.SaveCommand.Execute();

        await createHandler.Received(1).HandleAsync(
            Arg.Any<CreateManualFilingCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SaveCommand_DuplicateError_SetsErrorMessageAndNoNavigation()
    {
        var navigation = Substitute.For<INavigationService>();
        var createHandler = MockCreateHandler(success: false);
        var vm = CreateFilledVm(
            createHandler: createHandler,
            navigation: navigation);

        await vm.CalculateCommand.Execute();
        await vm.SaveCommand.Execute();

        vm.ErrorMessage.Should().Be("A filing with the same details already exists");
        navigation.DidNotReceive().NavigateToFilings(Arg.Any<Guid?>());
    }

    [Fact]
    public async Task TickerChange_AfterCalculate_ClearsPreview()
    {
        var vm = CreateFilledVm();
        await vm.CalculateCommand.Execute();
        vm.Preview.Should().NotBeNull();

        vm.Ticker = "MSFT";

        vm.Preview.Should().BeNull();
    }

    [Fact]
    public async Task GrossAmountChange_AfterCalculate_ClearsPreview()
    {
        var vm = CreateFilledVm();
        await vm.CalculateCommand.Execute();

        vm.GrossAmountText = "200.00";

        vm.Preview.Should().BeNull();
    }

    [Fact]
    public async Task IncomeDateChange_AfterCalculate_ClearsPreview()
    {
        var vm = CreateFilledVm();
        await vm.CalculateCommand.Execute();

        vm.IncomeDate = new DateTimeOffset(new DateTime(2024, 7, 1));

        vm.Preview.Should().BeNull();
    }

    [Fact]
    public async Task CurrencyChange_AfterCalculate_ClearsPreview()
    {
        var vm = CreateFilledVm();
        await vm.CalculateCommand.Execute();

        vm.SelectedCurrency = "EUR";

        vm.Preview.Should().BeNull();
    }

    [Fact]
    public async Task NetReceivedChange_AfterCalculate_ClearsPreview()
    {
        var vm = CreateFilledVm();
        await vm.CalculateCommand.Execute();

        vm.NetReceivedText = "90.00";

        vm.Preview.Should().BeNull();
    }

    [Fact]
    public async Task IncomeTypeChange_AfterCalculate_ClearsPreview()
    {
        var vm = CreateFilledVm();
        await vm.CalculateCommand.Execute();

        vm.SelectedIncomeType = IncomeType.Interest;

        vm.Preview.Should().BeNull();
    }

    [Fact]
    public async Task TickerChange_AfterCalculate_DisablesSaveCommand()
    {
        var vm = CreateFilledVm();
        bool canSave = false;

        await vm.CalculateCommand.Execute();
        vm.Ticker = "MSFT";
        vm.SaveCommand.CanExecute.Subscribe(x => canSave = x);

        canSave.Should().BeFalse();
    }

    [Fact]
    public async Task CancelCommand_CleanForm_NavigatesBackWithoutConfirmation()
    {
        var navigation = Substitute.For<INavigationService>();
        var confirmation = DesktopTestDoubles.Confirmation();
        var vm = CreateVm(navigation: navigation, confirmation: confirmation);

        await vm.CancelCommand.Execute();

        await confirmation.DidNotReceive().ConfirmAsync(Arg.Any<ConfirmationRequest>());
        navigation.Received(1).NavigateToFilings(null);
    }

    [Fact]
    public async Task CancelCommand_DirtyFormAndUserKeepsEditing_StaysOnForm()
    {
        var navigation = Substitute.For<INavigationService>();
        var vm = CreateFilledVm(
            navigation: navigation, confirmation: DesktopTestDoubles.Confirmation(false));

        await vm.CancelCommand.Execute();

        navigation.DidNotReceive().NavigateToFilings(Arg.Any<Guid?>());
    }

    [Fact]
    public async Task CancelCommand_DirtyFormAndUserDiscards_NavigatesBack()
    {
        var navigation = Substitute.For<INavigationService>();
        var vm = CreateFilledVm(
            navigation: navigation, confirmation: DesktopTestDoubles.Confirmation(true));

        await vm.CancelCommand.Execute();

        navigation.Received(1).NavigateToFilings(null);
    }

    [Fact]
    public async Task CancelCommand_DirtyForm_AsksWithLocalizedDiscardTexts()
    {
        var confirmation = DesktopTestDoubles.Confirmation();
        var vm = CreateFilledVm(confirmation: confirmation);

        await vm.CancelCommand.Execute();

        await confirmation.Received(1).ConfirmAsync(new ConfirmationRequest(
            Strings.ManualFiling_Cancel_Discard_Title,
            Strings.ManualFiling_Cancel_Discard_Message,
            Strings.ManualFiling_Cancel_Discard_Confirm,
            Strings.ManualFiling_Cancel_Discard_Keep));
    }

    [Fact]
    public async Task CancelCommand_AlwaysEnabled_EvenWithEmptyForm()
    {
        var vm = CreateVm();
        bool canRun = false;
        vm.CancelCommand.CanExecute.Subscribe(x => canRun = x);

        canRun.Should().BeTrue();
    }

    [Fact]
    public async Task CancelCommand_Execute_DoesNotCallCreateHandler()
    {
        var createHandler = MockCreateHandler();
        var vm = CreateVm(createHandler: createHandler);

        await vm.CancelCommand.Execute();

        await createHandler.DidNotReceive()
            .HandleAsync(Arg.Any<CreateManualFilingCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void WhenActivated_NoProfile_SetsHasNoProfile()
    {
        var vm = CreateVm(profileQueryHandler: NoProfile());

        vm.HasNoProfile.Should().BeTrue();
    }

    [Fact]
    public void WhenActivated_NoProfile_LeavesErrorMessageNull()
    {
        var vm = CreateVm(profileQueryHandler: NoProfile());

        vm.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public void WhenActivated_NoProfile_LeavesHasProfileLoadFailedFalse()
    {
        var vm = CreateVm(profileQueryHandler: NoProfile());

        vm.HasProfileLoadFailed.Should().BeFalse();
    }

    [Fact]
    public async Task WhenActivated_NoProfile_SaveCommandCannotExecute()
    {
        var vm = CreateFilledVm(profileQueryHandler: NoProfile());

        await vm.CalculateCommand.Execute();

        vm.Preview.Should().NotBeNull();
        CanSave(vm).Should().BeFalse();
    }

    [Fact]
    public async Task WhenActivated_ProfileLoaded_SaveCommandCanExecuteAfterCalculate()
    {
        var vm = CreateFilledVm();

        await vm.CalculateCommand.Execute();

        CanSave(vm).Should().BeTrue();
    }

    [Fact]
    public void WhenActivated_ProfileQueryThrows_SetsHasProfileLoadFailed()
    {
        var vm = CreateVm(profileQueryHandler: ProfileQueryThrowing());

        vm.HasProfileLoadFailed.Should().BeTrue();
    }

    [Fact]
    public void WhenActivated_ProfileQueryThrows_LogsErrorWithExceptionTypeOnly()
    {
        var logger = new CapturingLogger<ManualFilingViewModel>();

        CreateVm(profileQueryHandler: ProfileQueryThrowing(), logger: logger);

        var entry = logger.Entries.Should().ContainSingle().Subject;
        entry.Level.Should().Be(LogLevel.Error);
        entry.Exception.Should().BeNull();
        entry.Message.Should().Contain(typeof(InvalidOperationException).FullName);
    }

    [Fact]
    public void WhenActivated_ProfileQueryThrows_FormattedLogExcludesTaxpayerData()
    {
        var sink = new CapturingSink(new RedactingTextFormatter());
        using var serilog = LoggingConfiguration
            .Create(new LoggingLevelSwitch(), "abc123").WriteTo.Sink(sink).CreateLogger();
        using var factory = new SerilogLoggerFactory(serilog);
        var exception = new InvalidOperationException(
            "Petar Petrovic", new InvalidOperationException("Knez Mihailova 5"));

        CreateVm(
            profileQueryHandler: ProfileQueryThrowing(exception),
            logger: factory.CreateLogger<ManualFilingViewModel>());

        var line = sink.Lines.Should().ContainSingle().Subject;
        line.Should().Contain(nameof(InvalidOperationException))
            .And.NotContain("Petar Petrovic")
            .And.NotContain("Knez Mihailova");
    }

    [Fact]
    public async Task WhenActivated_ProfileQueryThrows_SaveCommandCannotExecute()
    {
        var vm = CreateFilledVm(profileQueryHandler: ProfileQueryThrowing());

        await vm.CalculateCommand.Execute();

        vm.Preview.Should().NotBeNull();
        CanSave(vm).Should().BeFalse();
    }

    [Fact]
    public void WhenActivated_ProfileQueryReturnsFailure_SetsHasProfileLoadFailed()
    {
        var vm = CreateVm(profileQueryHandler: ProfileQueryFailing());

        vm.HasProfileLoadFailed.Should().BeTrue();
    }

    [Fact]
    public void WhenActivated_ProfileQueryReturnsFailure_LogsWarningWithErrorCode()
    {
        var logger = new CapturingLogger<ManualFilingViewModel>();

        CreateVm(profileQueryHandler: ProfileQueryFailing(), logger: logger);

        var entry = logger.Entries.Should().ContainSingle().Subject;
        entry.Level.Should().Be(LogLevel.Warning);
        entry.Message.Should().Contain(ErrorCodes.INFRASTRUCTURE_ERROR).And.NotContain("1234567890123");
    }

    [Fact]
    public async Task WhenActivated_ProfileQueryReturnsFailure_SaveCommandCannotExecute()
    {
        var vm = CreateFilledVm(profileQueryHandler: ProfileQueryFailing());

        await vm.CalculateCommand.Execute();

        vm.Preview.Should().NotBeNull();
        CanSave(vm).Should().BeFalse();
    }

    [Fact]
    public async Task WhenActivated_PageLeftBeforeProfileLoaded_LogsNothing()
    {
        var logger = new CapturingLogger<ManualFilingViewModel>();
        var profileRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var profileQuery = Substitute.For<IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>>>();
        profileQuery.HandleAsync(Arg.Any<GetTaxpayerProfileQuery>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var answer = WaitForCancellationAsync(call.Arg<CancellationToken>());
                profileRequested.TrySetResult();
                return answer;
            });
        var vm = CreateInactiveVm(profileQueryHandler: profileQuery, logger: logger);
        var uiQueue = new QueuedSynchronizationContext();
        uiQueue.Run(() => vm.Activator.Activate());
        await profileRequested.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        vm.Activator.Deactivate(ignoreRefCount: true);
        await uiQueue.RunNextAsync();

        vm.HasProfileLoadFailed.Should().BeFalse();
        logger.Entries.Should().BeEmpty();
    }

    /// <summary>Stands in for the UI thread: continuations posted to it run when the test asks for them.</summary>
    private sealed class QueuedSynchronizationContext : SynchronizationContext
    {
        private readonly Channel<Action> _posted = Channel.CreateUnbounded<Action>();

        public override void Post(SendOrPostCallback d, object? state) => _posted.Writer.TryWrite(() => d(state));

        public void Run(Action action)
        {
            var previous = Current;
            SetSynchronizationContext(this);
            try
            {
                action();
            }
            finally
            {
                SetSynchronizationContext(previous);
            }
        }

        public async Task RunNextAsync()
        {
            var next = await _posted.Reader.ReadAsync(TestContext.Current.CancellationToken)
                .AsTask().WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Run(next);
        }
    }

    [Fact]
    public async Task Activation_LoadsProfileOffUiThread()
    {
        var probe = new UiThreadProbe();
        var profileQuery = Substitute.For<IQueryHandler<GetTaxpayerProfileQuery, Result<TaxpayerProfileDto?, Error>>>();
        profileQuery.HandleAsync(Arg.Any<GetTaxpayerProfileQuery>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                probe.Capture();
                return Result<TaxpayerProfileDto?, Error>.Success(MakeProfileDto());
            });
        var vm = CreateInactiveVm(profileQueryHandler: profileQuery);

        probe.StartUnderMarker(() => vm.Activator.Activate());

        await probe.AssertHandlerRanOffMarkerAsync();
    }

    [Fact]
    public async Task CalculateCommand_RunsHandlerOffUiThread()
    {
        var probe = new UiThreadProbe();
        var calcHandler = Substitute.For<ICommandHandler<CalculateManualFilingCommand, Result<ManualFilingPreviewDto, Error>>>();
        calcHandler.HandleAsync(Arg.Any<CalculateManualFilingCommand>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                probe.Capture();
                return Result<ManualFilingPreviewDto, Error>.Success(MakePreviewDto());
            });
        var vm = CreateFilledVm(calcHandler: calcHandler);

        probe.StartUnderMarker(() => vm.CalculateCommand.Execute().Subscribe());

        await probe.AssertHandlerRanOffMarkerAsync();
        await vm.CalculateCommand.SettleAsync();
    }

    [Fact]
    public async Task SaveCommand_RunsHandlerOffUiThread()
    {
        var probe = new UiThreadProbe();
        var createHandler = Substitute.For<ICommandHandler<CreateManualFilingCommand, Result<Guid, Error>>>();
        createHandler.HandleAsync(Arg.Any<CreateManualFilingCommand>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                probe.Capture();
                return Result<Guid, Error>.Success(Guid.NewGuid());
            });
        var vm = CreateFilledVm(createHandler: createHandler);
        await vm.CalculateCommand.RunAsync();

        probe.StartUnderMarker(() => vm.SaveCommand.Execute().Subscribe());

        await probe.AssertHandlerRanOffMarkerAsync();
        await vm.SaveCommand.SettleAsync();
    }

    private static Task<Result<TaxpayerProfileDto?, Error>> WaitForCancellationAsync(CancellationToken ct)
    {
        var source = new TaskCompletionSource<Result<TaxpayerProfileDto?, Error>>();
        ct.Register(() => source.TrySetCanceled(ct));
        return source.Task;
    }

    [Fact]
    public async Task CalculateCommand_AfterProfileLoadFailure_KeepsHasProfileLoadFailed()
    {
        var vm = CreateFilledVm(profileQueryHandler: ProfileQueryThrowing());

        await vm.CalculateCommand.Execute();

        vm.HasProfileLoadFailed.Should().BeTrue();
    }

    [Fact]
    public async Task CalculateCommand_ErrorWhileNoProfile_ShowsActualError()
    {
        var calcHandler = Substitute.For<ICommandHandler<CalculateManualFilingCommand, Result<ManualFilingPreviewDto, Error>>>();
        calcHandler.HandleAsync(Arg.Any<CalculateManualFilingCommand>(), Arg.Any<CancellationToken>())
            .Returns(Result<ManualFilingPreviewDto, Error>.Failure(new Error("RATE_NOT_FOUND", "No rate available")));
        var vm = CreateFilledVm(calcHandler: calcHandler, profileQueryHandler: NoProfile());

        await vm.CalculateCommand.Execute();

        vm.HasActualError.Should().BeTrue();
    }

    [Fact]
    public async Task SaveCommand_WithPaymentNotesText_SendsTrimmedPaymentNotesToHandler()
    {
        CreateManualFilingCommand? capturedCmd = null;
        var createHandler = Substitute.For<ICommandHandler<CreateManualFilingCommand, Result<Guid, Error>>>();
        createHandler.HandleAsync(Arg.Do<CreateManualFilingCommand>(c => capturedCmd = c), Arg.Any<CancellationToken>())
            .Returns(Result<Guid, Error>.Success(Guid.NewGuid()));

        var vm = CreateFilledVm(createHandler: createHandler);
        vm.PaymentNotesText = "  Isplata na brokerski racun  ";

        await vm.CalculateCommand.Execute();
        await vm.SaveCommand.Execute();

        capturedCmd.Should().NotBeNull();
        capturedCmd!.PaymentNotes.Should().Be("Isplata na brokerski racun");
    }

    [Fact]
    public async Task SaveCommand_WithBlankPaymentNotesText_SendsNullPaymentNotesToHandler()
    {
        CreateManualFilingCommand? capturedCmd = null;
        var createHandler = Substitute.For<ICommandHandler<CreateManualFilingCommand, Result<Guid, Error>>>();
        createHandler.HandleAsync(Arg.Do<CreateManualFilingCommand>(c => capturedCmd = c), Arg.Any<CancellationToken>())
            .Returns(Result<Guid, Error>.Success(Guid.NewGuid()));

        var vm = CreateFilledVm(createHandler: createHandler);
        vm.PaymentNotesText = "   ";

        await vm.CalculateCommand.Execute();
        await vm.SaveCommand.Execute();

        capturedCmd.Should().NotBeNull();
        capturedCmd!.PaymentNotes.Should().BeNull();
    }

    [Fact]
    public void PaymentNotesText_NewForm_DefaultsToBrokerAccountPayout()
    {
        var vm = CreateVm();

        vm.PaymentNotesText.Should().Be("Isplata na brokerski račun");
    }

    [Fact]
    public void PaymentNotesText_SetToSameValue_DoesNotMarkFormDirty()
    {
        var vm = CreateVm();

        vm.PaymentNotesText = "Isplata na brokerski račun";

        vm.IsDirty.Should().BeFalse();
    }

    [Fact]
    public void PaymentNotesText_NewForm_IsNotDirty()
    {
        var vm = CreateVm();

        vm.IsDirty.Should().BeFalse();
    }

    [Fact]
    public async Task SaveCommand_WithDefaultPaymentNotesText_SendsDefaultPaymentNotesToHandler()
    {
        CreateManualFilingCommand? capturedCmd = null;
        var createHandler = Substitute.For<ICommandHandler<CreateManualFilingCommand, Result<Guid, Error>>>();
        createHandler.HandleAsync(Arg.Do<CreateManualFilingCommand>(c => capturedCmd = c), Arg.Any<CancellationToken>())
            .Returns(Result<Guid, Error>.Success(Guid.NewGuid()));

        var vm = CreateFilledVm(createHandler: createHandler);

        await vm.CalculateCommand.Execute();
        await vm.SaveCommand.Execute();

        capturedCmd!.PaymentNotes.Should().Be("Isplata na brokerski račun");
    }

    [Fact]
    public void PaymentNotesTextChange_MarksFormDirty()
    {
        var vm = CreateVm();

        vm.PaymentNotesText = "Isplata na brokerski racun";

        vm.IsDirty.Should().BeTrue();
    }

    [Fact]
    public async Task RateSourceDisplay_ExactRateSourcePreview_ReturnsExactFormattedText()
    {
        var dto = MakePreviewDto();
        var vm = CreateFilledVm(calcHandler: MockCalculateHandler(dto));

        await vm.CalculateCommand.Execute();

        vm.RateSourceDisplay.Should().Be(string.Format(Strings.ManualFiling_RateSource_Exact, "6/17/2024"));
    }

    [Fact]
    public async Task RateSourceDisplay_SerbianPageCulture_ShowsDateInSerbianFormat()
    {
        var dto = MakePreviewDto();
        var vm = CreateFilledVm(
            calcHandler: MockCalculateHandler(dto),
            culture: DesktopTestDoubles.RegionCulture(RegionFormatPreference.Serbian));

        await vm.CalculateCommand.Execute();

        vm.RateSourceDisplay.Should().Be(string.Format(Strings.ManualFiling_RateSource_Exact, "17.06.2024."));
    }

    [Fact]
    public async Task RateSourceDisplay_FallbackRateSourcePreview_ReturnsFallbackFormattedText()
    {
        var dto = MakePreviewDto() with { ExchangeRateSourceType = ExchangeRateSourceType.Fallback };
        var vm = CreateFilledVm(calcHandler: MockCalculateHandler(dto));

        await vm.CalculateCommand.Execute();

        vm.RateSourceDisplay.Should().Be(string.Format(Strings.ManualFiling_RateSource_Fallback, "6/17/2024"));
    }

    [Fact]
    public async Task RateSourceDisplay_NonGregorianOsCulture_ShowsGregorianIsoDate()
    {
        var dto = MakePreviewDto();
        var vm = CreateFilledVm(calcHandler: MockCalculateHandler(dto), culture: CultureInfo.GetCultureInfo("th-TH"));

        await vm.CalculateCommand.Execute();

        vm.RateSourceDisplay.Should().Be(
            string.Format(Strings.ManualFiling_RateSource_Exact, TestDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
    }

    [Fact]
    public async Task CalculateCommand_EmptyNetReceived_SendsNullNetReceivedToHandler()
    {
        CalculateManualFilingCommand? capturedCmd = null;
        var calcHandler = Substitute.For<ICommandHandler<CalculateManualFilingCommand, Result<ManualFilingPreviewDto, Error>>>();
        calcHandler.HandleAsync(Arg.Do<CalculateManualFilingCommand>(c => capturedCmd = c), Arg.Any<CancellationToken>())
            .Returns(Result<ManualFilingPreviewDto, Error>.Success(MakePreviewDto()));

        var vm = CreateFilledVm(calcHandler: calcHandler);
        vm.NetReceivedText = "";

        await vm.CalculateCommand.Execute();

        capturedCmd.Should().NotBeNull();
        capturedCmd!.NetReceived.Should().BeNull();
    }

    private static readonly CultureInfo Serbian = CultureInfo.GetCultureInfo("sr-Latn-RS");

    private static (ICommandHandler<CalculateManualFilingCommand, Result<ManualFilingPreviewDto, Error>> Handler,
        Func<CalculateManualFilingCommand?> Captured) CapturingCalculateHandler()
    {
        CalculateManualFilingCommand? captured = null;
        var handler = Substitute.For<ICommandHandler<CalculateManualFilingCommand, Result<ManualFilingPreviewDto, Error>>>();
        handler.HandleAsync(Arg.Do<CalculateManualFilingCommand>(c => captured = c), Arg.Any<CancellationToken>())
            .Returns(Result<ManualFilingPreviewDto, Error>.Success(MakePreviewDto()));
        return (handler, () => captured);
    }

    private static bool CanSave(ManualFilingViewModel vm)
    {
        var canSave = false;
        using var _ = vm.SaveCommand.CanExecute.Subscribe(x => canSave = x);
        return canSave;
    }

    private static bool CanCalculate(ManualFilingViewModel vm)
    {
        var canCalculate = false;
        using var _ = vm.CalculateCommand.CanExecute.Subscribe(x => canCalculate = x);
        return canCalculate;
    }

    [Fact]
    public void CalculateCommand_SerbianFormatWithEnglishStyleGross_CannotExecute()
    {
        var vm = CreateFilledVm(culture: Serbian);
        vm.NetReceivedText = "";

        vm.GrossAmountText = "1234.56";

        CanCalculate(vm).Should().BeFalse();
    }

    [Fact]
    public void GrossAmountError_SerbianFormatWithEnglishStyleGross_NamesSerbianExample()
    {
        var vm = CreateFilledVm(culture: Serbian);

        vm.GrossAmountText = "1234.56";

        vm.GrossAmountError.Should().Be(string.Format(Strings.ManualFiling_Error_AmountFormat, "1.234,56"));
    }

    [Fact]
    public void GrossAmountError_SerbianFormatSingleDotGroup_OffersBothReadings()
    {
        var vm = CreateFilledVm(culture: Serbian);

        vm.GrossAmountText = "1.234";

        vm.GrossAmountError.Should().Be(string.Format(Strings.ManualFiling_Error_AmountAmbiguous, "1234", "1,234"));
    }

    [Fact]
    public void NetReceivedError_EnglishFormatSingleCommaGroup_OffersBothReadings()
    {
        var vm = CreateFilledVm(culture: CultureInfo.GetCultureInfo("en-US"));

        vm.NetReceivedText = "1,234";

        vm.NetReceivedError.Should().Be(string.Format(Strings.ManualFiling_Error_AmountAmbiguous, "1234", "1.234"));
    }

    [Fact]
    public void CanCalculate_SerbianFormatAmbiguousGross_IsFalse()
    {
        var vm = CreateFilledVm(culture: Serbian);

        vm.GrossAmountText = "1.234";

        CanCalculate(vm).Should().BeFalse();
    }

    [Fact]
    public async Task CalculateCommand_SerbianFormatGroupedGross_SendsParsedGrossToHandler()
    {
        var (handler, captured) = CapturingCalculateHandler();
        var vm = CreateFilledVm(calcHandler: handler, culture: Serbian);
        vm.NetReceivedText = "";
        vm.GrossAmountText = "1.234,56";

        await vm.CalculateCommand.Execute();

        captured()!.GrossAmount.Should().Be(1234.56m);
    }

    [Fact]
    public async Task CalculateCommand_SerbianFormatNetWithDecimalComma_SendsParsedNetToHandler()
    {
        var (handler, captured) = CapturingCalculateHandler();
        var vm = CreateFilledVm(calcHandler: handler, culture: Serbian);
        vm.GrossAmountText = "100,00";
        vm.NetReceivedText = "85,00";

        await vm.CalculateCommand.Execute();

        captured()!.NetReceived.Should().Be(85.00m);
    }

    [Fact]
    public async Task SaveCommand_SerbianFormatNetWithDecimalComma_SendsParsedNetToCreateHandler()
    {
        CreateManualFilingCommand? captured = null;
        var createHandler = Substitute.For<ICommandHandler<CreateManualFilingCommand, Result<Guid, Error>>>();
        createHandler.HandleAsync(Arg.Do<CreateManualFilingCommand>(c => captured = c), Arg.Any<CancellationToken>())
            .Returns(Result<Guid, Error>.Success(Guid.NewGuid()));
        var vm = CreateFilledVm(createHandler: createHandler, culture: Serbian);
        vm.GrossAmountText = "100,00";
        vm.NetReceivedText = "85,00";
        await vm.CalculateCommand.Execute();

        await vm.SaveCommand.Execute();

        captured!.NetReceived.Should().Be(85.00m);
    }

    [Fact]
    public void CalculateCommand_UnreadableNetReceived_CannotExecute()
    {
        var vm = CreateFilledVm();

        vm.NetReceivedText = "85.00.1";

        CanCalculate(vm).Should().BeFalse();
    }

    [Fact]
    public async Task CalculateCommand_UnreadableNetReceived_DoesNotCallHandler()
    {
        var (handler, _) = CapturingCalculateHandler();
        var vm = CreateFilledVm(calcHandler: handler);
        vm.NetReceivedText = "85.00.1";

        try { await vm.CalculateCommand.Execute(); }
        catch (InvalidOperationException) { /* a disabled command may refuse to run; either way no call */ }

        await handler.DidNotReceive().HandleAsync(Arg.Any<CalculateManualFilingCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void NetReceivedError_UnreadableNetReceived_NamesEnglishExample()
    {
        var vm = CreateFilledVm();

        vm.NetReceivedText = "85.00.1";

        vm.NetReceivedError.Should().Be(string.Format(Strings.ManualFiling_Error_AmountFormat, "1,234.56"));
    }

    [Fact]
    public void GrossAmountError_EmptyGross_IsNull()
    {
        var vm = CreateFilledVm();

        vm.GrossAmountText = "";

        vm.GrossAmountError.Should().BeNull();
    }

    [Fact]
    public void GrossAmountError_ValidGross_IsNull()
    {
        var vm = CreateFilledVm();

        vm.GrossAmountText = "1,234.56";

        vm.GrossAmountError.Should().BeNull();
    }

    [Fact]
    public void AmountPlaceholder_SerbianFormat_ShowsSerbianExample()
    {
        var vm = CreateVm(culture: Serbian);

        vm.AmountPlaceholder.Should().Be(string.Format(Strings.ManualFiling_Amount_Placeholder, "1.234,56"));
    }

    [Fact]
    public void GrossAmountError_LanguageSwitchedToSerbian_ShowsSerbianText()
    {
        var localization = new LocalizationService();
        localization.SetCulture("en");
        var vm = CreateVm(culture: Serbian, localization: localization);
        vm.GrossAmountText = "1234.56";

        localization.SetCulture("sr-Latn");

        vm.GrossAmountError.Should().Be(string.Format(localization[nameof(Strings.ManualFiling_Error_AmountFormat)], "1.234,56"));
    }

    [Fact]
    public void AmountPlaceholder_LanguageSwitchedToSerbian_ShowsSerbianText()
    {
        var localization = new LocalizationService();
        localization.SetCulture("en");
        var vm = CreateVm(culture: Serbian, localization: localization);

        localization.SetCulture("sr-Latn");

        vm.AmountPlaceholder.Should().Be(string.Format(localization[nameof(Strings.ManualFiling_Amount_Placeholder)], "1.234,56"));
    }
}
