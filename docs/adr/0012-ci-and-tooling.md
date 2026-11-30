# 0012. CI, dependency updates, mutation testing and Claude Code hooks

- Status: Accepted
- Date: 2026-11-30

## Context

CI runs on GitHub Actions; contributors (human and Claude Code) need fast local feedback
that matches CI.

## Decision

**CI (`.github/workflows`)**
- Third-party actions are pinned to commit SHAs with a `# vX.Y.Z` comment that Dependabot
  reads. PR comments (coverage, mutation report) are posted with the preinstalled `gh`
  CLI, not a third-party action, because those jobs hold `pull-requests: write`; the
  marker matches the one `sticky-pull-request-comment` used, so old comments are reused.
- SonarCloud needs full history (`fetch-depth: 0`). The job first checks that the token
  secret exists: Dependabot and fork PRs get no secrets, and the scanner would otherwise
  fail with a cryptic `sonar.token=` error. Analysis is skipped when no coverage exists.
- Untrusted PR fields (title, body) are passed through the environment, never
  interpolated into scripts.
- Release tooling in `.github/tools` is not in `Rentier.slnx`; `release-tools.yml` formats and
  tests each project separately (formatting the test project does not check the tool).
  The comment lint (`Rentier.CommentLint`) is checked by the CI lint job.

**Dependabot**
- Avalonia, ReactiveUI and ReactiveUI.Avalonia move as one group (ReactiveUI.Avalonia is
  compiled against an exact ReactiveUI and pins an exact Avalonia). The test stack
  (xunit.v3, FsCheck, MTP, coverlet) is a group too. Other minor and patch updates share
  one PR; families are excluded from it so a package never lands in two PRs. Commit
  prefixes (`chore(deps):`, `ci(deps):`) satisfy the PR-title linter.
- `SQLitePCLRaw` is pinned to a patched native build, overriding EF Core's transitive
  2.1.11 (GHSA-2m69-gcr7-jv3q).

**Mutation testing (`stryker.yml`)**
- Runs on every PR (no `paths:` filter) so the required check always reports; a `changes`
  job skips the run (a skipped job passes a required check) unless the PR can affect the
  score: Domain code, the Domain and Application tests, `Rentier.Tests.Common`, or the
  mutation setup. Change detection fails closed (runs anyway).
- Stryker is pinned in `.config/dotnet-tools.json` (an unpinned install once picked up a
  release that rejected the config) and runs from the test project directory (at the root
  it detects the solution and refuses a single project).
- The workflow judges the score itself (Stryker can fail for other reasons after writing the
  report) and always writes one summary, so a failed run replaces an old "passes" comment.

**Claude Code hooks (`.claude/hooks`)**
- Hooks run with `pwsh` on every OS, fail open (exit 0) but never silently.
- `format-on-edit.ps1` formats whitespace in the edited C# file only
  (`dotnet format whitespace --folder`, no MSBuild load), and never touches EF migrations.
- `format-gate.ps1` and `comment-gate.ps1` block a `git commit` (exit 2) when CI's format
  or comment check would fail, and only when C#/build inputs changed.
- `graphify-session.ps1` keeps a per-checkout knowledge graph current (worktrees included;
  `graphify-out/` is gitignored), building in a detached background worker that survives
  the hook (on Unix via `setsid`/`nohup`, since `Start-Process` pipes would SIGPIPE it),
  with `PYTHONHASHSEED=0` for deterministic clustering, and records the HEAD it built and
  its outcome so the next session can report a failed build.

## Consequences

Workflow changes that touch release packaging must keep `ReleasePackagingContractTests`
green.
