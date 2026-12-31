'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const { createLimiter, retryAdvice, withRetry } = require('../lib/retry');

const MIN = 60_000;

/** A clock that only moves when something sleeps. */
function harness(responses, maxWaitMin = 10) {
  let time = 1_000_000;
  const slept = [];
  const state = { attempts: 0, slept, limiter: createLimiter() };
  state.run = () =>
    withRetry(async () => responses[Math.min(state.attempts++, responses.length - 1)], {
      limiter: state.limiter,
      maxWaitMs: maxWaitMin * MIN,
      now: () => time,
      sleep: async (ms) => {
        slept.push(ms);
        time += ms;
      },
    });
  state.limitedFor = (min) => ({ error: 'limit', retry: { kind: 'usage-limit', resetsAtMs: time + min * MIN } });
  return state;
}

test('withRetry_Finished_RunsOnceAndHidesAdvice', async () => {
  const h = harness([{ output: 'x', retry: null }]);
  assert.deepEqual(await h.run(), { output: 'x' });
  assert.equal(h.attempts, 1);
});

test('withRetry_LimitResetsWithinBudget_WaitsThenRepeats', async () => {
  const responses = [null, { output: 'ok' }];
  const h = harness(responses);
  responses[0] = h.limitedFor(5);
  assert.deepEqual(await h.run(), { output: 'ok' });
  assert.deepEqual(h.slept, [5.5 * MIN]);
});

test('withRetry_LimitResetsTooLate_ErrorsAndLaterRunsDoNotStart', async () => {
  const responses = [];
  const h = harness(responses);
  responses[0] = h.limitedFor(120);
  assert.match((await h.run()).error, /usage limit reached/);
  assert.match((await h.run()).error, /usage limit reached/);
  assert.equal(h.attempts, 1);
  assert.deepEqual(h.slept, []);
});

test('withRetry_ResetTimeUnknown_ErrorsWithoutWaiting', async () => {
  const h = harness([{ error: 'limit', retry: { kind: 'usage-limit', resetsAtMs: Infinity } }]);
  assert.match((await h.run()).error, /reset time unknown/);
  assert.deepEqual(h.slept, []);
});

test('withRetry_TransientFailures_GivesUpAfterTwoRepeats', async () => {
  const h = harness([{ error: 'API 529', retry: { kind: 'transient' } }]);
  assert.deepEqual(await h.run(), { error: 'API 529' });
  assert.equal(h.attempts, 3);
});

test('retryAdvice_OnlyInfrastructureCauses_AreRepeated', () => {
  const failed = (apiErrorStatus) => ({ result: { isError: true, apiErrorStatus } });
  assert.deepEqual(retryAdvice({ rateLimited: true, rateLimitResetsAtMs: 5 }), { kind: 'usage-limit', resetsAtMs: 5 });
  assert.deepEqual(retryAdvice(failed(529)), { kind: 'transient' });
  assert.deepEqual(retryAdvice(failed(429)), { kind: 'transient' });
  assert.equal(retryAdvice(failed(400)), null);
  assert.equal(retryAdvice(failed(null)), null);
  assert.equal(retryAdvice({ result: null }), null);
});
