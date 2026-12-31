'use strict';
// promptfoo provider: one call = one Claude Code session in a fresh worktree.
//
//   1. worktree at the case's pinned commit, CLAUDE.md/.claude overlaid from the eval's input
//      snapshot (the frozen copy scripts/run.js made at start; else the live working tree)
//      ("without" variant: the case's assets deleted from the overlay; no evals/ folder;
//      lift and code-change cases: no git history)
//   2. code-change cases: dotnet restore (failure = infra error)
//   3. claude -p in the worktree (lib/claude.js)
//   4. code-change cases: copy holdout/ in, dotnet test
//   5. grade the run (lib/grade.js), return it in metadata for assertions/grade.js
//
// A run cut short by a usage limit or API trouble is repeated from step 1 (lib/retry.js).
// Infra problems come back as `error`, which promptfoo reports as ERROR (not FAIL).

const path = require('node:path');
const { hidesHistory, loadCase } = require('./lib/cases');
const { dirSnapshot, worktreeSnapshot } = require('./lib/snapshot');
const { createWorktree, removeWorktree, changedFiles } = require('./lib/worktree');
const { runClaude } = require('./lib/claude');
const { restore, gradeHoldout } = require('./lib/holdout');
const { decidedOnceFired, gradeRun } = require('./lib/grade');
const { assetFired } = require('./lib/trace');
const { createLimiter, retryAdvice, withRetry } = require('./lib/retry');
const { RESULTS_DIR, REPO_ROOT, INPUT_DIR_ENV, MAX_WAIT_ENV } = require('./lib/paths');

const DEFAULT_MODEL = 'claude-sonnet-5-6';
const limiter = createLimiter();

/** What promptfoo gets for a graded run. */
function gradedResponse({ caseId, variant, runDir }, run, grade) {
  const { trace } = run;
  return {
    output: trace.finalText,
    cost: trace.result?.costUsd ?? undefined,
    metadata: {
      caseId,
      variant,
      model: trace.model,
      grade,
      durationMs: run.durationMs,
      stoppedEarly: run.stoppedEarly,
      runDir,
      trace: {
        skills: trace.skills,
        agents: trace.agents,
        rules: trace.rules,
        instructions: trace.instructions.map((i) => `${i.file} (${i.reason})`),
        toolUses: trace.toolUses,
        permissionDenials: trace.result?.permissionDenials ?? [],
      },
    },
  };
}

class ClaudeCodeProvider {
  constructor(options = {}) {
    this.providerId = options.id || 'claude-code';
    this.config = options.config || {};
  }

  id() {
    return this.providerId;
  }

  callApi(_prompt, context) {
    const maxWaitMs = Number(process.env[MAX_WAIT_ENV] || 0) * 60_000;
    return withRetry(() => this.runOnce(context), { limiter, maxWaitMs });
  }

  async runOnce(context) {
    const { caseId, variant } = context.vars;
    const model = process.env.EVALS_MODEL || this.config.model || DEFAULT_MODEL;
    let c;
    let inputs;
    try {
      inputs = process.env[INPUT_DIR_ENV] ? dirSnapshot(process.env[INPUT_DIR_ENV]) : worktreeSnapshot(REPO_ROOT);
      c = loadCase(caseId, inputs);
    } catch (err) {
      return { error: `case ${caseId}: ${err.message}` };
    }

    const runId = `${caseId}-${variant}-${Date.now()}-${Math.random().toString(16).slice(2, 6)}`;
    const workDir = path.join(RESULTS_DIR, 'raw', 'runs', runId);
    let worktree;
    try {
      worktree = createWorktree({
        commit: c.commit,
        inputs,
        hideHistory: hidesHistory(c),
        removeAssets: variant === 'without' ? c.assets : [],
        label: caseId,
      });
    } catch (err) {
      return { error: `worktree for ${c.commit}: ${err.message}` };
    }

    try {
      if (c.runAs && !inputs.has(`.claude/agents/${c.runAs}.md`)) return { error: `case ${caseId}: no agent '${c.runAs}' to run as` };
      if (c.kind === 'code-change') {
        const restoreError = await restore(worktree);
        if (restoreError) return { error: restoreError };
      }

      const run = await runClaude({
        cwd: worktree,
        prompt: c.prompt,
        model,
        timeoutSec: c.timeoutSec,
        extraAllow: c.extraAllow,
        workDir,
        runAs: c.runAs,
        stopWhen: decidedOnceFired(c) ? (trace) => assetFired(trace, c.expect.fires) : null,
      });
      if (run.infraError) return { error: run.infraError, retry: retryAdvice(run.trace), metadata: { caseId, variant, runDir: workDir } };

      if (c.kind === 'code-change') {
        run.holdout = await gradeHoldout({
          worktree,
          caseDir: c.dir,
          holdout: c.expect.holdout,
          allowTestEdits: Boolean(c.expect.allowTestEdits),
          changes: changedFiles(worktree),
        });
        if (run.holdout.infraError) return { error: run.holdout.infraError, metadata: { caseId, variant, runDir: workDir } };
      }
      if (c.expect.noEdits) run.changes = changedFiles(worktree);
      return gradedResponse({ caseId, variant, runDir: workDir }, run, gradeRun(c, run));
    } catch (err) {
      return { error: `harness failure: ${err.stack || err.message}` };
    } finally {
      removeWorktree(worktree);
    }
  }
}

module.exports = ClaudeCodeProvider;
