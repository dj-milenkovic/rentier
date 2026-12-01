---
name: delete-comment
description: Audit code comments and remove them by category — delete tautologies and stale comments, turn excuse comments into issues, move decision records into ADRs under docs/adr/ — then tighten the comment ratchet. Use when the user runs /delete-comment, asks to clean up or audit comments, when the comment-gate hook or CI's "Check comment rule (ratchet)" step fails, or before adding a comment inside a method body. Takes an optional scope (a path, a project, or "all"; default: files changed on this branch).
---

# /delete-comment

The rule (ADR `docs/adr/0001-code-comments.md`): in C#, a comment may only sit **directly
above a type or member declaration**. Comments inside member bodies, trailing comments,
and comments inside parameter lists or initializers are banned. A ratchet enforces it:
`.github/comment-baseline.json` holds the allowed inline-comment count per file, and it can
only go down.

The tool: `.github/tools/Rentier.CommentLint` (run from the repo root):

| Command | Does |
|---|---|
| `dotnet run --project .github/tools/Rentier.CommentLint -- list` | every comment as TSV: `path`, `line`, `Declaration`/`Inline`, text |
| `… -- check` | CI gate: fails if any file's inline count differs from the baseline |
| `… -- strip --at <file>` | deletes the comment starting at each `path:line` in `<file>` (a `//` block is removed whole); never touches string literals |
| `… -- strip --inline` | deletes every inline comment in the repository |
| `… -- update` | rewrites the baseline; refuses to raise any count |

## Workflow

1. **Inventory.** Run `list`, filter to the scope (default: `git diff --name-only main...` C#
   files). Group consecutive `//` lines into one comment. Treat `Inline` rows as must-go;
   `Declaration` rows as must-justify.

2. **Classify every comment** into exactly one category. Read the surrounding code; never
   classify from the comment text alone.

   | Category | Test | Action |
   |---|---|---|
   | Tautology | The code (names, types, the test name, the asserted values) already says it: `// Step 2: Persist`, `// Arrange`, section dividers, `/// <summary>Gets the X.</summary>`, `<inheritdoc />` | delete |
   | Stale | Mentions work items (`T032`, `Feature 050`, `FR-008`, `SC-005`), history (`now`, `no longer`, `previously`, `moved out of`), or code that no longer exists | delete |
   | Excuse | Justifies a shortcut: `kept for test compatibility`, `fire-and-forget`, `silently skip`, `for now`, `workaround`, `backward compat`, a `Task.Delay` "to let it finish", a test that can't run in CI | delete **and** draft an issue |
   | Decision record | Explains a non-obvious *why* someone would otherwise undo: a constraint, a trade-off, a bug it prevents | move to an ADR, then delete (inline) or keep (declaration contract) |

   Declaration-level doc comments that state a caller-facing contract (what is returned on
   failure, what is never thrown, units, ranges) are allowed: keep them, shorten them if
   they also narrate the implementation.

3. **Decision records → ADRs.** Find the matching area in `docs/adr/README.md` and add a
   bullet to that ADR's *Decision* section, naming the code by type/member (never a line
   number). Merge duplicates (the same rationale repeated in several files becomes one
   bullet). Only start a new ADR (next number, template in the README) when no area fits.

4. **Excuses → issues.** Do not file issues unless the user asked. Draft each as:
   title, the hack (file + member), why it is a problem (correctness, flakiness, layering,
   a CLAUDE.md rule it breaks), and a suggested fix. Show the list to the user; file with
   `gh api repos/{owner}/{repo}/issues -f title=… -f body=…` only after they approve.

5. **Delete.** Write the `path:line` of every comment to delete into a scratch file and run
   `strip --at <file>` (add `--inline` when the scope is the whole repo). For non-C# files
   (YAML, AXAML, PowerShell, csproj) edit by hand; keep `# vX.Y.Z` after pinned action SHAs
   (Dependabot reads them), license notices, and vendored code (`.claude/hooks/sonar-secrets`).
   Never edit past EF migrations (`Persistence/Migrations/`): leave their comments in the
   baseline.

6. **Verify** (all must pass before committing):
   - Only comments changed: compare each changed file's Roslyn token stream with `HEAD`
     (normalise CRLF first — `.cs` files check out with CRLF).
   - `dotnet format Rentier.slnx --no-restore --verify-no-changes`
   - `dotnet build Rentier.slnx --no-restore -c Release`
   - `dotnet test Rentier.slnx --filter "Category!=Integration"` and the integration tests
     when Infrastructure tests changed.

7. **Tighten the ratchet**: `update`, then `check`. Commit the baseline with the deletions.

8. **Report**: counts per category, lines removed, ADRs touched, the drafted issues.

## When you are about to write a comment

Inside a member body: don't. Rename, extract a well-named method or constant, encode the
invariant in a type, or write the test that would fail without the code. If the *why* still
needs words, it is a decision: put it in the ADR for that area.
