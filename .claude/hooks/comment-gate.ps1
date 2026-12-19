# PreToolUse (Bash) hook: block a `git commit` while CI's comment ratchet would fail, so a
# commit can never trip the "Check comment rule (ratchet)" step (see docs/adr/0001-code-comments.md).
#
# It runs the same check as CI (`dotnet run --project .github/tools/Rentier.CommentLint -- check`),
# which compares each C# file's inline-comment count with .github/comment-baseline.json.
#
#   not a git commit                          -> allow, nothing runs
#   no changed .cs file or comment-baseline.json
#   in the tree                               -> allow (e.g. docs-only commit), nothing runs
#   check passes                              -> allow
#   check exits 1 with a "comment-lint:" line -> block (exit 2); stderr lists the findings and
#                                                the ADR 0001 exceptions that must stay
#
# Fails open (exit 0) when it cannot run the check (pwsh 7+ is required; the tool, git or
# dotnet missing, `git status` failing, the tool failing to restore or build, so exit 1 with
# no "comment-lint:" line, or any other exit code) - but never silently: it prints a warning
# on stderr. CI remains the authority either way.

$payload = [Console]::In.ReadToEnd()
try { $json = $payload | ConvertFrom-Json } catch { exit 0 }

$command = [string]$json.tool_input.command
$gitCommit = '(?<![\w./-])git(\s+(-[Cc]\s+\S+|--?[\w-]+(=\S+)?))*\s+commit(?![\w-])'
if ($command -notmatch $gitCommit) { exit 0 }

$root = if ($env:CLAUDE_PROJECT_DIR) { $env:CLAUDE_PROJECT_DIR } else { [string]$json.cwd }
if (-not $root) { exit 0 }
$tool = Join-Path $root '.github/tools/Rentier.CommentLint/Rentier.CommentLint.csproj'
if (-not (Test-Path -LiteralPath $tool)) {
    [Console]::Error.WriteLine("comment-gate skipped: Rentier.CommentLint not found in '$root'.")
    exit 0
}

if (-not (Get-Command git -ErrorAction SilentlyContinue)) {
    [Console]::Error.WriteLine('comment-gate skipped: `git` was not found on PATH; CI will check comments.')
    exit 0
}
$status = git -C $root status --porcelain --untracked-files=all 2>$null
if ($LASTEXITCODE -ne 0) {
    [Console]::Error.WriteLine("comment-gate skipped: ``git status`` failed in '$root'; CI will check comments.")
    exit 0
}
$changed = $status |
    ForEach-Object { ($_.Substring(3) -split ' -> ')[-1].Trim('"') } |
    Where-Object { $_ -match '\.cs$|(^|/)comment-baseline\.json$' }
if (-not $changed) { exit 0 }

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    [Console]::Error.WriteLine('comment-gate skipped: `dotnet` was not found on PATH; CI will check comments.')
    exit 0
}

$output = & dotnet run --project $tool -c Release -- check --root $root 2>&1 | ForEach-Object { "$_" }
$code = $LASTEXITCODE

if ($code -eq 0) { exit 0 }

if ($code -eq 1 -and @($output | Where-Object { $_ -match '^comment-lint:' }).Count -gt 0) {
    $findings = $output | Select-Object -First 30
    [Console]::Error.WriteLine(@"
comment-gate: commit blocked - CI's comment ratchet would fail (see docs/adr/0001-code-comments.md).
Comments may only sit directly above a type or member declaration. Delete inline comments
(record decisions in docs/adr/, excuses as issues), or, if the count only went down, run:
  dotnet run --project .github/tools/Rentier.CommentLint -- update
then stage the changes and commit again.
Never delete the only comment of an otherwise empty block, a test's expected-value derivation, or anything
in a past EF migration (ADR 0001 Exceptions).
$($findings -join [Environment]::NewLine)
"@)
    exit 2
}

$tail = ($output | Select-Object -Last 5) -join [Environment]::NewLine
[Console]::Error.WriteLine("comment-gate skipped: the comment check exited with $code. CI will check comments.$([Environment]::NewLine)$tail")
exit 0
