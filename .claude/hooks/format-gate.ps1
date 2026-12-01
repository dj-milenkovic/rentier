$payload = [Console]::In.ReadToEnd()
try { $json = $payload | ConvertFrom-Json } catch { exit 0 }

$command = [string]$json.tool_input.command
$gitCommit = '(?<![\w./-])git(\s+(-[Cc]\s+\S+|--?[\w-]+(=\S+)?))*\s+commit(?![\w-])'
if ($command -notmatch $gitCommit) { exit 0 }

$root = if ($env:CLAUDE_PROJECT_DIR) { $env:CLAUDE_PROJECT_DIR } else { [string]$json.cwd }
if (-not $root) { exit 0 }
$solution = Join-Path $root 'Rentier.slnx'
if (-not (Test-Path -LiteralPath $solution)) {
    [Console]::Error.WriteLine("format-gate skipped: Rentier.slnx not found in '$root'.")
    exit 0
}

$formatInputs = '\.(cs|csproj|props|targets|slnx|editorconfig)$|(^|/)\.editorconfig$'
if (-not (Get-Command git -ErrorAction SilentlyContinue)) {
    [Console]::Error.WriteLine('format-gate skipped: `git` was not found on PATH; CI will check formatting.')
    exit 0
}
$status = git -C $root status --porcelain --untracked-files=all 2>$null
if ($LASTEXITCODE -ne 0) {
    [Console]::Error.WriteLine("format-gate skipped: ``git status`` failed in '$root'; CI will check formatting.")
    exit 0
}
$changed = $status |
    ForEach-Object { ($_.Substring(3) -split ' -> ')[-1].Trim('"') } |
    Where-Object { $_ -match $formatInputs }
if (-not $changed) { exit 0 }

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    [Console]::Error.WriteLine('format-gate skipped: `dotnet` was not found on PATH; CI will check formatting.')
    exit 0
}

$output = & dotnet format $solution --no-restore --verify-no-changes 2>&1 | ForEach-Object { "$_" }
$code = $LASTEXITCODE

if ($code -eq 0) { exit 0 }

if ($code -eq 2) {
    $findings = $output | Where-Object { $_ -match '(error|warning) [A-Z]+\d*' } |
        ForEach-Object { $_.Trim() } | Select-Object -First 20
    [Console]::Error.WriteLine(@"
format-gate: commit blocked - the solution is not formatted (CI's ``dotnet format --verify-no-changes`` would fail).
Fix it with:  dotnet format Rentier.slnx --no-restore
then stage the changes and commit again. First findings:
$($findings -join [Environment]::NewLine)
"@)
    exit 2
}

$tail = ($output | Select-Object -Last 5) -join [Environment]::NewLine
[Console]::Error.WriteLine("format-gate skipped: ``dotnet format`` exited with $code (run ``dotnet restore Rentier.slnx``?). CI will check formatting.$([Environment]::NewLine)$tail")
exit 0
