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

/** End of the heredoc terminator line at `lineStart` (optional indentation, then `delimiter`), or -1. */
function terminatorEnd(text, lineStart, delimiter) {
  let i = lineStart;
  while (text[i] === ' ' || text[i] === '\t') i++;
  if (!text.startsWith(delimiter, i)) return -1;
  const end = i + delimiter.length;
  return end === text.length || /\s/.test(text[end]) ? end : -1;
}

/** End of the first terminator line at or after the newline ending the body's first line, or -1. */
function heredocEnd(text, bodyStart, delimiter) {
  for (let nl = text.indexOf('\n', bodyStart); nl !== -1; nl = text.indexOf('\n', nl + 1)) {
    const end = terminatorEnd(text, nl + 1, delimiter);
    if (end !== -1) return end;
  }
  return -1;
}

/** Replace every `<<DELIM ... DELIM` heredoc (opener line, body, terminator) with an inert marker. */
function stripHeredocs(text) {
  const opener = /<<-?\s*(['"]?)(\w+)\1[^\n]*\n/g;
  let out = '';
  let copied = 0;
  let m;
  while ((m = opener.exec(text)) !== null) {
    const end = heredocEnd(text, opener.lastIndex, m[2]);
    if (end === -1) {
      opener.lastIndex = m.index + 1; // not a heredoc; a later `<<` on the same line may still be one
      continue;
    }
    out += `${text.slice(copied, m.index)} _heredoc_ `;
    copied = end;
    opener.lastIndex = end;
  }
  return out + text.slice(copied);
}

/** Replace every PowerShell here-string (@'...'@ or @"..."@) with the same marker as a heredoc. */
const stripHereStrings = (text) => text.replace(/@(['"])[ \t]*\r?\n(?:[\s\S]*?\n)?\1@/g, ' _heredoc_ ');

/**
 * Drop heredoc bodies and turn every quoted string into ONE inert token (its text with
 * whitespace and shell operators replaced), so a commit message cannot look like a command
 * while a quoted pathspec such as "*.md" keeps the characters that matter.
 */
function stripQuoted(command) {
  const flatten = (inner) => inner.replace(/[\s;&|<>()$`]/g, '_') || '_';
  return stripHeredocs(stripHereStrings(String(command)))
    .replace(/"((?:[^"\\]|\\.)*)"/g, (_m, inner) => flatten(inner))
    .replace(/'([^']*)'/g, (_m, inner) => flatten(inner));
}

function toRepoRel(spec, cwd, repoRoot) {
  const rel = path.relative(repoRoot, path.resolve(cwd, spec)).split(path.sep).join('/');
  if (rel.startsWith('..') || path.isAbsolute(rel)) return null;
  return rel;
}

const isGitToken = (t) => t === 'git' || /[\\/]git(\.exe)?$/.test(t);
const ADD_ALL_FLAGS = new Set(['-A', '--all', '--no-ignore-removal']);
const ADD_UPDATE_FLAGS = new Set(['-u', '--update']);
const COMMIT_INCLUDE_ONLY_FLAGS = new Set(['-i', '--include', '-o', '--only']);

/** Skip git's own options (`-C <dir>`, `-c k=v`, ...) after `start`: the subcommand, its arguments and the effective cwd. */
function readInvocation(tokens, start, cwd) {
  let i = start;
  let effCwd = cwd;
  while (i < tokens.length && tokens[i].startsWith('-')) {
    if (tokens[i] === '-C' && tokens[i + 1]) {
      effCwd = path.resolve(effCwd, tokens[i + 1]);
      i += 2;
    } else if (tokens[i] === '-c' && tokens[i + 1]) i += 2;
    else i += 1;
  }
  return { sub: tokens[i], args: tokens.slice(i + 1), effCwd };
}

/** What one `git add` pathspec means: the whole repo, something unpredictable, a repo-relative path, or nothing. */
function classifyPathspec(spec, sub, cwd, repoRoot) {
  if (spec === ':/' || spec === ':(top)') return { whole: true };
  if (/[*?[]/.test(spec) || spec.startsWith(':')) return { unknown: `git ${sub} with pathspec magic or a glob (${spec})` };
  const rel = toRepoRel(spec, cwd, repoRoot);
  if (rel === '') return { whole: true };
  return rel ? { path: rel } : {};
}

function parseAdd(sub, args, cwd, repoRoot) {
  const flags = args.filter((a) => a.startsWith('-') && a !== '--');
  const specs = args.filter((a) => !a.startsWith('-'));
  if (flags.some((f) => ADD_ALL_FLAGS.has(f))) return [{ op: 'all' }];
  if (flags.some((f) => ADD_UPDATE_FLAGS.has(f)) && specs.length === 0) return [{ op: 'tracked' }];
  const ops = [];
  const paths = [];
  let wholeRepo = false;
  for (const spec of specs) {
    const c = classifyPathspec(spec, sub, cwd, repoRoot);
    if (c.unknown) ops.push({ op: 'unknown', why: c.unknown });
    else if (c.path) paths.push(c.path);
    else if (c.whole) wholeRepo = true;
  }
  if (wholeRepo) ops.push({ op: 'all' });
  else if (paths.length) ops.push({ op: 'paths', paths });
  return ops;
}

/** Ops implied by one `git commit` flag (-a, --all, a cluster containing a, or -i/-o). */
function commitFlagOps(a) {
  const ops = [];
  if (a === '--all' || (/^-[a-zA-Z]+$/.test(a) && a.includes('a'))) ops.push({ op: 'tracked' });
  if (COMMIT_INCLUDE_ONLY_FLAGS.has(a)) ops.push({ op: 'unknown', why: `git commit ${a}` });
  return ops;
}

/** A cluster ending in a value-taking flag (-am "msg", -aF file) consumes the next token. */
const endsWithValueFlag = (a) => /^-[a-zA-Z]{2,}$/.test(a) && 'mFCct'.includes(a.at(-1));

function parseCommit(args) {
  const ops = [];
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
    ops.push(...commitFlagOps(a));
    if (endsWithValueFlag(a)) {
      k++;
      continue;
    }
    if (a.startsWith('-') || a === '_heredoc_') continue;
    pathspecs = true; // a bare argument is a pathspec (implicit --only)
  }
  if (pathspecs) ops.push({ op: 'unknown', why: 'git commit with pathspecs' });
  return ops;
}

function opsOfSubcommand(sub, args, cwd, repoRoot) {
  if (sub === 'add' || sub === 'stage') return parseAdd(sub, args, cwd, repoRoot);
  if (sub === 'commit') return parseCommit(args);
  if (INDEX_CHANGING.has(sub)) return [{ op: 'unknown', why: `git ${sub}` }];
  return [];
}

/**
 * Parse the git operations in a shell command that affect what gets committed.
 * @returns {{ op: 'all'|'tracked'|'paths'|'unknown', paths?: string[], why?: string }[]}
 */
function parseGitOps(command, { cwd, repoRoot }) {
  const ops = [];
  for (const segment of stripQuoted(command).split(/&&|\|\||;|\||\n/)) {
    const tokens = segment.trim().split(/\s+/).filter(Boolean);
    const gi = tokens.findIndex(isGitToken);
    if (gi === -1) continue;
    const { sub, args, effCwd } = readInvocation(tokens, gi + 1, cwd);
    ops.push(...opsOfSubcommand(sub, args, effCwd, repoRoot));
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
