# Shared by format-gate.ps1, comment-gate.ps1 and eval-gate.ps1 (dot-source it): does a shell
# command RUN `git commit`, rather than only mention it?
#
#   Test-GitCommitCommand 'git add -A && git commit -m "x"'   -> $true
#   Test-GitCommitCommand 'grep -rn "git commit" docs/'       -> $false
#
# The command is split into statements the way a shell would, with quoted text, comments and
# heredoc bodies set aside, and only the command word of each statement counts. Text that a shell
# would still execute is followed: $(...) and backticks (also inside double quotes and unquoted
# heredocs), `bash -c "..."`, `eval "..."`, and commands behind env/sudo/time/xargs and the like.
#
# Fails safe: a command that cannot be parsed (an unclosed quote or heredoc), or that feeds a
# script to a shell on stdin, falls back to matching `git ... commit` anywhere in the text.
# Tests: evals/test/git-commit-detect.test.js.

$script:GitCommitPattern = 'git(\.exe)?(\s+(-[Cc]\s+\S+|--(git-dir|work-tree|namespace)\s+\S+|--?[\w-]+(=\S+)?))*\s+commit(?![\w-])'
$script:GitCommitAnywhere = "(?<![\w./-])$script:GitCommitPattern"
$script:QuotedMark = '_quoted_'
$script:ShellKeywords = 'if', 'then', 'elif', 'else', 'while', 'until', 'do', '!', '{'
$script:CommandWrappers = 'env', 'sudo', 'doas', 'time', 'command', 'builtin', 'exec', 'nohup', 'setsid', 'nice', 'ionice', 'stdbuf', 'timeout', 'xargs', 'find'
$script:Shells = 'bash', 'sh', 'zsh', 'dash', 'ksh', 'pwsh', 'powershell', 'cmd', 'wsl'

function New-ShellStatement { @{ Text = [System.Text.StringBuilder]::new(); Quoted = [System.Collections.Generic.List[string]]::new() } }

# Index just past the closing double quote that matches the one before $start. Substitutions
# inside are parsed into $statements; the literal text is appended to $literal.
function Read-DoubleQuoted([string]$text, [int]$start, [string]$close, $literal, $statements) {
    $i = $start
    while ($i -lt $text.Length) {
        $c = $text[$i]
        if ($close -and $c -eq $close) { return $i + 1 }
        if ($c -eq '\' -and $i + 1 -lt $text.Length) { [void]$literal.Append($text[$i + 1]); $i += 2 }
        elseif ($c -eq '$' -and $i + 1 -lt $text.Length -and $text[$i + 1] -eq '(') { $i = Read-ShellText $text ($i + 2) ')' $statements }
        elseif ($c -eq '`') { $i = Read-ShellText $text ($i + 1) '`' $statements }
        else { [void]$literal.Append($c); $i++ }
    }
    if ($close) { throw 'unclosed double quote' }
    return $i
}

# Index just past the closing single quote. In $'...' a backslash escapes the next character.
function Read-SingleQuoted([string]$text, [int]$start, [bool]$escapes, $literal) {
    for ($i = $start; $i -lt $text.Length; $i++) {
        if ($text[$i] -eq "'") { return $i + 1 }
        if ($escapes -and $text[$i] -eq '\') { $i++ }
        if ($i -lt $text.Length) { [void]$literal.Append($text[$i]) }
    }
    throw 'unclosed single quote'
}

# Index just past a heredoc's terminator line; $start is the first character of its body.
function Read-HeredocBody([string]$text, [int]$start, $heredoc, $statements) {
    $i = $start
    while ($i -lt $text.Length) {
        $eol = $text.IndexOf("`n", $i)
        if ($eol -lt 0) { $eol = $text.Length }
        if ($text.Substring($i, $eol - $i).Trim() -ceq $heredoc.Delimiter) {
            if ($heredoc.Expands) {
                $body = $text.Substring($start, $i - $start)
                [void](Read-DoubleQuoted $body 0 '' ([System.Text.StringBuilder]::new()) $statements)
            }
            return $eol
        }
        $i = $eol + 1
    }
    throw 'unclosed heredoc'
}

# Parses shell text into $statements until $close (')' or a backtick; '' = end of text) and
# returns the index just past it.
function Read-ShellText([string]$text, [int]$start, [string]$close, $statements) {
    $current = New-ShellStatement
    $statements.Add($current)
    $heredocs = [System.Collections.Generic.Queue[object]]::new()
    $wordStart = $true
    $i = $start
    while ($i -lt $text.Length) {
        $c = $text[$i]
        if ($close -and $c -eq $close) { return $i + 1 }
        $next = if ($i + 1 -lt $text.Length) { $text[$i + 1] } else { [char]0 }
        $atWordStart = $wordStart
        $wordStart = $false

        if ($c -eq '\') {
            if ($next -eq "`n") { [void]$current.Text.Append(' '); $wordStart = $true }
            else { [void]$current.Text.Append($c).Append($next) }
            $i += 2
        }
        elseif ($c -eq "'" -or $c -eq '"') {
            $literal = [System.Text.StringBuilder]::new()
            if ($c -eq '"') { $i = Read-DoubleQuoted $text ($i + 1) '"' $literal $statements }
            else { $i = Read-SingleQuoted $text ($i + 1) ($i -gt 0 -and $text[$i - 1] -eq '$') $literal }
            $word = $literal.ToString()
            $current.Quoted.Add($word)
            [void]$current.Text.Append(($word -match '^[\w./-]+$') ? $word : $script:QuotedMark)
        }
        elseif ($c -eq '$' -and $next -eq '(') { $i = Read-ShellText $text ($i + 2) ')' $statements; [void]$current.Text.Append($script:QuotedMark) }
        elseif ($c -eq '`') { $i = Read-ShellText $text ($i + 1) '`' $statements; [void]$current.Text.Append($script:QuotedMark) }
        elseif ($c -eq '#' -and $atWordStart) {
            while ($i -lt $text.Length -and $text[$i] -ne "`n") { $i++ }
        }
        elseif ($c -eq '<' -and $next -eq '<') {
            $opener = [regex]::new('\G<<-?[ \t]*(?:(["''])([^"''\n]+)\1|(\\?)([\w.-]+))').Match($text, $i)
            if ($text.Substring($i).StartsWith('<<<') -or -not $opener.Success) { [void]$current.Text.Append(' '); $i += 3 }
            else {
                $isQuoted = $opener.Groups[1].Success -or $opener.Groups[3].Value -eq '\'
                $delimiter = $opener.Groups[2].Value + $opener.Groups[4].Value
                $heredocs.Enqueue(@{ Delimiter = $delimiter; Expands = -not $isQuoted })
                [void]$current.Text.Append(' ')
                $i += $opener.Length
            }
        }
        elseif ($c -eq '(') { $i = Read-ShellText $text ($i + 1) ')' $statements; [void]$current.Text.Append(' ') }
        elseif (";&|)`n".Contains($c)) {
            $i++
            if ($c -eq "`n") {
                while ($heredocs.Count) { $i = Read-HeredocBody $text $i $heredocs.Dequeue() $statements }
            }
            $current = New-ShellStatement
            $statements.Add($current)
            $wordStart = $true
        }
        else {
            [void]$current.Text.Append($c)
            $wordStart = [char]::IsWhiteSpace($c)
            $i++
        }
    }
    if ($close) { throw "unclosed $close" }
    if ($heredocs.Count) { throw 'unclosed heredoc' }
    return $i
}

function Get-CommandName([string]$token) { ($token -split '[\\/]')[-1] -replace '\.exe$' }

# Does this shell invocation run `git commit`? A script file operand is not followed. A shell
# that reads its script from stdin throws, so the caller falls back to the plain text match.
function Test-ShellInvocation([string[]]$arguments, $quoted) {
    if ($arguments | Where-Object { $_ -match '^(-\w*c|-Command|/c)$' }) {
        if (($arguments -join ' ') -match $script:GitCommitAnywhere) { return $true }
        foreach ($q in $quoted) { if (Test-GitCommitCommand $q) { return $true } }
        return $false
    }
    if (-not ($arguments | Where-Object { $_ -notmatch '^-' })) { throw 'a shell reads its script from stdin' }
    return $false
}

function Test-GitCommitStatement($statement) {
    $tokens = @(-split $statement.Text.ToString())
    $n = 0
    while ($n -lt $tokens.Count) {
        if ($tokens[$n] -match '^\d*[<>]+&?$') { $n += 2 }
        elseif ($tokens[$n] -match '^\w+\+?=|^\d*[<>]' -or $tokens[$n] -cin $script:ShellKeywords) { $n++ }
        else { break }
    }
    if ($n -ge $tokens.Count) { return $false }

    $name = Get-CommandName $tokens[$n]
    $arguments = @($tokens | Select-Object -Skip ($n + 1))
    if ($name -eq 'git') { return "git $($arguments -join ' ')" -match "^$script:GitCommitPattern" }
    if ($name -eq 'eval') { return Test-ShellInvocation (@('-c') + $arguments) $statement.Quoted }
    if ($name -in $script:Shells) { return Test-ShellInvocation $arguments $statement.Quoted }
    if ($name -in $script:CommandWrappers) {
        if (($arguments -join ' ') -match "(?<![\w.-])$script:GitCommitPattern") { return $true }
        for ($k = 0; $k -lt $arguments.Count; $k++) {
            if ((Get-CommandName $arguments[$k]) -in $script:Shells) {
                return Test-ShellInvocation @($arguments | Select-Object -Skip ($k + 1)) $statement.Quoted
            }
        }
    }
    return $false
}

# $true when running $command would run `git commit` (never `git commit-tree`).
function Test-GitCommitCommand([string]$command) {
    if ($command -notmatch 'commit') { return $false }
    $text = $command -replace "`r`n", "`n"
    try {
        $statements = [System.Collections.Generic.List[object]]::new()
        [void](Read-ShellText $text 0 '' $statements)
        foreach ($statement in $statements) { if (Test-GitCommitStatement $statement) { return $true } }
        return $false
    }
    catch { return $text -match $script:GitCommitAnywhere }
}
