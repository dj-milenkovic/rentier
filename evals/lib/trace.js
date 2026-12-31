'use strict';
// Parse a `claude -p --output-format stream-json --verbose` transcript plus the
// InstructionsLoaded log into the facts the graders need.
//
// stream-json carries tool calls (so Skill / Agent invocations are visible) but NOT which
// CLAUDE.md or .claude/rules/* files were loaded. Those come from an InstructionsLoaded hook
// the harness injects via --settings (see claude.js), one JSON object per line.

const path = require('node:path');

const AGENT_TOOL_NAMES = new Set(['Task', 'Agent']);

function parseJsonLines(text) {
  const events = [];
  for (const line of String(text || '').split(/\r?\n/)) {
    const trimmed = line.trim();
    if (!trimmed) continue;
    try {
      events.push(JSON.parse(trimmed));
    } catch {
      // A partial last line (process killed mid-write) is not worth failing the parse over.
    }
  }
  return events;
}

/** Every content block of one type in the messages of one role. */
function contentBlocks(events, role, type) {
  return events
    .filter((e) => e.type === role && Array.isArray(e.message?.content))
    .flatMap((e) => e.message.content)
    .filter((block) => block.type === type);
}

function toolUses(events) {
  return contentBlocks(events, 'assistant', 'tool_use').map((b) => ({ id: b.id, name: b.name, input: b.input || {} }));
}

/** Ids of the tool calls that came back without an error. A call still waiting for its result is not among them. */
function succeededCalls(events) {
  const results = contentBlocks(events, 'user', 'tool_result').filter((b) => !b.is_error);
  return new Set(results.map((b) => b.tool_use_id));
}

// Normalise an instructions-log path to a repo-relative, forward-slash path.
function relativeInstructionPath(filePath, cwd) {
  if (!filePath) return null;
  const rel = cwd ? path.relative(cwd, filePath) : filePath;
  return rel.split(path.sep).join('/').replaceAll('\\', '/');
}

/**
 * @param {string} streamText  raw stream-json stdout
 * @param {string} instructionsText  raw InstructionsLoaded log (JSON lines), may be empty
 * @param {string} cwd  the worktree the run used, to make instruction paths relative
 */
function parseTrace(streamText, instructionsText, cwd) {
  const events = parseJsonLines(streamText);
  const uses = toolUses(events);
  const succeeded = succeededCalls(events);
  const init = events.find((e) => e.type === 'system' && e.subtype === 'init') || null;
  const result = [...events].reverse().find((e) => e.type === 'result') || null;
  const rejections = events
    .filter((e) => e.type === 'rate_limit_event' && e.rate_limit_info?.status === 'rejected')
    .map((e) => e.rate_limit_info);
  const resetSeconds = rejections.map((r) => r.resetsAt).filter(Number.isFinite);

  const skills = uses
    .filter((u) => u.name === 'Skill' && succeeded.has(u.id))
    .map((u) => String(u.input.skill || u.input.command || u.input.name || ''))
    .filter(Boolean);
  const agents = uses
    .filter((u) => AGENT_TOOL_NAMES.has(u.name))
    .map((u) => String(u.input.subagent_type || ''))
    .filter(Boolean);

  const instructions = parseJsonLines(instructionsText)
    .filter((e) => e.hook_event_name === 'InstructionsLoaded')
    .map((e) => ({
      file: relativeInstructionPath(e.file_path, cwd),
      reason: e.load_reason || null,
      memoryType: e.memory_type || null,
    }));

  return {
    model: init ? init.model : null,
    sessionStarted: Boolean(init),
    availableAgents: Array.isArray(init?.agents) ? init.agents : null,
    toolUses: uses.map((u) => u.name),
    skills,
    agents,
    instructions,
    rules: instructions
      .map((i) => /^\.claude\/rules\/(.+)\.md$/.exec(i.file || ''))
      .filter(Boolean)
      .map((m) => m[1]),
    claudeMdLoaded: instructions.some((i) => i.file === 'CLAUDE.md'),
    finalText: result && typeof result.result === 'string' ? result.result : '',
    result: result
      ? {
          subtype: result.subtype,
          isError: Boolean(result.is_error),
          apiErrorStatus: result.api_error_status ?? null,
          numTurns: result.num_turns ?? null,
          costUsd: result.total_cost_usd ?? null,
          permissionDenials: (result.permission_denials || []).map((d) => d.tool_name || String(d)),
        }
      : null,
    rateLimited: rejections.length > 0,
    rateLimitResetsAtMs: resetSeconds.length ? Math.max(...resetSeconds) * 1000 : null,
  };
}

/** What fired in a run, for logs: "skills=[a] agents=[] rules=[tests]". */
function describeFired(trace) {
  return `skills=[${trace.skills.join(', ')}] agents=[${trace.agents.join(', ')}] rules=[${trace.rules.join(', ')}]`;
}

/** Did the asset named in a routing expectation fire in this trace? */
function assetFired(trace, asset) {
  const { kind, name } = parseAssetId(asset);
  switch (kind) {
    case 'skill':
      // Plugin skills are namespaced ("plugin:skill"); project skills are bare.
      return trace.skills.some((s) => s === name || s.endsWith(`:${name}`));
    case 'agent':
      // A dispatch to an agent the session does not offer (e.g. broken frontmatter) only errors.
      return trace.agents.includes(name) && (!trace.availableAgents || trace.availableAgents.includes(name));
    case 'rule':
      return trace.rules.includes(name);
    case 'claude-md':
      return trace.claudeMdLoaded;
    default:
      throw new Error(`Routing is not defined for asset kind '${kind}' (${asset})`);
  }
}

/** "skill:rentier-tax-rules" -> { kind: "skill", name: "rentier-tax-rules" }; "claude-md" -> { kind: "claude-md" } */
function parseAssetId(asset) {
  const s = String(asset);
  const idx = s.indexOf(':');
  if (idx === -1) return { kind: s, name: null };
  return { kind: s.slice(0, idx), name: s.slice(idx + 1) };
}

module.exports = { parseJsonLines, parseTrace, describeFired, assetFired, parseAssetId };
