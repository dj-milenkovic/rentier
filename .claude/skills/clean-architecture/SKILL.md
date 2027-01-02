---
name: clean-architecture
description: >
  The authoritative layer map, CQRS contracts, DI composition, navigation model, and
  MVVM patterns for the Rentier desktop application. Make sure to use this skill when
  adding any feature, command/query/handler, DTO, repository interface, view, or
  ViewModel; when registering services; or when deciding which layer or folder new code
  belongs in — even if the user only says "add X to the app" without mentioning
  architecture. Also use it whenever the user asks you to review, audit or look over an
  existing ViewModel, view, page, handler or service: what it depends on or reaches
  into, whether it uses something it shouldn't, or whether it is wired and navigated to
  like the other pages. Dependency and layer-boundary questions count even without the
  words "architecture" or "layering", and even for a report-only review. Use it even
  when a layer rule (.claude/rules/<layer>.md) is already loaded: that rule is a short
  summary of this skill.
tags:
  - architecture
  - clean-architecture
  - avalonia
  - cqrs
  - desktop
---

# Clean Architecture + Avalonia UI Patterns for Rentier

Defines how layers are organized, how the UI layer is built with Avalonia, and how
CQRS connects ViewModels to domain logic. Dependencies point inward only:
Desktop → Application → Domain, with Infrastructure implementing Application
interfaces. For step-by-step feature scaffolding with code templates, use
`.claude/skills/rentier-new-feature`.

## Layer Map

```
Rentier.Domain            (no external dependencies)
  └── Entities/       Filing, Report, Mailbox, Importer, TaxpayerProfile,
                      UserPreference, PublicHoliday, HolidayYearRange, HolidayImportedYear
  └── ValueObjects/   ExchangeRate, FilingInfo, MailboxCursor,
                      HolidayConf, SyncParameters
  └── Services/       TaxCalculationService, FilingDeadlineCalculator (pure logic)
  └── Enums/          FilingStatus, IncomeType, ReportStatus, ReportType,
                      SyncMode, ExchangeRateSourceType
  └── Exceptions/     DomainException (business-rule violations)

Rentier.Application       (references Domain only)
  └── Commands/ + Queries/   one sealed record per use case
  └── Handlers/              one handler class per command/query
  └── Interfaces/            ICommandHandler<TCommand,TResult>, IQueryHandler<TQuery,TResult>
  └── Repositories/          IFilingRepository, IReportRepository, … (ports; Infrastructure implements)
  └── Common/                Result<TValue,TError>, Error (Code+Message with factories), VoidResult
  └── DTOs/                  FilingDto, ReportDto, … (Desktop binds to these, never to entities)

Rentier.Infrastructure    (implements Application interfaces; EF Core 10 + SQLite)
  └── Persistence/       AppDbContext, repositories, Migrations/ (forward-only, never edited)
  └── ExchangeRates/     NbsWebScraper, NbsRatePage
  └── Parsing/           IbkrCsvParser        └── Serialization/  PpOpoXmlSerializer
  └── mail sync (MailKit), OS credential store

Rentier.Desktop           (Avalonia + ReactiveUI; calls Application only)
  └── Views/             AXAML + ReactiveUserControl<TViewModel> code-behind
  └── ViewModels/        ReactiveObject (+ IActivatableViewModel where lifecycle matters)
  └── Composition/       CompositionRoot.AddDesktopServices (DI wiring)
  └── Services/          IThemeService, ILocalizationService (UI-only concerns)
  └── Converters/, Dialogs/ (ConfirmDialogHelper, ImportDialogHelper), Models/, Resources/, Assets/
```

## CQRS contract

Handlers implement `ICommandHandler`/`IQueryHandler` and return `Result<T, Error>`.
Business rules live in Domain and throw `DomainException`; handlers translate that to
`Error.Domain(...)` — expected failures are values, not exceptions:

```csharp
public sealed record UpdateFilingStatusCommand(Guid FilingId, FilingStatus NewStatus);

public sealed class UpdateFilingStatusCommandHandler
    : ICommandHandler<UpdateFilingStatusCommand, Result<VoidResult, Error>>
{
    private readonly IFilingRepository _filings;
    public UpdateFilingStatusCommandHandler(IFilingRepository filings) => _filings = filings;

    public async Task<Result<VoidResult, Error>> HandleAsync(
        UpdateFilingStatusCommand command, CancellationToken ct = default)
    {
        var filing = await _filings.GetByIdAsync(command.FilingId, ct);
        if (filing is null)
            return Result<VoidResult, Error>.Failure(Error.NotFound($"Filing {command.FilingId} not found."));
        try { filing.AdvanceStatus(command.NewStatus); }
        catch (DomainException ex) { return Result<VoidResult, Error>.Failure(Error.Domain(ex.Message)); }
        await _filings.UpdateAsync(filing, ct);
        return Result<VoidResult, Error>.Success(VoidResult.Value);
    }
}
```

## Consuming results in ViewModels

`Result<T, Error>` exposes `IsSuccess`, `Value`, `Error` — **there is no `Match`
method**. Commands are `ReactiveCommand.CreateFromTask` (never block the UI thread).

Page ViewModels derive from **`BusyViewModelBase`** (`ViewModels/BusyViewModelBase.cs`),
which owns `IsLoading` and `ErrorMessage`. Never hand-write
`IsLoading = true; try { … } finally { IsLoading = false; }` — run the work through
`RunBusyAsync`, which sets `IsLoading`, clears `ErrorMessage` to `null` first, maps a
failed `Result` to `ErrorMessage`, and resets `IsLoading` even when the call throws:

```csharp
LoadCommand = ReactiveCommand.CreateFromTask(ct =>
    RunBusyAsync(
        () => _getFilingsHandler.HandleAsync(new GetFilingsQuery(), ct),
        filings => Filings = filings));          // or an async Func<T, Task> continuation
```

- `RunBusyAsync(Func<Task>)` is the escape hatch for bodies that map errors themselves.
- Runs nest: a save that reloads through another `RunBusyAsync` stays loading until the
  outer run ends.
- Override `OnBusyStarting` to reset other messages (e.g. `SuccessMessage = null`), and
  `OnIsLoadingChanged` / `OnErrorMessageChanged` to raise properties derived from them.
- Subscribe `ThrownExceptions` **before** the first `Execute()` in `WhenActivated`, or an
  exception from the initial load is lost.

**Off the UI thread (#190).** `ReactiveCommand.CreateFromTask` starts its body on the UI thread and
SQLite `*Async` calls complete synchronously, so wrap the handler call in
`BackgroundWork.RunAsync(() => handler.HandleAsync(...), ct)`. Read UI state (filters, sort,
selection) before the lambda, touch no ViewModel inside it, and map rows / set properties after the
`await`. `PagedSelectionViewModelBase.LoadPageAsync` serializes page queries (one `DbContext` per
handler) and drops superseded ones.

Standard state properties for data-loading ViewModels: `IsLoading`, `ErrorMessage`,
and a has-content flag (`HasData`/`HasItems`). Every data-loading View binds all three.

## DI composition

`CompositionRoot.AddDesktopServices` (`src/Rentier.Desktop/Composition/`) registers
Application handlers and ViewModels; Infrastructure registers itself via
`AddInfrastructureServices`, called explicitly from `App.axaml.cs` (and the
`--smoke-test` path in `Program.cs`). Only this bootstrap code may use Infrastructure
types; `LayerDependencyTests` fails if a ViewModel/View/Service/Converter does:

- Handlers → `AddTransient<ICommandHandler<TCmd, Result<T, Error>>, THandler>()`
- ViewModels with in-session state (sidebar pages, settings pages, MainWindow) → `AddSingleton`;
  sub-pages opened fresh each time (Manual Filing) → `AddTransient`
- Register every ViewModel by type — never build one with `ActivatorUtilities` or
  `IServiceProvider` outside `Composition/`, so `ValidateOnBuild` catches a missing dependency at startup
- Every new handler must be registered here. `CompositionRootValidationTests` builds this container
  and fails when a type registered by its class injects an unregistered handler. No test notices an
  unregistered handler that nothing injects yet; `DiRegistrationSmokeTests` builds its own container.

## Navigation model

Single-window sidebar shell, owned by `MainWindowViewModel`. The shell never constructs a
page: it takes a `ShellNavigation` (the sidebar entries + a `Func<ManualFilingViewModel>`).

- `NavigationEntriesFactory` (`Composition/`) builds the sidebar from the `MainPages` and
  `SettingsPages` bundles; each `NavigationEntry` carries a label, `LabelKey` (re-read on
  culture change), icon, and content `ViewModel`. A new sidebar page goes in a bundle and the factory.
- Selecting an entry sets `CurrentViewModel`; the shell's `ContentControl` +
  `ViewLocator` render the matching View.
- `NavigationEntry` supports collapsible groups (`IsGroup`/`Children` — the Settings
  section) and hidden entries (`IsVisible: false`) for sub-pages like Manual Filing.
- Pages: **Dashboard, Sync, Reports, Filings**, Manual Filing (hidden sub-page), and
  the **Settings** group → Profile, Holidays, Mailboxes, Importers, Appearance, Diagnostics, What's new.
- Content ViewModels never reference Views or other pages; cross-page jumps go through
  `INavigationService` (pages call it), and `MainWindowViewModel` performs them via
  `INavigationRequestSource` — one `NavigationService` singleton behind both.
- Shell tests build pages directly with `tests/Rentier.UnitTests/Desktop/ShellTestPages.cs`
  (no container); tests of the update bar alone use `ShellTestPages.Stub()`.

## UI conventions

- Sidebar labels and all user-facing strings come from `ILocalizationService`
  resource keys — never hardcode display text.
- Lists use `DataGrid`; the Filings and Reports grids use per-row ViewModels
  (`FilingRowViewModel`, `ReportRowViewModel`) with column filter flyouts
  (`TextFilterFlyoutViewModel`, `EnumFilterFlyoutViewModel`).
- The Sync page renders a structured progress log (`SyncProgressEntryViewModel`
  rows: status icon + file + outcome), not a raw text dump.
- Dialogs go through `Dialogs/` helpers (`ConfirmDialogHelper`, `ImportDialogHelper`),
  always awaited.
- Visual design (tokens, theming, icons) is governed by
  `.claude/skills/rentier-ui-design` — read it before touching AXAML.

## SQLite storage

- Single local file, `AppPaths.DatabasePath`: `%LOCALAPPDATA%\Rentier\rentier.db` (Windows),
  `~/Library/Application Support/Rentier/rentier.db` (macOS), `~/.local/share/Rentier/rentier.db` (Linux).
- EF Core 10 migrations are forward-only and never destructive — add a new migration,
  never edit a shipped one.
- No server, no network sync — all data local; credentials only in the OS store.
