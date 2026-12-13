/**
 * OSD-ACT (FR-181): a decode shown as unconfirmed is marked, and no manual engage path in the panel acts on it: double-click, the single click that selects a
 * responder, and the phone action sheet. main.js touches the DOM at import, so its wiring is pinned as text; the rule itself is the pure module's.
 *
 * Run with: node --test web/js/unconfirmedRow.test.js  (or: node --test web/js/*.test.js)
 */

import { test } from 'node:test';
import assert    from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';

import { isUnconfirmedRow, UNCONFIRMED_TAG, UNCONFIRMED_TITLE } from './decodeRowClasses.js';

const here = dirname(fileURLToPath(import.meta.url));
const main = readFileSync(join(here, 'main.js'), 'utf8').replace(/\r\n/g, '\n');
const css  = readFileSync(join(here, '..', 'css', 'app.css'), 'utf8').replace(/\r\n/g, '\n');

test('FR-181: only a decode the daemon marked is unconfirmed', () => {
  assert.equal(isUnconfirmedRow({ osdUnconfirmed: true }), true);
  assert.equal(isUnconfirmedRow({ osdUnconfirmed: false }), false);
  assert.equal(isUnconfirmedRow({}), false);
  assert.equal(isUnconfirmedRow(undefined), false);
  assert.equal(UNCONFIRMED_TAG, 'unconf');
  assert.match(UNCONFIRMED_TITLE, /cannot be answered or selected/);
});

test('FR-181: handleDecodes marks an unconfirmed row and leaves before attaching any click, double-click or highlight', () => {
  const branch = main.indexOf('if (isUnconfirmedRow(r)) {\n      decorateUnconfirmedRow(tr, messageCell);\n      decodesBody.prepend(tr);\n      continue;\n    }');
  assert.ok(branch > 0, 'the unconfirmed branch is missing');
  const loop = main.indexOf('for (const r of results) {', main.indexOf('function handleDecodes('));
  assert.ok(loop > 0 && branch > loop);
  for (const later of ['applyDecodeRowClasses(tr, rowClass)', 'postTxSelectResponder(', "tr.addEventListener('dblclick'", "tr.addEventListener('click'"])
    assert.ok(main.indexOf(later, loop) > branch, `${later} must come after the unconfirmed branch`);
  assert.doesNotMatch(main.slice(loop, branch), /addEventListener/);
});

test('FR-181: the phone sheet opens for no unconfirmed row, so it offers neither Answer nor Select', () => {
  assert.match(main, /if \(!tr \|\| !r \|\| isUnconfirmedRow\(r\)\) return;[^\n]*\n\s*const sheetClass = /);
});

test('FR-181: the mark is a worded tag with its own style, not colour alone', () => {
  assert.match(main, /badge\.textContent = UNCONFIRMED_TAG;/);
  assert.match(main, /tr\.title = UNCONFIRMED_TITLE;/);
  assert.match(css, /\.unconfirmed-badge \{/);
  assert.match(css, /tr\.decode-unconfirmed td \{/);
});
