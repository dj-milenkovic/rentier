# 0009. Desktop startup, composition root and UI patterns

- Status: Accepted
- Date: 2026-12-17

## Context

The Avalonia app must start reliably on three OSes, run headless in tests and CI smoke
steps, and keep UI state consistent under ReactiveUI's threading and command semantics.

## Decision

**Entry point (`Program`)**
- `Main` is synchronous with `[STAThread]`. The compiler-generated entry point of an async
  `Main` does not get `[STAThread]`, and continuations resume on MTA thread-pool threads,
  which breaks Avalonia's Win32 backend (COM/OLE: clipboard, drag-drop, file dialogs). The
  headless smoke path blocks on a `Task.Run` before any `SynchronizationContext` exists:
  the same bridge the compiler emits for an async `Main`. This is the one sanctioned
  sync-over-async in the codebase.
- `--smoke-test` initialises an isolated database and exits 0/1 for release CI. It is
  checked before `VelopackApp.Build().Run()` to avoid installer lifecycle side effects.
  `--smoke-test-update` runs after `VelopackApp.Run()` on purpose and exits 0 only if
  Velopack recognises the copy as installed. Both are process boundaries: any failure is a
  non-zero exit code; they log to the console, not a log session.
- The data root is resolved once (`AppPaths.ResolveRootDirectory`). When it is unavailable,
  `Main` starts no file logging (`Program.StartFileLogging` is skipped), `App`'s first step
  (`EnsureRootDirectory`) throws and `MainWindowStartup.StartupErrorText` shows the message
  without a log-folder line, and `--smoke-test` exits 1 with the message. The resolution is a
  captured value, not a throwing initializer: an initializer exception would be a
  `TypeInitializationException` before any handler or window exists, and it would also break
  the error window's own `AppPaths` read.
- Logging starts in `Program`, not `App`: headless tests run `App` too and must not write
  into the developer's real logs folder. No `catch` around the app: a crash escaping
  `Main` is logged and flushed by the `AppDomain.UnhandledException` hook.
- `--smoke-test` makes the same logging and registration calls as `App`, so it exercises the
  real wiring, with a disabled logging session (no file). That includes the Desktop
  registrations (`AddDesktopServices`): the container is validated on build, and
  Infrastructure alone does not register what it needs from them (`TimeProvider`, for one).

**Composition root**
- Infrastructure is wired by an explicit, compiled call (`AddInfrastructureServices`),
  so a missing or renamed entry point is a compile error, not a startup failure.
  `Assembly.Load` would hide the dependency from the compiler, tests and trimming.
- `App` sets up a fallback English `LocalizationService` immediately so AXAML bindings work
  even if DI fails (headless tests); the saved language (default `sr-Latn`) is applied
  after DI and the database. The DI singleton is the AXAML `Localizer` resource, not a new
  instance.
- Logging is configured first, so every `ILogger<T>` resolves to the file logger. The Debug
  toggle lives in the database, so startup logs at Information until it is read. The theme
  lives in a settings file (`ThemeService`), not the database, so `App` applies it before the
  database is ready.
- Settings sub-ViewModels are singletons so in-session form state survives navigation.
- Every page is registered by type, so `ValidateOnBuild` fails at startup when one of its
  dependencies is missing (#193). The top-level pages live for the session like the shell;
  Manual Filing is transient: the shell asks for a fresh form on every request
  (`ShellNavigation` holds a factory) and shows it as a hidden sub-page, not a sidebar entry.
  `ValidateOnBuild` cannot look into a factory registration, so `CompositionRootValidationTests`
  resolves `ShellNavigation` and opens the form itself; constructing the pages opens no
  database, they load only when shown.
- `NavigationService` is one instance behind two interfaces: pages raise requests, the
  shell performs them. Shell and service live for the whole session, so the handler is
  never detached. `MainWindowViewModel.OnNavigationRequested` runs synchronously inside the
  requesting page's command, so it must never throw.
- `MainWindowStartup.Open` assigns the main window synchronously, in its loading state, and
  finishes startup behind it (#192): the desktop lifetime shows the window once and ignores one
  assigned later, so waiting on I/O before assigning it would leave the app running with no
  window. A request to close the window during startup is held until startup finishes, because
  ending the process mid-migration leaves EF Core's migration lock row behind and the next
  launch waits for it forever. A startup failure replaces the window content with a minimal
  error message and the log folder path.
- `NavigationEntriesFactory` builds the sidebar (four pages, then the Settings group and its
  children) with a localisation key per entry, so the shell relabels the sidebar on a language
  switch without knowing which page is which.
- `RegionFormatService` is a singleton resolved before anything changes the culture, so
  "System" means the operating system's format; the saved Region format is applied after
  the database is read, like the language (see [0006](0006-dates-and-time.md)).

**ViewModel patterns**
- Auto-apply settings (Appearance, Diagnostics) have no Save button. Diagnostics queues
  toggles with `Execute` + `Concat`: `InvokeCommand` would drop a toggle that arrives
  while the previous write runs (`CanExecute` is false), leaving switch, level and saved
  preference out of step. The level is applied first; it takes effect even if it cannot be
  saved. The Region format choice on the Appearance page (#262) works the same way
  (`SetRegionFormatCommand`): choices are queued with `Execute` + `Concat`, each is applied
  (on the UI thread) before it is saved, so pages opened afterwards follow it even if it
  cannot be remembered, and a failed save is shown through `ThrownExceptions` without ending
  the queue.
- The Language choice on the same page is applied in the property pipeline, outside the
  command (`AppearanceSettingsViewModel.TryApplyLanguage`), so it takes effect at once even
  while an earlier save runs. Only saves are queued with `Execute` + `Concat`
  (`SaveLanguageCommand`). When applying throws, the culture is set back once to the language
  that was applied, the failed choice is never saved, and the selection is reverted on the
  next dispatcher turn (`Dispatcher.UIThread.Post`), so Avalonia finishes the RadioButton
  gesture before the radios are re-checked. The pipeline filters on the applied language
  rather than `DistinctUntilChanged`, which drops both the revert and repeated picks. An apply
  failure takes priority over a save failure in `LanguageError`.
- Application use cases run on the thread pool through `BackgroundWork.RunAsync` (#190):
  `ReactiveCommand.CreateFromTask` starts its body on the UI thread and the
  Microsoft.Data.Sqlite async methods complete synchronously, so awaiting a handler directly
  would freeze the window and its progress bar (startup's database work in `App` runs the
  same way). UI state (filters, sort, selection, parameters) is read on the UI thread before
  the call, and the work reads or writes no mutable ViewModel state or control (`SyncViewModel` copies its
  token into a local, because its `finally` clears `_cts`). UI work that needs the UI thread,
  such as a native save dialog, runs after the `await`.
- Subscribe to `ThrownExceptions` before the first `Execute`, so an exception from the
  initial load is shown.
- Use `InvokeCommand` from property pipelines instead of `Subscribe` in setters (no
  undisposed subscriptions); while inactive nothing listens, and activation loads the page.
- Progress uses scheduler-dispatched callbacks (`ImmediateSequencer` in tests,
  `MainThreadScheduler` in production). `Progress<T>` posts through
  `SynchronizationContext.Post`, which raced on macOS (callback after the `await`).
- Sorting cycles ascending → descending → unsorted. The same column keeps the page; a
  different column, or any committed column filter, resets to page 1.
- After a save the list is refreshed; a failed refresh is reported alongside the
  successful save, so a stale list is never shown silently. A failed import still reloads
  (it may have stored part of the report), then restores the import error.
- Update check on activation guards `CanExecute` explicitly (`Execute()` ignores it), so
  re-activation never restarts the check and wipes `Downloaded`/`Dismissed` state. The
  download is started through `BeginUpdateCommand`, not awaited, so "What's new" stays
  usable. Velopack applies a downloaded update on next launch by default
  (`WaitExitThenApplyUpdates` would kill a still-running app after 60 s).
- Text built from resources is re-raised after a language switch, without a reload.
- When the built-in release notes cannot be read, What's new shows a localized message, not
  the technical error (`WhatsNewSettingsViewModel`): the notes ship with the app.
- Settings > What's new and the update dialog both render each version through
  `ReleaseNoteCardView`, so they cannot drift. The release date uses `DateDisplay` and is
  formatted when the notes load, so a Region format change shows after a reload.

**Old data folder warning (temporary)**
- Versions affected by #326 could write data to `./Rentier`. On Linux, `StrayDataFolder`
  finds a `rentier.db` there and `MainWindow` shows a warning until the folder is moved.
- It warns and never moves: the current folder may already hold a second database, and a
  half-finished move could lose filings.
- It only finds the folder when the app starts from the same directory as before.
- Remove it (type, registration, bar, string) two or three releases after the #326 fix ships.

**Views**
- `SyncView` code-behind auto-scrolls the log (accepted: Avalonia has no built-in
  conditional auto-scroll behaviour; the lambda holds no logic). It scrolls only when the
  user is at or near the bottom.
- The payment-reference cell remembers the last value sent for its row (`Tag`), so Enter
  followed by LostFocus does not submit twice; a recycled cell for another row does not
  match on `Id`. Editable and locked rows use different controls: a read-only `TextBox`
  looks editable and swallows keystrokes (#65).
- `PathIcon` fills geometry, so icons use closed shapes only.
- Pager indicators have a `MinWidth`: measured as "… 1 of 1" first, they were clipped once
  the total grew.

**Payment notes editor (`FilingsViewModel`, `FilingNotesEditorViewModel`, #347)**
- The editor is an inline card above the grid, not a dialog: a refused save keeps the typed
  text and shows its error next to it, and the view can be tested headless.
- The grid, bulk toolbar and pager are disabled while it is open, so the filing cannot change
  status from this page between opening and saving, and the edited row stays on screen.

## Consequences

The sync-over-async in `Program` is the only exception to CLAUDE.md rule 4.
