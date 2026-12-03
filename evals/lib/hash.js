'use strict';
// Content hashes for stamps. A hash must change when an asset's meaning changes and must NOT
// change for cosmetic edits, so files are normalised first:
//   - CRLF -> LF, trailing whitespace stripped, runs of blank lines collapsed, ends trimmed
//   - comments removed, by file type and only in unambiguous forms:
//       .md                      <!-- ... --> blocks
//       .ps1 .psm1 .sh .yml .yaml  full-line `#` comments (and <# ... #> blocks for PowerShell)
//       .js .cjs .mjs .ts        full-line `//` comments and /* ... */ blocks that start a line
//       .json                    re-serialised (drops formatting differences)
// Inline/trailing comments are left alone on purpose: stripping them safely needs a parser,
// and a false "unchanged" is worse than a false "changed".

const crypto = require('node:crypto');
const fs = require('node:fs');
const path = require('node:path');

function stripBlankRuns(text) {
  return text
    .split('\n')
    .map((l) => l.replace(/[ \t]+$/, ''))
    .join('\n')
    .replace(/\n{3,}/g, '\n\n')
    .trim();
}

function normalise(relPath, content) {
  let text = String(content).replace(/^﻿/, '').replace(/\r\n?/g, '\n');
  const ext = path.extname(relPath).toLowerCase();

  if (ext === '.md') {
    text = text.replace(/<!--[\s\S]*?-->/g, '');
  } else if (['.ps1', '.psm1'].includes(ext)) {
    text = text.replace(/^[ \t]*<#[\s\S]*?#>[ \t]*$/gm, '');
    text = text.replace(/^[ \t]*#(?!requires\b).*$/gim, '');
  } else if (['.sh', '.yml', '.yaml'].includes(ext)) {
    text = text.replace(/^[ \t]*#.*$/gm, '');
  } else if (['.js', '.cjs', '.mjs', '.ts'].includes(ext)) {
    text = text.replace(/^[ \t]*\/\*[\s\S]*?\*\/[ \t]*$/gm, '');
    text = text.replace(/^[ \t]*\/\/.*$/gm, '');
  } else if (ext === '.json') {
    try {
      return JSON.stringify(JSON.parse(text));
    } catch {
      // Not valid JSON: fall through to whitespace normalisation.
    }
  }
  return stripBlankRuns(text);
}

/** All files under `absPath` (a file or a directory), as sorted repo-relative forward-slash paths. */
function listFiles(repoRoot, relPath, exclude = () => false) {
  const abs = path.join(repoRoot, relPath);
  if (!fs.existsSync(abs)) return [];
  const out = [];
  const walk = (dir) => {
    for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
      const full = path.join(dir, entry.name);
      const rel = path.relative(repoRoot, full).split(path.sep).join('/');
      if (exclude(rel)) continue;
      if (entry.isDirectory()) walk(full);
      else if (entry.isFile()) out.push(rel);
    }
  };
  if (fs.statSync(abs).isDirectory()) walk(abs);
  else if (!exclude(relPath)) out.push(relPath.split(path.sep).join('/'));
  return out.sort();
}

/** sha256 over (path, normalised content) of every file; a missing path hashes as "absent". */
function hashFiles(repoRoot, relFiles) {
  const h = crypto.createHash('sha256');
  const files = [...new Set(relFiles)].sort();
  if (files.length === 0) h.update('<absent>');
  for (const rel of files) {
    h.update(rel);
    h.update('\0');
    h.update(normalise(rel, fs.readFileSync(path.join(repoRoot, rel), 'utf8')));
    h.update('\0');
  }
  return h.digest('hex');
}

module.exports = { normalise, listFiles, hashFiles };
