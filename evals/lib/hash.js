'use strict';
// Content hashes for stamps. A hash must change whenever anything Claude (or a hook, or the
// harness) could act on changes, and should stay put for purely cosmetic edits.
//
// Every text file: BOM dropped, CRLF -> LF, trailing whitespace stripped, runs of blank lines
// collapsed, ends trimmed. Comments are dropped ONLY where they are provably inert:
//   .yaml/.yml  parsed and re-serialised (comments vanish, block-scalar text such as a case's
//               `prompt: |` is kept verbatim, including lines that start with `#`)
//   .json       parsed and re-serialised
//   .ps1/.psm1  full-line `#` comments and full-line `<# ... #>` blocks, but never inside a
//               here-string (@' ... '@ / @" ... "@), whose lines are data
// Markdown is NOT comment-stripped: skills, rules, agents and CLAUDE.md are read by Claude
// verbatim, so an HTML comment there is content. JavaScript is not either: telling a comment
// from text inside a multi-line template literal needs a real tokenizer.
// Other text files (.cs holdouts, for example) only have CRLF -> LF applied: .gitattributes checks
// them out as CRLF while the index stores LF, and both must give the same hash (#295).
// Binary files are hashed byte for byte.

const crypto = require('node:crypto');
const path = require('node:path');
const YAML = require('yaml');
const { byCodeUnit } = require('./compare');

const TEXT_EXTENSIONS = new Set(['.md', '.ps1', '.psm1', '.yaml', '.yml', '.json', '.js', '.cjs', '.mjs', '.ts', '.txt', '.sh', '']);

/** `line` without trailing spaces and tabs (a loop: a `[ \t]+$` regex backtracks quadratically). */
function trimTrailingBlanks(line) {
  let end = line.length;
  while (end > 0 && (line[end - 1] === ' ' || line[end - 1] === '\t')) end--;
  return line.slice(0, end);
}

function normaliseWhitespace(text) {
  return text
    .split('\n')
    .map(trimTrailingBlanks)
    .join('\n')
    .replace(/\n{3,}/g, '\n\n')
    .trim();
}

/**
 * Whether a line survives comment stripping. `state` carries what the previous lines opened:
 * the terminator of a here-string (e.g. "'@") and whether a `<# ... #>` block is open.
 */
function keepPowerShellLine(line, state) {
  if (state.hereEnd) {
    if (line.startsWith(state.hereEnd)) state.hereEnd = null;
    return true;
  }
  const t = line.trim();
  if (state.inBlock) {
    if (t.endsWith('#>')) state.inBlock = false;
    return false;
  }
  if (t.startsWith('<#')) {
    if (!t.endsWith('#>') || t.length < 4) state.inBlock = true;
    return false;
  }
  if (/^#(?!requires\b)/i.test(t)) return false;
  const opener = /@(['"])$/.exec(line.trimEnd());
  if (opener) state.hereEnd = `${opener[1]}@`;
  return true;
}

function stripPowerShellComments(text) {
  const state = { hereEnd: null, inBlock: false };
  return text
    .split('\n')
    .filter((line) => keepPowerShellLine(line, state))
    .join('\n');
}

/** Same test git uses for `text=auto`: a NUL in the first 8000 bytes means binary. */
const isBinary = (buffer) => buffer.subarray(0, 8000).includes(0);

/** `buffer` with CRLF -> LF; latin1 maps every byte to itself, so no other byte changes. */
const withLfLineEndings = (buffer) => Buffer.from(buffer.toString('latin1').replaceAll('\r\n', '\n'), 'latin1');

/** Canonical form of a file's content for hashing. `content` is a Buffer or string. */
function normalise(relPath, content) {
  const ext = path.extname(relPath).toLowerCase();
  if (!TEXT_EXTENSIONS.has(ext) && Buffer.isBuffer(content)) {
    return isBinary(content) ? content : withLfLineEndings(content);
  }
  const text = (Buffer.isBuffer(content) ? content.toString('utf8') : String(content))
    .replace(/^﻿/, '')
    .replace(/\r\n?/g, '\n');

  if (ext === '.json') {
    try {
      return JSON.stringify(JSON.parse(text));
    } catch {
      return normaliseWhitespace(text);
    }
  }
  if (ext === '.yaml' || ext === '.yml') {
    try {
      return JSON.stringify(YAML.parseAllDocuments(text).map((d) => d.toJS()));
    } catch {
      return normaliseWhitespace(text);
    }
  }
  if (ext === '.ps1' || ext === '.psm1') return normaliseWhitespace(stripPowerShellComments(text));
  return normaliseWhitespace(text);
}

/** sha256 over (path, normalised content) of the given snapshot files; none hashes as "absent". */
function hashFiles(snapshot, relFiles) {
  const h = crypto.createHash('sha256');
  const files = [...new Set(relFiles)].sort(byCodeUnit);
  if (files.length === 0) h.update('<absent>');
  for (const rel of files) {
    h.update(rel);
    h.update('\0');
    h.update(normalise(rel, snapshot.read(rel)));
    h.update('\0');
  }
  return h.digest('hex');
}

module.exports = { normalise, hashFiles, stripPowerShellComments };
