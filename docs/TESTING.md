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
| UI — ViewModel | `Rentier.UnitTests` | xUnit v3 + FluentAssertions + `ImmediateSequencer` | _(none)_ | `build` matrix |
| UI — Headless view | `Rentier.UnitTests` | Avalonia.Headless.XUnit (`[AvaloniaFact]`) | `Category=UI` | `build` matrix |
| Integration — adapters | `Rentier.Infrastructure.Tests` | xUnit v3 + SQLite `:memory:` + Verify | `Category=Integration` | `integration-tests` |
| E2E — scenarios | `Rentier.Scenarios.Tests` | xUnit v3 + production DI + fakes | `Category=Integration` | `integration-tests` |
| Release tooling + workflow contracts | `Rentier.ReleaseNotes.Tests` (in `.github/tools/`; it and the tool are not in `Rentier.slnx`) | xUnit v3 + FluentAssertions | _(none)_ | `release-tools.yml` (when the tooling, release workflows or PR template change) |
| Comment ratchet tool | `Rentier.CommentLint.Tests` (in `.github/tools/`; it and the tool are not in `Rentier.slnx`) | xUnit v3 + FluentAssertions | _(none)_ | `release-tools.yml` |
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
- Every new handler registered and resolved in `DiRegistrationSmokeTests`. That test has its own
  container, so it does not check `CompositionRoot`; `CompositionRootValidationTests` does, for
  handlers that a type registered by its class injects.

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
- Inject `ImmediateSequencer.Instance` — a Reactive test with the real scheduler is a false green.
- Activate via `using var _ = vm.Activator.Activate()`.
- Per ViewModel: initial state / loaded state / failure state / command `CanExecute` gating /
  navigation via captured delegate.

**Headless view tests (`[AvaloniaFact]`):**
- Smoke only: construct the real View + real ViewModel, verify it renders and key bindings resolve.
- Do not script click-flows here — flow logic belongs in ViewModel tests.

---

## 2.4 E2E — scenario tests

`Rentier.Scenarios.Tests` is the real E2E suite. It builds the service provider from the
**production `CompositionRoot`/`AddInfrastructureServices`**, overriding only true externals:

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
A full run takes ~3.5 minutes. The PR check fails below the break threshold (92%,
`thresholds.break` in `stryker-config.json`), and the score is posted as a PR comment that is
updated on each push, next to the coverage one.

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
  │          macOS only: extra step runs MacOsCredentialStoreTests (Integration, real Keychain)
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

Tests that need a real OS credential store call `CredentialStoreSkip.RequireMacOs()` (or the
Windows/Linux variant) first, so they report Skipped, not Passed, elsewhere. Each carries
`Timeout = 30_000`: the stores ignore the cancellation token, but xUnit v3 fails the test on
timeout even then, so a hung `security` call fails instead of stalling the job. The macOS
Keychain tests are `Integration` but run in the `build` matrix on macOS, because
`integration-tests` runs on Ubuntu only.

`integration-tests` runs with `TZ=America/Los_Angeles`. On a UTC machine the local and UTC times are
equal, so a date wrongly taken from the local time zone would pass. To reproduce locally on Linux or
macOS, set the same `TZ` before `dotnet test`.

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
| Claude Code skill, rule, agent or hook (`.claude/`) | Routing and/or lift cases in `evals/cases/`, then `npm run stamp` |
| Agent mistake caught in review | An eval case that reproduces it |

---

## Claude Code asset evals

`evals/` evaluates the repo's **Claude Code assets**, not the app: the `.claude/skills`,
`.claude/rules`, `.claude/agents`, `.claude/hooks`, `.claude/settings.json` and `CLAUDE.md`. It
answers two questions after you edit one of them: does the right asset still fire for the
prompts it is meant for (**routing**), and does it still make Claude's answers or code
better than having no asset at all (**lift**)?

There is **no CI job**: it drives your own Claude subscription via the real `claude -p`, on your
machine or in a Claude Code cloud session. It lives outside `Rentier.slnx` as a small Node project
with exact-pinned [promptfoo](https://promptfoo.dev).

### Running

```bash
cd evals
npm ci                                   # once; needs Node 22.22+ (promptfoo's minimum), npm 11 (npm 10 rejects the lockfile), git, dotnet, pwsh 7, graphify
npm test                                 # the harness's own unit tests (no Claude calls)
npm run eval                             # every case, Sonnet 5.6, 3 runs each
npm run eval -- --case <id> --repeat 1   # one case, one run, while writing it
npm run stamp                            # every case on Opus 5.6, 3 runs; writes results/stamps.json
npm run stamp -- --changed               # only what a typical change needs (see "What to run")
npm run stamp -- --resume                # after errors: run only the cases that errored, then stamp
npm run stamp -- --max-wait 300          # wait up to 300 minutes for a usage limit to reset (default 10)
```

Exit codes: `0` all cases pass, `1` a case failed, `2` a run **errored**, `3` usage or harness error.
The summary lists, for every run, the skills, agents and rules that fired, and the minutes of Claude
time each case took.
Per-run transcripts (`stream.jsonl`, `stderr.txt`) land in `evals/results/raw/runs/` (gitignored).

### What to run

| Change | Run | Then |
|--------|-----|------|
| One skill or agent | `npm run stamp -- --changed` | Commit the stamps with the change |
| A global input (`CLAUDE.md`, settings, a rule, a hook, `evals/`) | `npm run stamp -- --changed`: adds the tax and `CLAUDE.md` cases | The other stamps stay stale: commit with `Eval-Skip: full stamp before release` |
| Before a release, or a new model | `npm run stamp`, off-peak, with `--max-wait 300` if it may hit the limit | Commit the stamps |

Someone starts these by hand, on their machine or in a Claude Code cloud session: they use a personal
Claude subscription, so CI cannot. A cloud clone can be shallow; run `git fetch --unshallow` first,
because cases pin older commits. The cloud image may ship npm 10, so install with `npx npm@11 ci`.
Make all edits first: any later edit to a global input makes every stamp stale again.

Routing cases stay at 3 runs because dispatching varies between runs, but they are cheap: a run ends
as soon as the expected asset fired. The `without` variant runs for lift cases only.

### How a run works

`run.js` first **freezes** its inputs: it copies `CLAUDE.md`, `.claude/` and `evals/` (as git sees
them, so gitignored files stay out) to a temporary folder. Every run takes its config and its case
from that copy, so editing a skill while an eval runs cannot leak into it.

1. A throwaway git worktree is checked out at the commit the case pins (the **fixture**), under
   `%TEMP%/rentier-evals` (override: `EVALS_WORKTREE_ROOT`; keep for debugging: `EVALS_KEEP_WORKTREES=1`).
2. `CLAUDE.md` + `.claude/` from the frozen copy of your working tree are copied over it, so your
   uncommitted asset edit is what gets evaluated. For a lift case's `without` variant, the case's
   assets are deleted from that copy. The fixture's own `evals/` is removed, because it holds hidden
   tests and expected answers. Lift and code-change cases also get a checkout with no git history, so
   neither the deleted asset nor the hidden tests can be read back with `git show`.
3. `claude -p --output-format stream-json` runs in the worktree, isolated from your own setup:
   `--setting-sources project,local`, `--strict-mcp-config` with no servers, no auto-memory, no
   session persistence. Permissions are a strict allowlist (Read, Edit, Write, Grep, Glob, Skill,
   Agent, `dotnet build|test|format`); web, `gh`, `git push` are denied. All project hooks fire.
   With `runAs`, the session starts as that agent (`claude --agent`), on the model of the eval run.
   A routing case without `notFires` ends once the expected asset fired.
4. The trace gives the Skill and Agent tool calls; a Skill call counts once it succeeded. An injected `InstructionsLoaded` hook records
   which `CLAUDE.md` / `.claude/rules/*` were loaded (stream-json alone does not show this).
5. Code-change cases: `holdout/` is copied in only **after** the session, then `dotnet test` runs.
6. The worktree is removed (stray background processes, e.g. the graphify build, are killed first).
   What could not be removed, such as a locked folder on Windows, is removed by the next eval.
   Worktrees kept with `EVALS_KEEP_WORKTREES=1` are never removed for you.

A usage limit pauses every run until it resets, if that is within `--max-wait`; otherwise the runs
still queued end as errors at once. API overload is retried twice. Each repeat starts from a new worktree.

### Grading

| Case kind | One run passes when… | Case verdict |
|-----------|----------------------|--------------|
| `routing` | `expect.fires` fired (and nothing in `expect.notFires` did) | ≥ 2 of 3 runs pass |
| `knowledge` | every `expect.regex` matches the final answer, no `expect.notRegex` does (score = fraction met) | ≥ 2 of 3 runs pass |
| `code-change` | the holdout tests all pass and no existing test file was edited (unless `allowTestEdits`) | ≥ 2 of 3 runs pass |
| any, with `lift: true` | — | mean score *with* the assets ≥ mean score *without* them, and ≥ the score stored with the last stamp |

A usage limit, timeout, crash, failed `dotnet restore`, a run where the eval settings were not
applied, or a case/variant with fewer (or more) runs than requested is an **error**, not a fail:
it says nothing about the asset, so the assets that case covers are not stamped. The others still are.

A code-change run only scores when `dotnet test` exits cleanly: a timeout, a build failure or a
non-zero exit with no failing test scores 0, so a broken run can never earn lift credit.

### Writing a case

`evals/cases/<id>/case.yaml` (the folder name is the id):

```yaml
id: tax-deadline-weekend
description: The deadline rule is explained with the weekend/holiday shift
kind: knowledge              # routing | knowledge | code-change
assets: [skill:rentier-tax-rules]   # skill:<n> | rule:<n> | agent:<n> | hook:<n> | claude-md
commit: <full 40-char SHA>   # the fixture, a commit on main; re-baselining is a deliberate commit
lift: false                  # knowledge/code-change only: also run with the assets removed
timeoutSec: 300              # default 300 (900 for code-change)
runAs: orchestrator          # optional: the agent to run as; needs agent:<name> in assets, not with lift
extraAllow: []               # extra permission rules this case needs, e.g. "Bash(graphify *)"
prompt: |
  ...
expect:
  fires: skill:rentier-tax-rules            # routing
  notFires: [skill:ef-core]                 # routing, optional; the session then runs to its end
  noEdits: true                             # routing/knowledge, optional: any changed file fails the run
  regex: ['30 days', 'next business day']   # knowledge (case-insensitive)
  notRegex: []                              # knowledge, optional
  holdout:                                  # code-change; files in holdout/ mirror repo paths
    project: tests/Rentier.UnitTests
    filter: FullyQualifiedName~EvalHoldout
  allowTestEdits: false                     # code-change, optional
```

A lift case is only useful when the run *without* the asset can fail. Before writing one, search
`CLAUDE.md`, `docs/`, the other skills and rules, and every file the prompt opens for the fact:

- Ask for a fact that only the asset states (a name, a value, a ruling that differs from common
  practice), and note in the case where the asset states it.
- For a rule, name one file that loads the rule but does not show the answer, and tell the run to
  open nothing else.
- Let the model say "not documented", so a good guess does not score as knowledge.
- Check that without < with in an unstamped run (`npm run eval -- --case <id>`). If no such fact
  exists, drop the case, or set `lift: false` and say in the case why it stays as a smoke check.

A routing case can also guard against over-triggering: `fires` names the asset that should answer
and `notFires` the one that should stay quiet (e.g. `arch-routing-not-tax-review`).

An agent needs two kinds of case. A routing case with `runAs: orchestrator` checks that work reaches
it, which depends on its description. A knowledge case with `runAs: <agent>` asks for a decision at
the edge of its role, which depends on its instructions.

Routing prompts may be **inspired** by real sessions, but rephrase them: never commit transcript
text (the repo is public). Safety-critical assets get hand-written correct answers. Every agent
mistake you catch becomes a new case.

### Stamps and the commit gate

`evals/results/stamps.json` records, per asset, the hash of its files, the hash of the **global
inputs** (`CLAUDE.md`, `.claude/settings.json`, `.claude/rules/**`, `.claude/hooks/**`, and
`evals/` minus results, tests and docs), the model, and its cases' verdicts. Hashes ignore
line endings (in every text file, so a CRLF checkout and the LF index agree), trailing whitespace and blank-line runs. Comments are ignored only where nothing
reads them: YAML and JSON are parsed first (so text inside a case's `prompt: |` always counts),
and PowerShell drops full-line `#` / `<# #>` comments outside here-strings. Markdown and JS are
not comment-stripped: Claude reads skills, rules and agents verbatim, comments included.

`npm run stamp` stamps each asset whose cases all ran and passed, so one usage-limit error does not
discard the run: `npm run stamp -- --resume` repeats only the cases that errored and stamps from both
runs together. A case that failed is not repeated. Resuming works only while the inputs stay
unchanged. The tax cases run first, because a limit cuts off whatever runs last.

It stamps the hashes of the frozen inputs its runs used. If `CLAUDE.md`, `.claude/`
or `evals/` changed while it ran, it writes no stamp and asks you to re-run.

`.claude/hooks/eval-gate.ps1` runs before any `git commit` Claude makes, from the Bash or the PowerShell tool; a command that
only mentions one is ignored (`.claude/hooks/lib/git-commit-detect.ps1`, shared with the format and
comment gates). It first works out what
the commit will record: the staged content for a plain `git commit`, or the working tree when the
same command stages everything (`git add -A`, `git add .` at the root, `git commit -a`). It then
reads the cases, `stamps.json` and the assets all from that one snapshot, so a stamp can only
approve the content that is actually committed. If the commit touches an asset that has cases
(or any global input) and that asset's stamp is not current, the commit is blocked until you run
`npm run stamp` and stage `stamps.json`. A command that would mix staged and unstaged eval files
(e.g. `git add` of some of them), or that changes the index in ways the gate cannot predict
(`git rm`, `git commit <paths>`, ...) while eval files have pending changes, is blocked too:
stage in a separate command, then commit. A commit message line
`Eval-Skip: <reason>` lets it through and leaves the stamp stale. The gate only checks stamps,
it never runs evals. Assets without cases are not gated.

### Known limits

- Rule routing depends on the injected `InstructionsLoaded` hook. If a Claude Code update stops
  firing it in `-p` mode, every run errors ("eval --settings file was not applied") rather than
  silently passing.
- No judgement grader yet (planned: a fixed Haiku judge); graders are trace, regex and holdout tests.
- `Eval-Skip` is read from the command text; a message given with `git commit -F <file>` is not inspected.
- The gate is a Claude Code hook: it gates commits Claude makes, not ones typed in a terminal.
- `npm audit` flags promptfoo's transitive `socket.io-client`; the harness is a development tool and not
  shipped. Upgrade promptfoo when a fixed release lands.

---

## Naming and structure

- `MethodName_StateUnderTest_ExpectedBehavior`
- Arrange-Act-Assert, separated by blank lines (no `// Arrange` marker comments: comments inside method bodies are banned, see `docs/adr/0001-code-comments.md`); one behavior per test.
- Tests must be runnable in any order, in parallel (except `[AvaloniaFact]` which requires serialized context).
- Bug fix → failing regression test first, then fix.
