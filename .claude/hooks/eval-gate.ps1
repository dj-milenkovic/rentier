# PreToolUse (Bash, PowerShell) hook: block a `git commit` that changes an eval-covered Claude Code asset
# (skill, rule, agent, hook, CLAUDE.md, settings.json, or the eval cases/harness) while that
# asset's stamp in evals/results/stamps.json is stale.
#
# The gate only CHECKS stamps; it never runs evals (they are slow and use the Claude
# subscription). The check itself is evals/scripts/check-stamps.js, so the hashing logic exists
# exactly once.
#
#   not a git commit                          -> allow, nothing runs
#   commit message has "Eval-Skip: <reason>"  -> allow; the stamp stays stale
#   no eval-covered asset touched             -> allow
#   touched assets all have current stamps    -> allow
#   a touched asset's stamp is stale          -> block (exit 2); stderr says how to re-stamp
#   can't tell what the commit will contain   -> block (exit 2), e.g. `git add <some files>`
#   (it would mix staged and unstaged eval       while other eval files stay unstaged
#   files)
#
# Stamps, cases and assets are read from the snapshot the commit will record (the staged
# content, or the working tree when the command stages everything), never mixed.
#
# Fails open (exit 0) when it cannot run the check (node missing, evals/ missing, the check
# crashing) - but never silently: it prints a warning on stderr.

$payload = [Console]::In.ReadToEnd()
try { $json = $payload | ConvertFrom-Json } catch { exit 0 }

$command = [string]$json.tool_input.command
. (Join-Path $PSScriptRoot 'lib/git-commit-detect.ps1')
if (-not (Test-GitCommitCommand $command)) { exit 0 }

# Escape hatch. Looks at the whole command text, so it works for -m, heredocs and multiple -m;
# a message passed with -F <file> is not inspected.
if ($command -match '(?m)Eval-Skip:[ \t]*\S') { exit 0 }

$root = if ($env:CLAUDE_PROJECT_DIR) { $env:CLAUDE_PROJECT_DIR } else { [string]$json.cwd }
if (-not $root) { exit 0 }
$check = Join-Path $root 'evals/scripts/check-stamps.js'
if (-not (Test-Path -LiteralPath $check)) {
    [Console]::Error.WriteLine("eval-gate skipped: evals/scripts/check-stamps.js not found in '$root'; eval stamps were not checked.")
    exit 0
}

if (-not (Get-Command node -ErrorAction SilentlyContinue)) {
    [Console]::Error.WriteLine('eval-gate skipped: `node` was not found on PATH; eval stamps were not checked.')
    exit 0
}
if (-not (Test-Path -LiteralPath (Join-Path $root 'evals/node_modules/yaml'))) {
    [Console]::Error.WriteLine('eval-gate skipped: evals dependencies are not installed (run `npm ci` in evals/); eval stamps were not checked.')
    exit 0
}

# check-stamps.js works out from the command which snapshot the commit records (the index, or
# the working tree when the command stages everything) and checks stamps against exactly that.
$env:EVAL_GATE_COMMAND = $command
$env:EVAL_GATE_CWD = if ($json.cwd) { [string]$json.cwd } else { $root }
$output = & node $check 2>&1 | ForEach-Object { "$_" }
$code = $LASTEXITCODE

if ($code -eq 0) { exit 0 }
if ($code -eq 1) {
    [Console]::Error.WriteLine("eval-gate: commit blocked.$([Environment]::NewLine)$($output -join [Environment]::NewLine)")
    exit 2
}

[Console]::Error.WriteLine("eval-gate skipped: check-stamps exited with $code.$([Environment]::NewLine)$($output -join [Environment]::NewLine)")
exit 0
