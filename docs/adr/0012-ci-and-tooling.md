# 0012. CI, dependency updates, mutation testing and Claude Code hooks

- Status: Accepted
- Date: 2026-12-17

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
- Every `actions/checkout` sets `persist-credentials: false`, so later steps (build tools,
  third-party actions, jobs holding `pull-requests: write`) cannot read `GITHUB_TOKEN` from
  `.git/config`. The one exception is the `tag` job in `auto-release.yml`: it needs the
  persisted credential for `git push origin <tag>`, runs only git commands and no third-party
  code after checkout, and the push path cannot be exercised before a real release (`dry_run`
  exits first), so it keeps the default rather than shipping an untested auth change (#298).
- Release tooling in `.github/tools` (`Rentier.ReleaseNotes`, `Rentier.CommentLint` and their
  test projects) is not in `Rentier.slnx`; `release-tools.yml` restores, formats, checks for
  vulnerable packages and tests each project separately (formatting the test project does not
  check the tool). The CI `lint` job also runs the comment ratchet (`check`,
  [0001](0001-code-comments.md)) so a new inline comment fails the PR.

**Dependabot**
- Avalonia, ReactiveUI and ReactiveUI.Avalonia move as one group (ReactiveUI.Avalonia is
  compiled against an exact ReactiveUI and pins an exact Avalonia). EF Core, `Microsoft.Extensions`
  and the test stack (xunit.v3, FsCheck, MTP, coverlet) are groups too. Other minor and patch
  updates share one PR; families are excluded from it so a package never lands in two PRs. Commit
  prefixes (`chore(deps):`, `ci(deps):`) satisfy the PR-title linter.
- `SQLitePCLRaw.bundle_e_sqlite3` is pinned centrally in `Directory.Packages.props` to a patched
  native build, overriding EF Core's transitive 2.1.11 (GHSA-2m69-gcr7-jv3q); the pin is kept
  while the transitive version is the vulnerable one.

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
- Hooks run with `pwsh` on every OS and fail open (exit 0) but never silently: a missing tool
  prints a warning. `planner-write-guard.ps1` is the deliberate exception: it is scoped to the
  `planner` agent through its frontmatter, blocks any write outside `.handoff/`, and fails
  closed on anything it cannot verify, because a guard that cannot see its target must not
  wave the write through.
- `.claude/settings.json` starts each script through `${CLAUDE_PROJECT_DIR}`, because hooks run in the
  session's current directory: with a relative path, a `cd evals` made every script fail to start,
  which Claude Code treats as non-blocking, so the commit gates were off. The gates match `Bash` and
  `PowerShell`, since on Windows Claude can commit from either tool.
- `format-on-edit.ps1` formats whitespace in the edited C# file only
  (`dotnet format whitespace --folder`, no MSBuild load), and never touches EF migrations.
- Three hooks block a `git commit` (exit 2); the first two only when their CI check would fail:
  `format-gate.ps1` (CI's format check; only when C#/build inputs changed), `comment-gate.ps1`
  (the comment ratchet, [0001](0001-code-comments.md); it reads the working tree, CI is the
  authority) and `eval-gate.ps1` (a changed eval-covered Claude asset whose stamp in
  `evals/results/stamps.json` is stale, unless the commit message carries `Eval-Skip: <reason>`;
  it only checks stamps and never runs evals).
- The three gates share one detector, `Test-GitCommitCommand` in
  `.claude/hooks/lib/git-commit-detect.ps1`. It reads the command as a shell would and looks at
  the command word of each statement, because matching the text anywhere blocked commands that
  only mentioned a commit (a `grep`, a PR body), which taught agents to work around the gates.
  When it cannot parse a command it falls back to the text match: a needless check is cheaper
  than a missed one.
- `graphify-session.ps1` keeps a per-checkout knowledge graph current (worktrees included;
  `graphify-out/` is gitignored). When HEAD moved, session start waits up to 90 s for the
  incremental refresh and says so if the graph is still stale. The build runs in a detached
  background worker that survives the hook (on Unix via `setsid`/`nohup`, since `Start-Process`
  pipes would SIGPIPE it), with `PYTHONHASHSEED=0` for deterministic clustering, and records
  the HEAD it built and its outcome so the next session can report a failed build.
- The agent workflow and the test and eval conventions are documented in
  `docs/AGENTIC-WORKFLOW.md` and `docs/TESTING.md`; this ADR does not restate them.

**Claude Code asset evals (`evals/`)**
- We keep our own promptfoo-based harness and do not adopt Microsoft Vally. A spike with
  Vally 0.23.0 (#312) ported four cases and ran them in both harnesses. The conditions for
  adopting it were the same verdicts, no lost guarantee, and clearly less code; none was met:
  - Two of four verdicts differed. Grading was not the cause: the model behaved differently
    between runs, and three runs cannot separate chance from a real difference.
  - Vally passes a case only when every run passes (ours: 2 of 3), and its `run-command` grader
    passes when a test filter matches no tests.
  - No Claude Code executor can be installed: its release notes mention a `claude-cli` plugin
    (0.9 to 0.12), but it is not on public npm. Vally could replace about 500 lines, but we would
    maintain an executor and keep the code that runs Claude, the stamps, the commit gate and the
    lift rule.
- Vally is still changing quickly: 18 of the 21 releases from 0.3 to 0.23 list breaking changes, and
  0.22 replaced the pass rule.
- Its confidence intervals and McNemar test need an LLM judge, which cannot use the Claude
  subscription the evals run on.
- `vally lint` alone is not worth a dependency: its only finding was one skill over 500 lines.
- Look again if the `claude-cli` executor is published, Vally reaches 1.0, or we need LLM-judged
  answers.

## Consequences

Workflow changes that touch release packaging must keep `ReleasePackagingContractTests`
green.
