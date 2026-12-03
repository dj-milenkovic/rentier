'use strict';
// InstructionsLoaded hook injected into eval runs via `claude --settings`. Appends the hook's
// stdin payload (file_path, load_reason, memory_type, ...) as one JSON line to the file named by
// the EVALS_INSTRUCTIONS_LOG environment variable. Observational only: always exits 0 and
// prints nothing, so it never changes what the session sees.

const fs = require('node:fs');

let data = '';
process.stdin.setEncoding('utf8');
process.stdin.on('data', (chunk) => {
  data += chunk;
});
process.stdin.on('end', () => {
  const log = process.env.EVALS_INSTRUCTIONS_LOG;
  if (log && data.trim()) {
    try {
      fs.appendFileSync(log, JSON.stringify(JSON.parse(data)) + '\n');
    } catch {
      // Never disturb the session under test.
    }
  }
});
