'use strict';
// promptfoo provider: one call = one Claude Code session in a fresh worktree.
//
//   1. worktree at the case's pinned commit, current CLAUDE.md/.claude overlaid
//      ("without" variant: the case's assets deleted from the overlay)
//   2. code-change cases: dotnet restore (failure = infra error)
//   3. claude -p in the worktree (lib/claude.js)
//   4. code-change cases: copy holdout/ in, dotnet test
//   5. grade the run (lib/grade.js), return it in metadata for assertions/grade.js
//
// Infra problems come back as `error`, which promptfoo reports as ERROR (not FAIL).

const path = require('node:path');
const { loadCase } = require('./lib/cases');
const { createWorktree, removeWorktree, changedFiles } = require('./lib/worktree');
const { runClaude } = require('./lib/claude');
const { restore, gradeHoldout } = require('./lib/holdout');
const { gradeRun } = require('./lib/grade');
const { RESULTS_DIR } = require('./lib/paths');

const DEFAULT_MODEL = 'claude-sonnet-5-5';

class ClaudeCodeProvider {
  constructor(options = {}) {
    this.providerId = options.id || 'claude-code';
    this.config = options.config || {};
  }

  id() {
    return this.providerId;
  }

  async callApi(_prompt, context) {
    const { caseId, variant } = context.vars;
    const model = process.env.EVALS_MODEL || this.config.model || DEFAULT_MODEL;
    let c;
    try {
      c = loadCase(caseId);
    } catch (err) {
      return { error: `case ${caseId}: ${err.message}` };
    }

    const runId = `${caseId}-${variant}-${Date.now()}-${Math.random().toString(16).slice(2, 6)}`;
    const workDir = path.join(RESULTS_DIR, 'raw', 'runs', runId);
    let worktree;
    try {
      worktree = createWorktree({
        commit: c.commit,
        removeAssets: variant === 'without' ? c.assets : [],
        label: caseId,
      });
    } catch (err) {
      return { error: `worktree for ${c.commit}: ${err.message}` };
    }

    try {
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
      });
      if (run.infraError) return { error: run.infraError, metadata: { caseId, variant, runDir: workDir } };

      if (c.kind === 'code-change') {
        run.holdout = await gradeHoldout({
          worktree,
          caseDir: c.dir,
          holdout: c.expect.holdout,
          allowTestEdits: Boolean(c.expect.allowTestEdits),
          changes: changedFiles(worktree),
        });
      }
      const grade = gradeRun(c, run);

      return {
        output: run.trace.finalText,
        cost: run.trace.result.costUsd ?? undefined,
        metadata: {
          caseId,
          variant,
          model: run.trace.model,
          grade,
          durationMs: run.durationMs,
          runDir: workDir,
          trace: {
            skills: run.trace.skills,
            agents: run.trace.agents,
            rules: run.trace.rules,
            instructions: run.trace.instructions.map((i) => `${i.file} (${i.reason})`),
            toolUses: run.trace.toolUses,
            permissionDenials: run.trace.result.permissionDenials,
          },
        },
      };
    } catch (err) {
      return { error: `harness failure: ${err.stack || err.message}` };
    } finally {
      removeWorktree(worktree);
    }
  }
}

module.exports = ClaudeCodeProvider;
