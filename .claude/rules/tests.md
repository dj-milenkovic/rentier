---
paths:
  - "tests/**"
---

# Rentier test project rules

- Framework: **xUnit + FluentAssertions + NSubstitute**.
- Naming: `MethodName_StateUnderTest_ExpectedBehavior`.
- **`tests/Rentier.UnitTests`** — Domain tests use no mocks (test pure logic).
  Application tests mock repositories/ports with NSubstitute — never mock the code
  under test.
- **`tests/Rentier.Infrastructure.Tests`** — use SQLite `:memory:` (kept-open
  connection) for all repository and migration tests; never EF InMemory. Real
  parsers/serializers against fixture files. Integration tests are tagged
  `[Trait("Category", "Integration")]` (matches CI's `--filter` usage).
- **`tests/Rentier.Scenarios.Tests`** — end-to-end scenarios spanning multiple
  layers; prefer realistic fixture data over mocks where practical.
- **`.github/tools/Rentier.ReleaseNotes.Tests`** — the release tool's tests and the workflow /
  PR-template contract tests. Not in `Rentier.slnx`: run it directly (`dotnet test <its folder>`);
  CI runs it in `release-tools.yml`.
- **`.github/tools/Rentier.CommentLint.Tests`** — the comment ratchet tool's tests. Same as
  `Rentier.ReleaseNotes.Tests`: not in `Rentier.slnx`, run directly, CI runs it in `release-tools.yml`.
- **`tests/Rentier.Tests.Common`** — shared builders/fixtures; put reusable test
  data here instead of duplicating across projects.
- One behavior per test; Arrange-Act-Assert; avoid multiple assertions per test
  (write separate tests instead); tests must be runnable in any order/parallel.
- Consult `.claude/skills/rentier-unit-tests`, `rentier-ui-tests`, or
  `rentier-integration-tests` depending on which layer you're testing, and
  `.claude/skills/csharp-xunit` for xUnit-specific patterns (data-driven tests, etc).
- **No comments inside test bodies.** Separate Arrange / Act / Assert with blank lines and
  say what a test proves in its name (`MethodName_StateUnderTest_ExpectedBehavior`). Exception:
  hand-computed expected-value derivations in tax tests, and the date, time-zone, calendar or
  count arithmetic behind an expected literal in other tests, stay. See
  `docs/adr/0001-code-comments.md`.
