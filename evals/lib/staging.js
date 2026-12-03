'use strict';
// Which content will a `git commit` command record? The gate runs as a PreToolUse hook, i.e.
// BEFORE the command, so a `git add` in the same command has not happened yet. This works out,
// from the command text and the repo state, which ONE snapshot the commit's eval-relevant files
// will match, or says it cannot know (then the gate blocks and asks for a plainer commit).
//
//   no staging in the command              -> the index (exactly what `git commit` records)
//   git add -A / --all / . (repo root) / :/ -> the working tree
//   git commit -a, git add -u              -> the working tree, if no eval file is untracked
//   git add <paths>                        -> the index if no pending eval change is under the
//                                             paths; the working tree if every one is; else block
//   anything else touching the index (rm, mv, reset, restore, stash, commit <paths>,
//   commit -i/-o, ...)                     -> block if any eval file has pending changes

const path = require('node:path');

// Eval-relevant: anything that can feed a stamp check (assets, global inputs, cases, stamps).
function isEvalRelevant(rel) {
  if (rel === 'CLAUDE.md' || rel.startsWith('.claude/')) return true;
  return rel.startsWith('evals/') && !/^evals\/(node_modules|\.promptfoo|results\/raw)\//.test(rel);
}

const COMMIT_OPTS_WITH_VALUE = new Set([
  '-m', '--message', '-F', '--file', '-C', '--reuse-message', '-c', '--reedit-message',
  '--author', '--date', '-t', '--template', '--fixup', '--squash', '--cleanup', '-S', '--trailer',
]);
const INDEX_CHANGING = new Set(['rm', 'mv', 'reset', 'restore', 'stash', 'checkout', 'switch', 'apply', 'am', 'merge', 'rebase', 'cherry-pick', 'revert', 'update-index', 'read-tree', 'pull']);

/**
 * Drop heredoc bodies and turn every quoted string into ONE inert token (its text with
 * whitespace and shell operators replaced), so a commit message cannot look like a command
 * while a quoted pathspec such as "*.md" keeps the characters that matter.
 */
function stripQuoted(command) {
  const flatten = (inner) => inner.replace(/[\s;&|<>()$`]/g, '_') || '_';
  return String(command)
    .replace(/<<-?\s*(['"]?)(\w+)\1[^\n]*\n[\s\S]*?\n[ \t]*\2(?=\s|$)/g, ' _heredoc_ ')
    .replace(/"((?:[^"\\]|\\.)*)"/g, (_m, inner) => flatten(inner))
    .replace(/'([^']*)'/g, (_m, inner) => flatten(inner));
}

function toRepoRel(spec, cwd, repoRoot) {
  const rel = path.relative(repoRoot, path.resolve(cwd, spec)).split(path.sep).join('/');
  if (rel.startsWith('..') || path.isAbsolute(rel)) return null;
  return rel;
}

/**
 * Parse the git operations in a shell command that affect what gets committed.
 * @returns {{ op: 'all'|'tracked'|'paths'|'unknown', paths?: string[], why?: string }[]}
 */
function parseGitOps(command, { cwd, repoRoot }) {
  const ops = [];
  for (const segment of stripQuoted(command).split(/&&|\|\||;|\||\n/)) {
    const tokens = segment.trim().split(/\s+/).filter(Boolean);
    const gi = tokens.findIndex((t) => t === 'git' || /[\\/]git(\.exe)?$/.test(t));
    if (gi === -1) continue;
    let i = gi + 1;
    let effCwd = cwd;
    while (i < tokens.length && tokens[i].startsWith('-')) {
      if (tokens[i] === '-C' && tokens[i + 1]) {
        effCwd = path.resolve(effCwd, tokens[i + 1]);
        i += 2;
      } else if (tokens[i] === '-c' && tokens[i + 1]) i += 2;
      else i += 1;
    }
    const sub = tokens[i];
    const args = tokens.slice(i + 1);
    if (sub === 'add' || sub === 'stage') {
      const flags = args.filter((a) => a.startsWith('-') && a !== '--');
      const specs = args.filter((a) => !a.startsWith('-'));
      if (flags.some((f) => f === '-A' || f === '--all' || f === '--no-ignore-removal')) {
        ops.push({ op: 'all' });
        continue;
      }
      if (flags.some((f) => f === '-u' || f === '--update') && specs.length === 0) {
        ops.push({ op: 'tracked' });
        continue;
      }
      const paths = [];
      let wholeRepo = false;
      for (const s of specs) {
        if (s === ':/' || s === ':(top)') {
          wholeRepo = true;
          continue;
        }
        if (/[*?[]/.test(s) || s.startsWith(':')) {
          ops.push({ op: 'unknown', why: `git ${sub} with pathspec magic or a glob (${s})` });
          continue;
        }
        const rel = toRepoRel(s, effCwd, repoRoot);
        if (rel === '') wholeRepo = true;
        else if (rel) paths.push(rel);
      }
      if (wholeRepo) ops.push({ op: 'all' });
      else if (paths.length) ops.push({ op: 'paths', paths });
    } else if (sub === 'commit') {
      let pathspecs = false;
      for (let k = 0; k < args.length; k++) {
        const a = args[k];
        if (a === '--') {
          pathspecs = k + 1 < args.length;
          break;
        }
        if (COMMIT_OPTS_WITH_VALUE.has(a)) {
          k++;
          continue;
        }
        const shortCluster = /^-[a-zA-Z]{2,}$/.test(a);
        if (a === '--all' || (/^-[a-zA-Z]+$/.test(a) && a.includes('a'))) ops.push({ op: 'tracked' });
        if (['-i', '--include', '-o', '--only'].includes(a)) ops.push({ op: 'unknown', why: `git commit ${a}` });
        // A cluster ending in a value-taking flag (-am "msg", -aF file) consumes the next token.
        if (shortCluster && 'mFCct'.includes(a[a.length - 1])) {
          k++;
          continue;
        }
        if (a.startsWith('-') || a === '_heredoc_') continue;
        pathspecs = true; // a bare argument is a pathspec (implicit --only)
      }
      if (pathspecs) ops.push({ op: 'unknown', why: 'git commit with pathspecs' });
    } else if (INDEX_CHANGING.has(sub)) {
      ops.push({ op: 'unknown', why: `git ${sub}` });
    }
  }
  return ops;
}

const covers = (spec, rel) => spec === rel || rel.startsWith(`${spec.replace(/\/$/, '')}/`);

/**
 * Decide which snapshot to check.
 * @param ops  parseGitOps() result
 * @param state  { evalUnstaged: string[] (index != worktree, incl. untracked), evalUntracked: string[],
 *                 evalDirty: boolean (any eval-relevant difference between HEAD, index, worktree) }
 * @returns {{ check: 'index'|'worktree'|'none' } | { block: string }}
 */
function decideSnapshot(ops, state) {
  const unknown = ops.filter((o) => o.op === 'unknown');
  if (unknown.length) {
    if (!state.evalDirty) return { check: 'none' };
    return {
      block:
        `this command (${unknown.map((o) => o.why).join(', ')}) changes the index in a way the gate cannot predict, ` +
        'and eval-relevant files (CLAUDE.md, .claude/, evals/) have pending changes. ' +
        'Stage with `git add` in a separate command, then run a plain `git commit`.',
    };
  }
  if (ops.some((o) => o.op === 'all')) return { check: 'worktree' };
  const specs = ops.filter((o) => o.op === 'paths').flatMap((o) => o.paths);
  if (ops.some((o) => o.op === 'tracked')) {
    const notAdded = state.evalUntracked.filter((f) => !specs.some((s) => covers(s, f)));
    if (notAdded.length === 0) return { check: 'worktree' };
    return {
      block: `\`git commit -a\` / \`git add -u\` will not commit these untracked eval files: ${notAdded.join(', ')}. Add them (or not) explicitly first, in a separate command.`,
    };
  }
  if (specs.length === 0) return { check: 'index' };
  const touched = state.evalUnstaged.filter((f) => specs.some((s) => covers(s, f)));
  if (touched.length === 0) return { check: 'index' };
  if (touched.length === state.evalUnstaged.length) return { check: 'worktree' };
  const left = state.evalUnstaged.filter((f) => !touched.includes(f));
  return {
    block:
      `this commit would mix staged and unstaged eval-relevant files (it stages ${touched.join(', ')} but not ${left.join(', ')}), ` +
      'so no single snapshot describes it. Stage the eval files you mean to commit in a separate command, then commit.',
  };
}

module.exports = { parseGitOps, decideSnapshot, isEvalRelevant, stripQuoted };
