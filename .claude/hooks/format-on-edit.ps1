$payload = [Console]::In.ReadToEnd()
try { $json = $payload | ConvertFrom-Json } catch { exit 0 }

$file = $json.tool_input.file_path
if (-not $file -or [System.IO.Path]::GetExtension($file) -ne '.cs') { exit 0 }
if ($file -match '[\\/](Migrations|obj|bin)[\\/]') { exit 0 }
if (-not (Test-Path -LiteralPath $file)) { exit 0 }

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    [Console]::Error.WriteLine('format-on-edit skipped: `dotnet` was not found on PATH.')
    exit 0
}

$dir = Split-Path -Path $file -Parent
$name = Split-Path -Path $file -Leaf
dotnet format whitespace $dir --folder --include $name 2>$null | Out-Null
exit 0
