# PreToolUse (Bash) hook: block a `git commit` that changes an eval-covered Claude Code asset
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
#
# Fails open (exit 0) when it cannot run the check (node missing, evals/ missing, the check
# crashing) - but never silently: it prints a warning on stderr.

$payload = [Console]::In.ReadToEnd()
try { $json = $payload | ConvertFrom-Json } catch { exit 0 }

$command = [string]$json.tool_input.command
# Same `git commit` detection as format-gate.ps1.
$gitCommit = '(?<![\w./-])git(\s+(-[Cc]\s+\S+|--?[\w-]+(=\S+)?))*\s+commit(?![\w-])'
if ($command -notmatch $gitCommit) { exit 0 }

# Escape hatch. Looks at the whole command text, so it works for -m, heredocs and multiple -m;
# a message passed with -F <file> is not inspected.
if ($command -match '(?m)Eval-Skip:[ \t]*\S') { exit 0 }

$root = if ($env:CLAUDE_PROJECT_DIR) { $env:CLAUDE_PROJECT_DIR } else { [string]$json.cwd }
if (-not $root) { exit 0 }
$check = Join-Path $root 'evals/scripts/check-stamps.js'
if (-not (Test-Path -LiteralPath $check)) { exit 0 }

if (-not (Get-Command node -ErrorAction SilentlyContinue)) {
    [Console]::Error.WriteLine('eval-gate skipped: `node` was not found on PATH; eval stamps were not checked.')
    exit 0
}
if (-not (Test-Path -LiteralPath (Join-Path $root 'evals/node_modules/yaml'))) {
    [Console]::Error.WriteLine('eval-gate skipped: evals dependencies are not installed (run `npm ci` in evals/); eval stamps were not checked.')
    exit 0
}

$output = & node $check 2>&1 | ForEach-Object { "$_" }
$code = $LASTEXITCODE

if ($code -eq 0) { exit 0 }
if ($code -eq 1) {
    [Console]::Error.WriteLine("eval-gate: commit blocked.$([Environment]::NewLine)$($output -join [Environment]::NewLine)")
    exit 2
}

[Console]::Error.WriteLine("eval-gate skipped: check-stamps exited with $code.$([Environment]::NewLine)$($output -join [Environment]::NewLine)")
exit 0
