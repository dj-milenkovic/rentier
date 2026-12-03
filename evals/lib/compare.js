'use strict';

/**
 * Orders strings by UTF-16 code unit: the order of a bare `.sort()`, but spelled out. Hashes and
 * stamps.json depend on one fixed order on every machine, which `localeCompare` would not give.
 */
function byCodeUnit(a, b) {
  if (a < b) return -1;
  return a > b ? 1 : 0;
}

module.exports = { byCodeUnit };
