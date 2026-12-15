# Rentier — Claude Code Project Guide

## Identity
Rentier is a cross-platform **C# + Avalonia** desktop application that automates
**Serbian PP-OPO passive income tax filing** for foreign brokerage income (dividends,
interest). It parses IBKR Activity Statements, fetches NBS exchange rates, computes
15% Serbian tax with withholding credit, and exports submission-ready PP-OPO XML.
Financial correctness is the highest priority — treat every change touching money,
dates, or tax logic as safety-critical.

## Architecture: Clean Architecture (strict layering)
Dependencies only point inward. If you're about to put EF Core in Domain, or call a
repository directly from a ViewModel — stop and route through Application instead.

```
src/Rentier.Domain          no external dependencies — pure C# records & interfaces
src/Rentier.Application     references Domain only — CQRS commands/queries, IRepository interfaces
src/Rentier.Infrastructure  implements Application interfaces — EF Core, MailKit, HttpClient
src/Rentier.Desktop         Avalonia UI + composition root — UI code calls Application use cases only; only the bootstrap (Composition/, Program.cs, App.axaml.cs) may touch Infrastructure
```

Layer-specific constraints are auto-loaded from `.claude/rules/` based on which files
you're editing. Read `.claude/skills/clean-architecture/SKILL.md` for the full layer
map, ViewModel pattern, navigation model, and UX contracts before adding a feature.

## Directory Map
```
src/Rentier.Domain/          Entities, value objects (Money, MailboxCursor, HolidayConf), DomainException
src/Rentier.Application/     Commands/, Handlers/, Queries/, DTOs, IRepository interfaces
src/Rentier.Infrastructure/  Persistence (EF Core/SQLite), ExchangeRates (NbsExchangeRateFetcher), Parsing (IbkrCsvParser), Serialization (PpOpoXmlSerializer), mail sync (MailKit)
src/Rentier.Desktop/         Views/ (Avalonia XAML), ViewModels/, Composition/, Services/, Converters/, Dialogs/, Program.cs
tests/Rentier.UnitTests/           Domain + Application tests (no I/O)
tests/Rentier.Infrastructure.Tests/  EF Core/SQLite, parser, serializer integration tests
tests/Rentier.Scenarios.Tests/     End-to-end scenario tests
tests/Rentier.Tests.Common/        Shared test fixtures/builders
.github/tools/Rentier.ReleaseNotes(.Tests)/  Release-notes tool + its tests (not in Rentier.slnx; checked by release-tools.yml)
evals/                       Local evals for the Claude Code assets (promptfoo + real `claude -p`; Node, not in Rentier.slnx)
```

## Common Commands
```bash
dotnet restore Rentier.slnx
dotnet build Rentier.slnx --no-restore -c Release
dotnet format Rentier.slnx --no-restore   # fix formatting; the format-gate hook checks it on git commit

# Unit + Application tests (excludes integration)
dotnet test Rentier.slnx --filter "Category!=Integration"

# Infrastructure/migration integration tests
dotnet test tests/Rentier.Infrastructure.Tests --filter "Category=Integration"

# Run the desktop app
dotnet run --project src/Rentier.Desktop/Rentier.Desktop.csproj
```
PR descriptions follow `.github/pull_request_template.md`. Its `## Release note` section
(`### EN` + `### SR` bullets, written for users, Serbian in Latin script) becomes the PR's entry in the
app's What's new. It is required for `feat`/`fix`/`perf` titles unless the scope is internal
(`build`, `ci`, `claude`, `deps`, `dev`, `docs`, `release`, `test`), e.g. `fix(ci): ...`; leave
both empty for internal changes. See CONTRIBUTING.md → Release notes.

CI (`.github/workflows/ci.yml`) runs format + vulnerable-package check → migration tests
→ build/test matrix (Windows/macOS/Linux) → coverage merge → SonarCloud. The format gate is
enforced locally by the `format-gate.ps1` hook; match the rest before pushing
(`dotnet list Rentier.slnx package --vulnerable --include-transitive` catches the package gate).
The canonical remote is `github` (github.com/dj-milenkovic/rentier) — CI and PRs run there.

## Absolute Rules (non-negotiable)
1. **`decimal` only** for all monetary values, tax amounts, exchange rates, percentages.
2. **`DateOnly`** for all dates. Convert external `DateTime` only at the infrastructure boundary.
3. **No passwords in SQLite.** Always use the OS credential store.
4. **All async.** Every I/O method is `async Task<T>`. No `.Result`, no `.Wait()`.
5. **No UI thread blocking.** Use `ReactiveCommand.CreateFromTask`.
6. **Result pattern.** Infrastructure returns `Result<T, Error>`. No exception-as-flow-control.

## CQRS Pattern
When implementing a feature, create:
- A `*Command` record in `Rentier.Application/Commands/`
- A `*CommandHandler` in `Rentier.Application/Handlers/`
- Or a `*Query` + `*QueryHandler` for reads

## Domain Model Enforcement
- `Filing` status transitions are enforced in Domain: `init → filed → paid`. Invalid
  transitions throw `DomainException`.
- `Money` is a value object: `(decimal Amount, string Currency)`.
- `MailboxCursor` is a discriminated union via `abstract record`.

## Testing Standards
- xUnit + FluentAssertions + NSubstitute.
- Domain tests: no mocks — test pure logic.
- Application tests: mock repositories with NSubstitute.
- Infrastructure tests: SQLite `:memory:` with a kept-open connection — never EF Core InMemory.
- Naming: `MethodName_StateUnderTest_ExpectedBehavior`.
- See `.claude/skills/rentier-unit-tests`, `rentier-ui-tests`, `rentier-integration-tests` for detailed playbooks.

## Domain Knowledge
- PP-OPO deadline = payment date + 30 days, shifted to the next business day if it
  falls on a weekend or Serbian public holiday.
- Serbian public holidays are configured in the `HolidayConf` value object.
- Withholding tax credit cannot exceed computed Serbian tax (15%).
- NBS exchange rates are fetched per-date and cached in SQLite.
- IBKR CSV: only process "Dividends" and "Interest" activity sections.
- Before changing tax computation, deadlines, exchange-rate handling, or PP-OPO XML,
  consult `.claude/skills/rentier-tax-rules` — it documents the rules as implemented.

## Hooks

`.claude/hooks/*.ps1` are cross-platform (Windows/Linux/macOS) and run with `pwsh` (PowerShell 7+) — never `powershell`.
Hooks fail open (exit 0) but must never fail silently: print a warning when a required tool is missing.
`planner-write-guard.ps1` is scoped to the `planner` agent (its frontmatter) and blocks any
write outside `.handoff/`; unlike the others it fails closed.
The one deliberate commit block is `format-gate.ps1`: it stops a `git commit` while
`dotnet format Rentier.slnx --verify-no-changes` (CI's format gate) fails; fix with
`dotnet format Rentier.slnx --no-restore`, re-stage, and commit again.
`eval-gate.ps1` likewise blocks a `git commit` that changes an eval-covered asset (a skill,
rule, agent, hook, CLAUDE.md, `.claude/settings.json`, or `evals/`) whose stamp in
`evals/results/stamps.json` is stale: run `npm run stamp` in `evals/`, stage the stamps file,
and commit again, or add an `Eval-Skip: <reason>` line to the commit message. See
docs/TESTING.md → "Claude Code asset evals".

## Graphify

`graphify-out/` holds a per-checkout knowledge graph, kept current by
`.claude/hooks/graphify-session.ps1`: when HEAD moved, session start waits (up to 90 s) for the
incremental refresh, and says so if the graph is still stale. For codebase questions, use the
`graphify` skill before grepping or reading source.

## Where to Look Next
- **`.claude/rules/`** — path-scoped constraints for each layer (Domain, Application,
  Infrastructure, Desktop, Tests), auto-loaded only when you touch matching files.
- **`.claude/skills/`** — deep-dive playbooks (architecture, EF Core, async, xUnit,
  UI design/tests, package upgrades). Claude loads these on demand — invoke by name
  or let auto-matching trigger them.
- **`.claude/agents/`** — the agentic workflow: `orchestrator` → `planner` → `developer` →
  `qa` → `code-reviewer`, plus on-demand helpers `dotnet-janitor` and `dotnet-upgrade`. Start
  governed work with `claude --agent orchestrator`. Rules, gates and the tax-critical safety
  gate are in `docs/AGENTIC-WORKFLOW.md`; read it before changing an agent.
- **`README.md`, `docs/en-US/GETTING-STARTED.md`, `docs/en-US/IBKR-SETUP.md`,
  `docs/en-US/TAX-OVERVIEW.md`** — product and domain documentation (Serbian
  translations live in parallel under `docs/sr-RS/`).
- **`docs/TESTING.md`** — test types, frameworks, trait/CI contract, and the
  add-X-add-Y checklist. Read before writing or reviewing tests.
