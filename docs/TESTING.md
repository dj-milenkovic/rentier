# Rentier Testing Guide

Financial correctness is the highest priority. A rounding bug is a legal problem, not a
UI glitch. This guide describes the five test types the project uses, their frameworks,
rules, trait/CI contract, and the "when you add X, you add Y" checklist.

---

## Test types and frameworks

| Type | Project | Framework | Trait | CI job |
|------|---------|-----------|-------|--------|
| Unit — Domain | `Rentier.UnitTests` | xUnit v3 + FluentAssertions + FsCheck | _(none)_ | `build` matrix |
| Unit — Application | `Rentier.UnitTests` | xUnit v3 + FluentAssertions + NSubstitute | _(none)_ | `build` matrix |
| UI — ViewModel | `Rentier.UnitTests` | xUnit v3 + FluentAssertions + `ImmediateScheduler` | _(none)_ | `build` matrix |
| UI — Headless view | `Rentier.UnitTests` | Avalonia.Headless.XUnit (`[AvaloniaFact]`) | `Category=UI` | `build` matrix |
| Integration — adapters | `Rentier.Infrastructure.Tests` | xUnit v3 + SQLite `:memory:` + Verify | `Category=Integration` | `integration-tests` |
| E2E — scenarios | `Rentier.Scenarios.Tests` | xUnit v3 + production DI + fakes | `Category=Integration` | `integration-tests` |
| Release tooling + workflow contracts | `Rentier.ReleaseNotes.Tests` (in `.github/tools/`; it and the tool are not in `Rentier.slnx`) | xUnit v3 + FluentAssertions | _(none)_ | `release-tools.yml` (when the tooling, release workflows or PR template change) |
| Mutation | _(Stryker.NET)_ | dotnet-stryker | _(n/a)_ | `stryker` (Domain PRs + weekly) |

**Speed contract:** no-trait tests < 5 s total, zero I/O, zero threads blocked.

---

## 2.1 Unit tests — Domain & Application

**Domain rules (non-negotiable):**
- No mocking framework — ever. External data enters as values or `Func<>` delegates.
- Exact `decimal` assertions: `.Should().Be(1234.56m)` — never tolerance-based, never double.
- Every financial rule gets *both* an example test (`[Theory]` with hand-computed values,
  ideally cross-checked against Poreska uprava worked examples) *and* a property test for the invariant.
- Filing status machines: enumerate the **full transition matrix** — every valid and every
  invalid pair, not just the happy chain.

```csharp
// Example-based: values hand-computed from a worked Poreska uprava example
[Theory]
[InlineData(100.00, 117.5432, 15.00, 1763.15)]
public void ComputeTax_KnownCase_MatchesHandCalculation(
    decimal grossUsd, decimal nbsRate, decimal whtPct, decimal expectedRsdTax) { … }

// Property-based: the invariant no example test can prove
[Property]
public Property WithholdingCredit_NeverExceedsSerbianTax(PositiveDecimal gross, Rate rate)
    => (TaxCalc.Credit(gross, rate) <= TaxCalc.SerbianTax(gross, rate)).ToProperty();
```

**Application handler rules:**
- One test class per handler.
- Mandatory case set: happy / not-found / validation-failure / `Received(1)` interaction / error-propagation.
- Assert **both** `Result` branches.
- Every new handler registered in `DiRegistrationSmokeTests`.

---

## 2.2 Integration tests — Infrastructure adapters

**Rules:**
- Real SQLite `:memory:` (kept-open connection) — never EF InMemory (it lies about FK/unique/converter semantics).
- New migration → new schema smoke test + upgrade-from-baseline test.
- Repository minimum: found / not-found / constraint violation / `DateOnly` + `decimal` round-trip.
- **No real network.** NBS fetcher tested against canned HTML/XML via fake `HttpMessageHandler`.
  Keep one canned fixture per known NBS format change as a regression corpus.
- Parser bugs: add the offending IBKR CSV as an embedded-resource fixture before fixing.
- Serializer: structural asserts for logic, Verify snapshots for full-document regression.

```csharp
public sealed class FilingRepositoryTests : IAsyncLifetime
{
    private readonly SqliteConnection _conn = new("DataSource=:memory:");

    public async ValueTask InitializeAsync()
    {
        await _conn.OpenAsync();
        await using var ctx = CreateContext();
        await ctx.Database.EnsureCreatedAsync();
    }

    public async ValueTask DisposeAsync() => await _conn.DisposeAsync();

    private AppDbContext CreateContext()
        => new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_conn).Options);
}
```

---

## 2.3 UI tests — ViewModels + headless views

**ViewModel tests (no Avalonia needed):**
- Inject `ImmediateScheduler.Instance` — a Reactive test with the real scheduler is a false green.
- Activate via `using var _ = vm.Activator.Activate()`.
- Per ViewModel: initial state / loaded state / failure state / command `CanExecute` gating /
  navigation via captured delegate.

**Headless view tests (`[AvaloniaFact]`):**
- Smoke only: construct the real View + real ViewModel, verify it renders and key bindings resolve.
- Do not script click-flows here — flow logic belongs in ViewModel tests.

---

## 2.4 E2E — scenario tests

`Rentier.Scenarios.Tests` is the real E2E suite. It builds the service provider from the
**production `CompositionRoot`/`AddInfrastructureServicesAsync`**, overriding only true externals:

| External | Test override |
|----------|--------------|
| HTTP handler | canned NBS responses |
| Credential store | `FakeCredentialStore` |
| SQLite file | temp file (deleted after test) |
| Mail | fake / no-op |

**Required scenarios:**
1. Golden path: real IBKR CSV → import → rate fetch (canned) → tax computed → PP-OPO XML exported.
   Assert Verify snapshot of XML and exact `decimal` amounts on every tax field.
2. Deadline on a Serbian holiday → shifted correctly end-to-end.
3. Foreign WHT > 15% → credit capped in the exported XML.
4. Same CSV imported twice → idempotent (no duplicate filings).
5. Filing lifecycle Init→Filed→Paid through handlers; invalid transition rejected.
6. App-boot smoke: `DatabaseInitializer` against a temp file — fresh install and
   upgrade-from-previous-schema both complete without error.

Plus **one** `[AvaloniaFact]` full-app smoke test: app starts headless, main window renders,
navigation to each page doesn't throw. That's the entire pixels-level E2E budget.

---

## 2.5 Mutation testing (Stryker.NET)

Mutation-tests **every PR that can change the Domain score**, plus **weekly** and on demand.
Stryker mutates only Domain, but the whole `Rentier.UnitTests` project runs against the
mutants, so a PR triggers it when it touches:

- Domain code or the tests that kill its mutants: `src/Rentier.Domain/**`,
  `tests/Rentier.UnitTests/Domain/**`, `tests/Rentier.UnitTests/Application/**`
  (Application tests exercise Domain entities and services), `tests/Rentier.Tests.Common/**`;
- the mutation setup: `stryker-config.json`, `.config/dotnet-tools.json`, the workflow,
  `tests/Rentier.UnitTests/Rentier.UnitTests.csproj` and `Directory.{Build,Packages}.props`
  (test framework and MTP runner versions).
A full run takes ~3.5 minutes. The PR check fails below the break threshold, and the score
is posted as a PR comment that is updated on each push, next to the coverage one.

The `Stryker.NET — Rentier.Domain` check is meant to be a **required** status check, so the
workflow runs on *every* PR: a `Detect Domain changes` job skips mutation testing (skipped
counts as passed) when nothing relevant changed. Don't add a `paths:` filter to the trigger,
or PRs outside Domain would wait forever for a required check that never starts. If change
detection fails, mutation testing runs anyway (fail closed).

```bash
# Restore the pinned Stryker version from .config/dotnet-tools.json:
dotnet tool restore

# Run against Domain (from the test project directory, see below):
cd tests/Rentier.UnitTests
dotnet tool run dotnet-stryker --config-file ../../stryker-config.json --output ../../mutation-report
```

Config lives in `stryker-config.json` at the repo root. Break threshold: **90** (score was
92.5% when it was raised from 85; raise it again as the score improves, never lower it to
make a PR pass).
HTML/JSON reports are uploaded as the `mutation-report` artifact by `stryker.yml`; the
summary (score, verdict, per-file table) is shown on the run page and in the PR comment.

Gotchas (each of these has broken the weekly run before):
- **Run from `tests/Rentier.UnitTests`.** At the repo root Stryker finds `Rentier.slnx`,
  switches to solution mode and rejects a single test project.
- **`--output` is CLI-only.** It is not a valid `stryker-config.json` key, and Stryker
  rejects unknown keys.
- **Stryker is pinned** in `.config/dotnet-tools.json`. Bump it deliberately and run the
  workflow on the PR (it triggers automatically when the config, manifest or workflow changes).
- **CI's ReportGenerator and SonarScanner are pinned** in the same manifest
  (`rollForward: false`), and `ci.yml` runs them with `dotnet tool run`. Dependabot bumps
  them; because they share the manifest, each bump also triggers the Stryker run. Dependabot
  PRs get no SonarCloud secrets, so a SonarScanner bump is only exercised by the Sonar job
  after merge. Watch the first `main` run after merging one.
- The `dashboard` reporter needs a `STRYKER_DASHBOARD_API_KEY` secret. It is not
  configured, so don't add that reporter back without one.
- **Test runner is `mtp` (Microsoft Testing Platform), not `vstest`.** xUnit v3 runs tests
  in a separate process, so the VSTest runner can't capture per-test coverage ("coverage
  capture failed"). Without coverage, every mutant runs all 1,300+ unit tests, so a full
  run takes ~1 hour. With `mtp` it takes ~3 minutes. Stryker marks its MTP runner as
  *preview*. When it was introduced, its verdicts were checked by applying a killed and a
  survived mutant to the source by hand and running the tests. Don't switch back to
  `vstest` to "double-check": with xUnit v3 it can't activate mutants in the test process,
  so every mutant survives and it reports a false **0%**.
- **Don't use the `progress` reporter.** Its console progress bar crashes Stryker after the
  run when there is no real terminal (CI), before any report is written. Use `cleartext`.

---

## CI pipeline

```
lint (format + vulnerable-pkg gate)
  ├─ build   matrix: win/mac/linux   --filter "Category!=Integration"
  ├─ integration  ubuntu             --filter "Category=Integration"
  │               Infrastructure.Tests + Scenarios.Tests
  │               (migration tests fold in — no separate migration job)
  └─ (both upload coverage-* artifacts)
coverage merge (ReportGenerator)   includes integration coverage + ratchet step
sonar + quality gate
stryker.yml (Domain PRs + weekly)   mutation testing on Domain, break<90, PR comment
```

**Trait contract — a test in the wrong bucket is a CI bug:**

| Trait | Meaning | CI job |
|-------|---------|--------|
| _(no trait)_ | Fast unit / ViewModel test | `build` matrix |
| `[Trait("Category", "Integration")]` | Needs SQLite / HTTP / file I/O | `integration-tests` |
| `[Trait("Category", "UI")]` | Needs Avalonia headless app context | `build` matrix |

---

## When you add X, you add Y

| When you add… | Also add… |
|---------------|-----------|
| Domain entity or value object | Example `[Theory]` + `[Property]` tests |
| Filing status transition | Full transition matrix (all valid + all invalid pairs) |
| Application handler | Handler test class + `DiRegistrationSmokeTests` entry |
| Log call on a data path (parser, sync, handler) | `CapturingLogger<T>` test asserting the messages contain no sensitive value (amount, ticker, account id, host) |
| ViewModel or View | ViewModel tests + headless smoke |
| Repository | Integration tests (found / not-found / constraint / round-trips) |
| Migration | Schema smoke test + upgrade-from-baseline test |
| Parser bug fix | Offending IBKR CSV as embedded-resource fixture |
| Money-path change | Update the golden-path scenario + Verify snapshot |
| New NBS format | Canned fixture in the HTTP mock corpus |

---

## Naming and structure

- `MethodName_StateUnderTest_ExpectedBehavior`
- Arrange-Act-Assert; one behavior per test.
- Tests must be runnable in any order, in parallel (except `[AvaloniaFact]` which requires serialized context).
- Bug fix → failing regression test first, then fix.
