'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const path = require('node:path');
const { parseTrace, assetFired, parseAssetId } = require('../lib/trace');

const cwd = path.resolve('/tmp/wt');
const lines = (...objs) => objs.map((o) => JSON.stringify(o)).join('\n');

function skillResult(id, extra = {}) {
  return { type: 'user', message: { content: [{ type: 'tool_result', tool_use_id: id, content: 'Launching skill', ...extra }] } };
}

const stream = lines(
  { type: 'system', subtype: 'hook_started', hook_event: 'SessionStart' },
  { type: 'system', subtype: 'init', model: 'claude-sonnet-5-6', skills: ['rentier-tax-rules'] },
  {
    type: 'assistant',
    message: {
      content: [
        { type: 'text', text: 'Let me check.' },
        { type: 'tool_use', id: 's1', name: 'Skill', input: { skill: 'rentier-tax-rules' } },
        { type: 'tool_use', name: 'Task', input: { subagent_type: 'csharp-expert', prompt: 'x' } },
        { type: 'tool_use', name: 'Read', input: { file_path: 'x' } },
      ],
    },
  },
  skillResult('s1'),
  { type: 'assistant', message: { content: [{ type: 'tool_use', id: 's2', name: 'Skill', input: { skill: 'superpowers:brainstorming' } }] } },
  skillResult('s2'),
  { type: 'rate_limit_event', rate_limit_info: { status: 'allowed' } },
  { type: 'result', subtype: 'success', is_error: false, result: 'Use decimal.', num_turns: 3, total_cost_usd: 0.1, permission_denials: [{ tool_name: 'WebFetch' }] },
);
const instructions = lines(
  { hook_event_name: 'InstructionsLoaded', file_path: path.join(cwd, 'CLAUDE.md'), load_reason: 'session_start', memory_type: 'Project' },
  { hook_event_name: 'InstructionsLoaded', file_path: path.join(cwd, '.claude', 'rules', 'domain-layer.md'), load_reason: 'path_glob_match' },
);

test('parseTrace_FullSession_ExtractsSkillsAgentsRulesAndResult', () => {
  const t = parseTrace(stream, instructions, cwd);
  assert.equal(t.model, 'claude-sonnet-5-6');
  assert.deepEqual(t.skills, ['rentier-tax-rules', 'superpowers:brainstorming']);
  assert.deepEqual(t.agents, ['csharp-expert']);
  assert.deepEqual(t.rules, ['domain-layer']);
  assert.equal(t.claudeMdLoaded, true);
  assert.equal(t.finalText, 'Use decimal.');
  assert.equal(t.result.isError, false);
  assert.deepEqual(t.result.permissionDenials, ['WebFetch']);
  assert.equal(t.rateLimited, false);
});

test('parseTrace_TruncatedLastLine_IgnoresIt', () => {
  const t = parseTrace(stream + '\n{"type":"assis', '', cwd);
  assert.equal(t.finalText, 'Use decimal.');
});

test('parseTrace_RejectedRateLimit_FlagsRateLimited', () => {
  const t = parseTrace(lines({ type: 'rate_limit_event', rate_limit_info: { status: 'rejected' } }), '', cwd);
  assert.equal(t.rateLimited, true);
  assert.equal(t.result, null);
});

test('assetFired_EachRoutableKind_MatchesTrace', () => {
  const t = parseTrace(stream, instructions, cwd);
  assert.equal(assetFired(t, 'skill:rentier-tax-rules'), true);
  assert.equal(assetFired(t, 'skill:brainstorming'), true, 'plugin-namespaced skills match by bare name');
  assert.equal(assetFired(t, 'skill:ef-core'), false);
  assert.equal(assetFired(t, 'agent:csharp-expert'), true);
  assert.equal(assetFired(t, 'rule:domain-layer'), true);
  assert.equal(assetFired(t, 'rule:tests'), false);
  assert.equal(assetFired(t, 'claude-md'), true);
  assert.throws(() => assetFired(t, 'hook:format-gate'));
});

test('parseAssetId_WithAndWithoutName_Splits', () => {
  assert.deepEqual(parseAssetId('skill:a:b'), { kind: 'skill', name: 'a:b' });
  assert.deepEqual(parseAssetId('claude-md'), { kind: 'claude-md', name: null });
});

test('parseTrace_RejectedRateLimit_ReportsWhenItResets', () => {
  const rejected = (resetsAt) => ({ type: 'rate_limit_event', rate_limit_info: { status: 'rejected', resetsAt } });
  assert.equal(parseTrace(lines(rejected(100), rejected(200)), '', cwd).rateLimitResetsAtMs, 200_000);
  assert.equal(parseTrace(lines(rejected(undefined)), '', cwd).rateLimitResetsAtMs, null);
});

test('assetFired_AgentTheSessionDoesNotOffer_DidNotFire', () => {
  const trace = { agents: ['qa'], availableAgents: ['Explore'] };
  assert.equal(assetFired(trace, 'agent:qa'), false);
  assert.equal(assetFired({ ...trace, availableAgents: ['qa'] }, 'agent:qa'), true);
});

const skillCall = { type: 'assistant', message: { content: [{ type: 'tool_use', id: 'c1', name: 'Skill', input: { skill: 'ef-core' } }] } };

test('assetFired_SkillCallThatFailed_DidNotFire', () => {
  const failed = skillResult('c1', { is_error: true, content: 'Unknown skill: ef-core' });
  const t = parseTrace(lines(skillCall, failed), '', cwd);
  assert.deepEqual(t.skills, []);
  assert.equal(assetFired(t, 'skill:ef-core'), false);
});

test('assetFired_SkillCallStillWaitingForItsResult_HasNotFiredYet', () => {
  assert.equal(assetFired(parseTrace(lines(skillCall), '', cwd), 'skill:ef-core'), false);
  assert.equal(assetFired(parseTrace(lines(skillCall, skillResult('c1')), '', cwd), 'skill:ef-core'), true);
});

test('parseTrace_TextOnlyUserMessage_IsIgnored', () => {
  assert.deepEqual(parseTrace(lines({ type: 'user', message: { content: 'hi' } }, { type: 'user', message: 'hi' }), '', cwd).skills, []);
});
