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
// Other files (binary or unknown types) are hashed byte for byte.

const crypto = require('node:crypto');
const path = require('node:path');
const YAML = require('yaml');

const TEXT_EXTENSIONS = new Set(['.md', '.ps1', '.psm1', '.yaml', '.yml', '.json', '.js', '.cjs', '.mjs', '.ts', '.txt', '.sh', '']);

function normaliseWhitespace(text) {
  return text
    .split('\n')
    .map((l) => l.replace(/[ \t]+$/, ''))
    .join('\n')
    .replace(/\n{3,}/g, '\n\n')
    .trim();
}

function stripPowerShellComments(text) {
  const out = [];
  let hereEnd = null; // the terminator of the here-string we are inside, e.g. "'@"
  let inBlock = false;
  for (const line of text.split('\n')) {
    if (hereEnd) {
      out.push(line);
      if (line.startsWith(hereEnd)) hereEnd = null;
      continue;
    }
    const t = line.trim();
    if (inBlock) {
      if (t.endsWith('#>')) inBlock = false;
      continue;
    }
    if (t.startsWith('<#')) {
      if (!t.endsWith('#>') || t.length < 4) inBlock = true;
      continue;
    }
    if (/^#(?!requires\b)/i.test(t)) continue;
    out.push(line);
    const opener = /@(['"])$/.exec(line.trimEnd());
    if (opener) hereEnd = `${opener[1]}@`;
  }
  return out.join('\n');
}

/** Canonical form of a file's content for hashing. `content` is a Buffer or string. */
function normalise(relPath, content) {
  const ext = path.extname(relPath).toLowerCase();
  if (!TEXT_EXTENSIONS.has(ext) && Buffer.isBuffer(content)) return content;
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
  const files = [...new Set(relFiles)].sort();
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
