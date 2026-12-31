'use strict';
// Repeat a run that infrastructure cut short. A repeat always starts from a fresh worktree, so
// nothing from the interrupted attempt can leak into the graded one.
//
//   usage limit   every run of the eval pauses until the limit resets, if that fits in the wait
//                 budget; otherwise this run and the ones still queued end as errors at once,
//                 instead of each creating a worktree only to be rejected
//   API trouble   (429, 5xx) a few attempts with growing pauses

const TRANSIENT_PAUSES_MS = [30_000, 120_000];
const RESET_MARGIN_MS = 30_000;

/** Shared by all runs of one eval process. */
const createLimiter = () => ({ blockedUntil: 0 });

const defaultSleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

/**
 * What to do about a run that did not finish, or null when repeating it would not help.
 * @returns {{ kind: 'usage-limit', resetsAtMs: number } | { kind: 'transient' } | null}
 */
function retryAdvice(trace) {
  if (trace.rateLimited) return { kind: 'usage-limit', resetsAtMs: trace.rateLimitResetsAtMs ?? Infinity };
  const status = trace.result?.isError ? Number(trace.result.apiErrorStatus) : 0;
  return status === 429 || status >= 500 ? { kind: 'transient' } : null;
}

function limitError(blockedUntil, maxWaitMs) {
  const reset = Number.isFinite(blockedUntil) ? `resets ${new Date(blockedUntil).toISOString()}` : 'reset time unknown';
  return `usage limit reached (${reset}), beyond the ${Math.round(maxWaitMs / 60_000)} min wait budget`;
}

/**
 * @param {() => Promise<{ error?: string, retry?: object|null }>} attempt  one complete run
 * @param {{ limiter: object, maxWaitMs: number, sleep?: Function, now?: Function }} opts
 *   maxWaitMs: how long this run may wait in total for usage limits to reset
 * @returns the last attempt's response, without its `retry` field
 */
async function withRetry(attempt, { limiter, maxWaitMs, sleep = defaultSleep, now = Date.now }) {
  let waited = 0;
  let transientFailures = 0;
  for (;;) {
    const pause = limiter.blockedUntil - now();
    if (pause > 0) {
      if (waited + pause > maxWaitMs) return { error: limitError(limiter.blockedUntil, maxWaitMs) };
      console.error(`evals: usage limit reached; waiting ${Math.ceil(pause / 60_000)} min for it to reset`);
      await sleep(pause);
      waited += pause;
    }
    const { retry, ...response } = await attempt();
    if (!retry) return response;
    if (retry.kind === 'usage-limit') {
      limiter.blockedUntil = Math.max(limiter.blockedUntil, Math.max(retry.resetsAtMs, now()) + RESET_MARGIN_MS);
      continue;
    }
    if (transientFailures >= TRANSIENT_PAUSES_MS.length) return response;
    await sleep(TRANSIENT_PAUSES_MS[transientFailures++]);
  }
}

module.exports = { createLimiter, retryAdvice, withRetry };
