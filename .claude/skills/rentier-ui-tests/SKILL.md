---
name: rentier-ui-tests
description: >
  Write UI tests for Rentier.Desktop — ReactiveUI ViewModel state machines, reactive commands,
  observable properties, navigation, and Avalonia headless rendering. Use this skill
  whenever a ViewModel is added or changed in Rentier.Desktop (DashboardViewModel, FilingsViewModel,
  SyncViewModel, HolidaySettingsViewModel, etc.), when fixing bugs in UI state or command behavior,
  when asked "what tests do I need for this ViewModel?", or when implementing any ReactiveCommand,
  IActivatableViewModel lifecycle, navigation, or IValueConverter. Also use it for
  Avalonia headless control rendering tests that require the Avalonia application context.
  If ViewModel or UI code is written without tests, proactively suggest this skill.
---

# Rentier UI Tests

UI tests in Rentier split into two subtypes:

| Subtype | What it tests | Avalonia app needed? | Test project |
|---|---|---|---|
| **ViewModel unit** | ReactiveUI state, commands, navigation | No | `Rentier.UnitTests` |
| **Headless UI** | XAML rendering, bindings, visual state | Yes (headless) | `Rentier.UnitTests` |

Write ViewModel unit tests for all ViewModels. Write headless tests only when the bug is
in XAML binding or visual state, not ViewModel logic.

---

## ViewModel Unit Tests

### The Synchronous Sequencer — Non-Negotiable

ReactiveUI executes commands asynchronously by default. In tests, inject
`ImmediateSequencer.Instance` (`ReactiveUI.Primitives.Concurrency`) so all observables fire
synchronously:

```csharp
var vm = new FilingsViewModel(
    new FilingsHandlers(getFilings, updateStatus, updateRef, deleteFiling, exportFiling, bulkDelete),
    DesktopTestDoubles.Confirmation(),
    DesktopTestDoubles.FileSave(),
    Substitute.For<INavigationService>(),
    ImmediateSequencer.Instance);   // ← makes ReactiveCommand synchronous
```

**Never** pass `RxSchedulers.MainThreadScheduler`, a thread-pool sequencer, or `null` in tests —
they cause timing-dependent test flakiness that's hard to diagnose.

### Activating ViewModels

ViewModels that implement `IActivatableViewModel` and load data in `WhenActivated` must be
explicitly activated before asserting loaded state. The load runs off the UI thread, so await it with
`ActivateAsync()` (`ViewModelSettle.cs`), and wrap it in `using` for clean deactivation:

```csharp
[Fact]
public async Task LoadPageCommand_OnSuccess_PopulatesRows()
{
    var vm = CreateVm(handler: MakeHandler([row1, row2, row3]));

    using var _ = await vm.ActivateAsync();   // runs WhenActivated and waits for the load

    vm.Rows.Should().HaveCount(3);
    vm.ErrorMessage.Should().BeNull();
}
```

Forgetting to activate is the #1 cause of false-green tests — the data never loads and
empty-collection assertions pass vacuously.

### Three States — Always Test All Three

Every ViewModel that loads data must have tests for the three lifecycle states:

#### 1. Initial state (before activation)
```csharp
[Fact]
public void Constructor_InitializesWithDefaults()
{
    var vm = CreateVm();
    vm.IsLoading.Should().BeFalse();
    vm.ErrorMessage.Should().BeNull();
    vm.Rows.Should().BeEmpty();
}
```

#### 2. Success state (handler returns data)
```csharp
[Fact]
public async Task LoadPageCommand_TwoFilings_PopulatesTwoRows()
{
    var vm = CreateVm(handler: MakeHandler(rows: [row1, row2]));
    using var _ = await vm.ActivateAsync();

    vm.Rows.Should().HaveCount(2);
    vm.ErrorMessage.Should().BeNull();
}
```

#### 3. Failure state (handler returns an error)
```csharp
[Fact]
public async Task LoadPageCommand_OnFailure_SetsErrorMessage()
{
    var vm = CreateVm(handler: MakeFailingHandler("Load failed"));
    using var _ = await vm.ActivateAsync();

    vm.ErrorMessage.Should().Be("Load failed");
    vm.Rows.Should().BeEmpty();
}
```

### Factory Helpers — Centralize Substitute Setup

Declare handler and ViewModel factories as private static methods. This keeps test bodies
readable and ensures all tests in the class use consistent wiring:

```csharp
private static IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>
    MakeHandler(IReadOnlyList<FilingRowDto>? rows = null)
{
    var h = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
    h.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
        .Returns(Result<FilingsPageResult, Error>.Success(
            new FilingsPageResult(rows ?? [], rows?.Count ?? 0, 1)));
    return h;
}

private static IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>
    MakeFailingHandler(string message = "Load failed")
{
    var h = Substitute.For<IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>>();
    h.HandleAsync(Arg.Any<GetFilingsQuery>(), Arg.Any<CancellationToken>())
        .Returns(Result<FilingsPageResult, Error>.Failure(new Error("LOAD_ERROR", message)));
    return h;
}

private static FilingsViewModel CreateVm(
    IQueryHandler<GetFilingsQuery, Result<FilingsPageResult, Error>>? handler = null)
    => new(
        new FilingsHandlers(
            handler ?? MakeHandler(),
            Substitute.For<ICommandHandler<UpdateFilingStatusCommand, Result<VoidResult, Error>>>(),
            Substitute.For<ICommandHandler<UpdatePaymentReferenceCommand, Result<VoidResult, Error>>>(),
            Substitute.For<ICommandHandler<DeleteFilingCommand, Result<VoidResult, Error>>>(),
            Substitute.For<ICommandHandler<ExportFilingCommand, Result<ExportFilingResult, Error>>>(),
            Substitute.For<ICommandHandler<BulkDeleteFilingsCommand, Result<VoidResult, Error>>>()),
        DesktopTestDoubles.Confirmation(),
        DesktopTestDoubles.FileSave(),
        Substitute.For<INavigationService>(),
        ImmediateSequencer.Instance);
```

### Testing Navigation

Pages navigate through `INavigationService`. Substitute it and verify the call:

```csharp
[Fact]
public async Task NavigateToFilingsCommand_Executed_NavigatesToFilings()
{
    var navigation = Substitute.For<INavigationService>();
    var vm = new DashboardViewModel(MakeHandler(), navigation, ImmediateSequencer.Instance);

    await vm.NavigateToFilingsCommand.RunAsync();

    navigation.Received(1).NavigateToFilings();
}
```

### Derived and Formatted Properties

Test computed/display properties explicitly. Amounts and dates on screen follow the user's region
format (OS region or Settings → Appearance → Region format), so pin the culture with `CultureScope`
(`Rentier.Tests.Common.Globalization`) whenever a test asserts separators or a date. It also takes a
`CultureInfo`, such as a Region format culture:
`new CultureScope(DesktopTestDoubles.RegionFormat().CultureFor(RegionFormatPreference.Serbian))`
shows dates as 15.03.2026. Dates use `DateDisplay`, which falls back to ISO 2026-03-15 when the
culture's calendar is not Gregorian.

```csharp
[Theory]
[InlineData("en-US", "1,234.56 RSD")]
[InlineData("sr-Latn-RS", "1.234,56 RSD")]
public async Task TotalUnpaidDisplay_WithAmount_FormatsInUserNumberFormat(string culture, string expected)
{
    using var scope = new CultureScope(culture);
    var vm = CreateVm(handler: MakeHandler(dto: new DashboardDto([], [], 0, 0, 0, 1234.56m, null)));
    using var _ = await vm.ActivateAsync();

    vm.TotalUnpaidDisplay.Should().Be(expected);
}

[Fact]
public async Task LastSyncDisplay_WhenNeverSynced_ShowsNever()
{
    var vm = CreateVm();
    using var _ = await vm.ActivateAsync();

    vm.LastSyncDisplay.Should().Be("Never");
}
```

### Collection Assertions

Prefer semantic assertions over index access:

```csharp
// GOOD
vm.Rows.Should().HaveCount(2);
vm.Rows.Should().ContainSingle(f => f.PayingEntity == "AAPL");

// FRAGILE — fails if ordering changes
vm.Rows[0].PayingEntity.Should().Be("AAPL"); // ❌ unless ordering is guaranteed
```

### Handlers run off the UI thread (#190)

Handler calls go through `BackgroundWork.RunAsync`, so a command no longer finishes synchronously
inside `Execute().Subscribe()`. Never sleep or poll. Await deterministically with the helpers in
`tests/Rentier.UnitTests/Desktop/ViewModelSettle.cs`: `await vm.ActivateAsync()` (waits for the
initial load), `await vm.SomeCommand.RunAsync(arg)`, `await vm.LoadPageCommand.SettleAsync()` after a
property change that triggers a reload; headless tests use `ActivateAndPump()` /
`PumpUntilCompleted()`. To prove a handler is not called on the UI thread, use `UiThreadProbe`:
call `probe.Capture()` from the handler substitute, start the command with
`probe.StartUnderMarker(...)`, then `await probe.AssertHandlerRanOffMarkerAsync()`.

### Value Converter Tests

Test `IValueConverter` implementations as plain tests — no Avalonia runtime needed. Pass the
culture explicitly: Avalonia hands converters the current culture, and a formatting converter
must use it:

```csharp
[Theory]
[InlineData("en-US", "7/15/2024")]
[InlineData("sr-Latn-RS", "15.7.2024.")]
public void Convert_ValidDate_FormatsInGivenCulture(string culture, string expected)
{
    var result = DateOnlyToStringConverter.Instance.Convert(
        new DateOnly(2024, 7, 15), typeof(string), null, CultureInfo.GetCultureInfo(culture));

    result.Should().Be(expected);
}
```

---

## Avalonia Headless UI Tests

Use headless tests only when the issue is in XAML binding or visual control state —
not in ViewModel logic. Requires `Avalonia.Headless.XUnit` package.

Mark these tests so CI can isolate them:

```csharp
[Trait("Category", "UI")]
public class FilingsViewHeadlessTests
{
    [AvaloniaFact]
    public async Task FilingsView_WhenNoFilingsLoaded_ShowsEmptyState()
    {
        var vm = CreateVm();
        var window = new Window { Content = new FilingsView { DataContext = vm }, Width = 800, Height = 600 };
        window.Show();

        using var activation = await vm.ActivateAsync();

        vm.IsEmpty.Should().BeTrue();

        window.Close();
    }
}
```

Separate Arrange / Act / Assert with blank lines, not `// Arrange` comments: comments
inside method bodies are banned (`docs/adr/0001-code-comments.md`). In a synchronous test use
`ActivateAndPump()`, which runs the UI dispatcher until the load finished.

Configure every substitute that returns a `Result` explicitly: a bare NSubstitute substitute returns a null `Result`, the fault lands on a thread-pool thread after the test has settled, and Avalonia then makes that pool thread the UI thread of the next headless test, which fails or flakes far from the cause.

Run headless tests with: `dotnet test --filter "Category=UI"`

---

## Naming Convention

```
PropertyOrCommand_Scenario_ExpectedOutcome
```

Examples:
- `Constructor_InitializesWithDefaults`
- `LoadPageCommand_OnSuccess_PopulatesRows`
- `DeleteCommand_FilingNotFound_SetsErrorMessage`
- `NavigateToFilingsCommand_Executed_NavigatesToFilings`
- `TotalUnpaidDisplay_WithLargeAmount_FormatsWithThousandsSeparator`
- `LastSyncDisplay_WhenNeverSynced_ShowsNever`

---

## Anti-Patterns to Avoid

| Anti-pattern | Fix |
|---|---|
| `RxSchedulers.MainThreadScheduler` in tests | `ImmediateSequencer.Instance` |
| Forgetting to activate the ViewModel | `using var _ = await vm.ActivateAsync();` |
| Testing only the success path | Always test initial + success + failure states |
| Inline `Substitute.For<>()` in every test | Extract `MakeHandler()` / `CreateVm()` factories |
| `vm.Rows[0].X.Should().Be(...)` | Semantic assertions: `.ContainSingle(f => ...)` |
| Opening an Avalonia `Window` in ViewModel tests | Instantiate VM directly — no rendering |
