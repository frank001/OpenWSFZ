/**
 * Who is calling in a CQ message (FR-142). The daemon's rule without its callsign parser. No DOM;
 * tested in cqCaller.test.js.
 *
 * @module cqCaller
 */

/** A CQ modifier: 1 to 4 letters, or exactly 3 digits. */
const MODIFIER = /^([A-Z]{1,4}|[0-9]{3})$/;
/** A 4-character Maidenhead grid. */
const GRID = /^[A-R]{2}[0-9]{2}$/;

/**
 * 3 tokens: token 2 when token 1 is a modifier and token 2 is not a grid, else token 1.
 * 4 or more tokens: token 2.
 *
 * @param {string} message Full FT8 message text, starting with "CQ".
 * @returns {string|null}
 */
export function extractCqCallsign(message) {
  const tokens = message.split(' ');
  if (tokens.length === 3) return MODIFIER.test(tokens[1]) && !GRID.test(tokens[2]) ? tokens[2] : tokens[1];
  if (tokens.length >= 4) return tokens[2];
  return null;
}
