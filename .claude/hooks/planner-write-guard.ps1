# PreToolUse hook, scoped to the `planner` agent through its frontmatter (see
# .claude/agents/planner.md): block any write outside the handoff directory `.handoff/`.
#
# The Planner may create plan files only; it must never touch repository files. Tool lists
# cannot restrict `Write` to a folder, so this guard enforces the rule the agent prompt states.
#
#   target is inside <project>/.handoff/   -> allow
#   target is anywhere else                -> block (exit 2); stderr tells the agent why
#   payload unreadable or no target path   -> block (exit 2): a guard that cannot see the target
#                                             must not wave the write through
#
# Deliberate exception to "hooks fail open": this one guards a write, so it fails closed on
# anything it cannot verify. Requires PowerShell 7+ (a missing pwsh surfaces as a hook
# "command not found" error: install pwsh, otherwise the Planner's writes are not guarded).

$payload = [Console]::In.ReadToEnd()
try { $json = $payload | ConvertFrom-Json } catch {
    [Console]::Error.WriteLine('planner-write-guard: could not read the hook payload; write blocked.')
    exit 2
}

$target = [string]$json.tool_input.file_path
if (-not $target) { $target = [string]$json.tool_input.notebook_path }
if (-not $target) {
    [Console]::Error.WriteLine('planner-write-guard: no target path in the tool input; write blocked.')
    exit 2
}

$cwd = [string]$json.cwd
$root = if ($env:CLAUDE_PROJECT_DIR) { $env:CLAUDE_PROJECT_DIR } else { $cwd }
if (-not $root) {
    [Console]::Error.WriteLine('planner-write-guard: project root unknown; write blocked.')
    exit 2
}

$base = if ($cwd) { $cwd } else { $root }
$full = [System.IO.Path]::GetFullPath($target, $base)
$allowed = [System.IO.Path]::GetFullPath('.handoff', $root).TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
$cmp = if ($IsWindows -or $IsMacOS) { [StringComparison]::OrdinalIgnoreCase } else { [StringComparison]::Ordinal }

if ($full.StartsWith($allowed, $cmp)) { exit 0 }

[Console]::Error.WriteLine("planner-write-guard: the Planner may write only under '$allowed' (blocked: '$full'). Write the plan to .handoff/<task-id>/plan-r<N>.md; repository files are changed by the Developer.")
exit 2
