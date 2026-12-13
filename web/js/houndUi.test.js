/**
 * Unit tests for the Hound mode UI (FR-160 to FR-164, design D7): Fox rows, the sheet actions, the switch rule and the "worked" tag.
 * The Fox predicate copies the cases of the daemon's QsoMessageParsing.TrySplitDxpedition. NFR-021: Q-prefix calls only.
 * Our call is Q1OFZ; the Fox is Q3FOX.
 *
 * Run with: node --test web/js/houndUi.test.js  (or: node --test web/js/*.test.js)
 */

import { test } from 'node:test';
import assert    from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';
import {
  isFoxRowTokens, foxRowInfo, foxRowTitle, showWorkedTag, WORKED_TAG_TITLE,
  classifyDecodeRow, applyDecodeRowClasses, isContestFormTokens,
} from './decodeRowClasses.js';
import { rowSheetActions } from './phoneLayout.js';
import {
  houndUiState, houndModeKind, shouldClearHoundRefusal, confirmDialogText, houndRefusalText,
  HOUND_CLICK_STARTED_LINE, HOUND_MANUAL_LINE,
} from './houndMode.js';

const OWN = 'Q1OFZ';
const IDLE = { txCallsign: OWN, role: 'answerer', state: 'Idle', partnerSelect: 'First' };
const cls = (message, ctx = IDLE) => classifyDecodeRow(message, ctx);
const tokens = (m) => m.split(' ').filter(Boolean);

// ── FR-160: what a Fox row is ────────────────────────────────────────────────────────────────────────────

test('FR-160: callable Fox rows are marked, with the Fox call resolved', () => {
  for (const m of ['Q9ABC RR73; Q1OFZ <Q3FOX> -12', 'Q9ABC RR73; Q9XYZ <Q3FOX/P> +03', 'Q9ABC RR73; Q9XYZ <Q3FOX> -12']) {
    const c = cls(m);
    assert.equal(c.fox, true, m);
    assert.equal(c.foxCallable, true, m);
    assert.equal(c.foxUnresolved, false, m);
    assert.equal(c.foxSignOff, false, m);
  }
});

test('FR-160: a Fox row whose second call is ours (a report to us) stays callable and is also a partner row', () => {
  const c = cls('Q9ABC RR73; Q1OFZ <Q3FOX> -12');
  assert.equal(c.foxCallable, true);
  assert.equal(c.partner, true);
});

test('FR-160: an unresolved hash is marked but not callable, and is a partner row when it names us', () => {
  const c = cls('Q9ABC RR73; Q1OFZ <...> -12');
  assert.equal(c.fox, true);
  assert.equal(c.foxCallable, false);
  assert.equal(c.foxUnresolved, true);
  assert.equal(c.partner, true);
  assert.equal(cls('Q9ABC RR73; Q9XYZ <....> -12').foxUnresolved, true);
});

test('FR-160: the Fox signing us off (first call ours or our base call) is marked, a partner row, and not callable', () => {
  for (const [m, call] of [
    ['Q1OFZ RR73; Q9ABC <Q3FOX> -09', 'Q1OFZ'],
    ['Q1OFZ RR73; Q9ABC <Q3FOX> -09', 'Q1OFZ/P'],
    ['Q1OFZ/P RR73; Q9ABC <Q3FOX> -09', 'Q1OFZ'],
  ]) {
    const c = cls(m, { ...IDLE, txCallsign: call });
    assert.equal(c.fox, true, `${m} as ${call}`);
    assert.equal(c.foxCallable, false, `${m} as ${call}`);
    assert.equal(c.foxSignOff, true, `${m} as ${call}`);
    // `partner` is the older rule (the token is our call or "<our call>/..."), so a base call against a /P call is not flagged by it.
    if (call === 'Q1OFZ') assert.equal(c.partner, true, `${m} as ${call}`);
  }
});

test('FR-160: rows that are NOT Fox rows (the cases of the daemon\'s TrySplitDxpedition, RTTY Roundup, plain CQ and standard messages)', () => {
  for (const m of [
    'TU; Q9XYZ Q1ABC R 579 MA', 'Q9XYZ Q1ABC 579 MA', 'Q9XYZ Q1ABC 559 0013',   // ARRL RTTY Roundup
    'CQ Q3FOX AB12', 'Q1OFZ Q3FOX -12', 'Q1OFZ Q3FOX RR73',                       // a Fox's CQ and standard messages
    'Q9ABC RR73 Q1OFZ <Q3FOX> -12',                                                 // no ';'
    'Q9ABC RR73; Q1OFZ Q3FOX -12',                                                  // no brackets
    'Q9ABC RR73; Q1OFZ -12',                                                        // 4 tokens
    'Q9ABC RR73; Q1OFZ <Q3FOX> -12 X',                                              // 6 tokens
    'Q9ABC rr73; Q1OFZ <Q3FOX> -12',                                                // the token is case-sensitive
    'Q9ABC RR73; Q1OFZ <> -12',                                                     // fourth token shorter than 3
  ]) {
    const c = cls(m);
    assert.equal(c.fox, false, m);
    assert.equal(c.foxCallable, false, m);
  }
});

test('FR-160: the RTTY Roundup rows stay display-only for the responder class (isContestFormTokens is unchanged)', () => {
  assert.equal(isContestFormTokens(tokens('TU; Q9XYZ Q1ABC R 579 MA')), true);
  assert.equal(isContestFormTokens(tokens('Q9XYZ Q1ABC 579 MA')), true);
  assert.equal(isContestFormTokens(tokens('Q9XYZ Q1ABC 559 0013')), true);
  assert.equal(isContestFormTokens(tokens('CQ Q3FOX AB12')), false);
  assert.equal(isFoxRowTokens(tokens('TU; Q9XYZ Q1ABC R 579 MA')), false);
});

test('FR-160: a Fox row is a type 0.1 text whatever our callsign is, and an empty callsign marks it callable', () => {
  assert.deepEqual(foxRowInfo('Q9ABC RR73; Q9XYZ <Q3FOX> -12', ''), { fox: true, callable: true, unresolved: false, signOff: false });
  assert.deepEqual(foxRowInfo('CQ Q3FOX AB12', OWN), { fox: false, callable: false, unresolved: false, signOff: false });
});

test('FR-160: applyDecodeRowClasses adds decode-fox, and the older classes are unchanged', () => {
  const added = [];
  const tr = { classList: { add: (...c) => added.push(...c) } };
  applyDecodeRowClasses(tr, cls('Q9ABC RR73; Q1OFZ <Q3FOX> -12'));
  assert.deepEqual(added.sort(), ['decode-fox', 'decode-partner']);
  const none = [];
  applyDecodeRowClasses({ classList: { add: (...c) => none.push(...c) } }, cls('CQ Q3FOX AB12'));
  assert.deepEqual(none, ['decode-cq']);
});

test('FR-160: the tooltip says which kind of Fox row it is, and a row that is not a Fox row has none', () => {
  assert.match(foxRowTitle(cls('Q9ABC RR73; Q9XYZ <Q3FOX> -12')), /Double-click to call it/);
  assert.match(foxRowTitle(cls('Q9ABC RR73; Q9XYZ <...> -12')), /not been received in full/);
  assert.match(foxRowTitle(cls('Q1OFZ RR73; Q9ABC <Q3FOX> -09')), /signing off with you/);
  assert.equal(foxRowTitle(cls('CQ Q3FOX AB12')), '');
});

// ── FR-163: the "worked" tag ─────────────────────────────────────────────────────────────────────────────

test('FR-163: the worked tag is shown on a Fox row whose contact is thisBand, and only then', () => {
  const fox = cls('Q9ABC RR73; Q9XYZ <Q3FOX> -12');
  assert.equal(showWorkedTag(fox, { contact: 'thisBand' }), true);
  assert.equal(showWorkedTag(fox, { contact: 'differentBand' }), false);
  assert.equal(showWorkedTag(fox, { contact: 'never' }), false);
  assert.equal(showWorkedTag(fox, undefined), false);
  assert.equal(showWorkedTag(fox, null), false);
  assert.equal(showWorkedTag(cls('Q9ABC RR73; Q9XYZ <...> -12'), { contact: 'thisBand' }), false, 'an unresolved Fox row has no call');
  assert.equal(showWorkedTag(cls('CQ Q3FOX AB12'), { contact: 'thisBand' }), false, 'a row that is not a Fox row has the Ctc column');
  assert.match(WORKED_TAG_TITLE, /one QSO per band/);
});

// ── FR-161/FR-164: the sheet actions, every cell of the D3 table ─────────────────────────────────────────

const ids = (actions) => actions.map((a) => a.label);
const CALL = ['Call this Fox'];

test('FR-161: D3 table, Fox row callable - Call this Fox in all three modes', () => {
  const c = cls('Q9ABC RR73; Q9XYZ <Q3FOX> -12');
  for (const mode of ['off', 'manual', 'clickStarted']) assert.deepEqual(ids(rowSheetActions(c, mode)), CALL, mode);
});

test('FR-161: D3 table, Fox row unresolved - none off and click-started, Call this Fox when ticked by hand', () => {
  const c = cls('Q9ABC RR73; Q9XYZ <...> -12');
  assert.deepEqual(rowSheetActions(c, 'off'), []);
  assert.deepEqual(ids(rowSheetActions(c, 'manual')), CALL);
  assert.deepEqual(rowSheetActions(c, 'clickStarted'), []);
});

test('FR-161: D3 table, Fox row whose first call is ours - none off and click-started, Call this Fox when ticked by hand', () => {
  const c = cls('Q1OFZ RR73; Q9ABC <Q3FOX> -09');
  assert.deepEqual(rowSheetActions(c, 'off'), []);
  assert.deepEqual(ids(rowSheetActions(c, 'manual')), CALL);
  assert.deepEqual(rowSheetActions(c, 'clickStarted'), []);
});

test('FR-161: D3 table, any other row - the old actions off, Call this Fox when ticked by hand, the old actions again when click-started', () => {
  const cq = cls('CQ Q9XYZ AB12');
  assert.deepEqual(ids(rowSheetActions(cq, 'off')), ['Answer']);
  assert.deepEqual(ids(rowSheetActions(cq, 'manual')), CALL);
  assert.deepEqual(ids(rowSheetActions(cq, 'clickStarted')), ['Answer']);

  const plain = cls('Q9ABC Q9XYZ -12');
  assert.deepEqual(rowSheetActions(plain, 'off'), []);
  assert.deepEqual(ids(rowSheetActions(plain, 'manual')), CALL);
  assert.deepEqual(rowSheetActions(plain, 'clickStarted'), []);

  const responder = cls('Q1OFZ Q9ABC JO22', { ...IDLE, role: 'caller', state: 'WaitAnswer', partnerSelect: 'None' });
  assert.deepEqual(ids(rowSheetActions(responder, 'clickStarted')), ['Answer', 'Select']);
});

test('FR-161: a Fox row wins over partner while Hound mode is off (a type 0.1 row that names us has no answerer meaning)', () => {
  const c = cls('Q9ABC RR73; Q1OFZ <Q3FOX> -12');
  assert.equal(c.partner, true);
  assert.deepEqual(ids(rowSheetActions(c, 'off')), CALL);
  assert.deepEqual(rowSheetActions(cls('Q9ABC RR73; Q1OFZ <...> -12'), 'off'), [], 'and an unresolved one has no sheet');
});

test('FR-161: the older boolean spelling still means "ticked by hand" / off', () => {
  assert.deepEqual(ids(rowSheetActions(cls('Q9ABC Q9XYZ -12'), true)), CALL);
  assert.deepEqual(rowSheetActions(cls('Q9ABC Q9XYZ -12'), false), []);
  assert.deepEqual(rowSheetActions(cls('Q9ABC Q9XYZ -12')), []);
});

// ── FR-162: the visibility rule ──────────────────────────────────────────────────────────────────────────

test('FR-162: the switch row is shown while Hound mode is on or when the setting asks for it; the notice only while on', () => {
  for (const houndActive of [false, true]) for (const showHoundSwitch of [false, true]) for (const clickStarted of [false, true]) {
    const ui = houndUiState({ houndActive, showHoundSwitch, clickStarted });
    const label = JSON.stringify({ houndActive, showHoundSwitch, clickStarted });
    assert.equal(ui.rowShown, houndActive || showHoundSwitch, label);
    assert.equal(ui.noticeShown, houndActive, label);
    if (!houndActive) assert.equal(ui.secondLine, '', label);
    else assert.equal(ui.secondLine, clickStarted ? HOUND_CLICK_STARTED_LINE : HOUND_MANUAL_LINE, label);
  }
});

test('FR-162: default (setting off, mode off) shows no switch; mode on shows the switch and the notice whatever the setting; setting on shows the switch', () => {
  assert.deepEqual(houndUiState({ houndActive: false, showHoundSwitch: false, clickStarted: false }),
    { rowShown: false, noticeShown: false, secondLine: '' });
  const on = houndUiState({ houndActive: true, showHoundSwitch: false, clickStarted: false });
  assert.equal(on.rowShown, true);
  assert.equal(on.noticeShown, true);
  assert.equal(houndUiState({ houndActive: false, showHoundSwitch: true, clickStarted: false }).rowShown, true);
});

test('FR-161: the second line says how the mode ends, and is never wrong for how it started', () => {
  assert.match(HOUND_CLICK_STARTED_LINE, /switches off when this call ends/);
  assert.match(HOUND_CLICK_STARTED_LINE, /Double-clicking any other decode ends it/);
  assert.match(HOUND_MANUAL_LINE, /after a completed QSO with a Fox/);
  assert.doesNotMatch(HOUND_MANUAL_LINE, /this call ends/);
});

test('FR-161: houndModeKind is off, manual or clickStarted', () => {
  assert.equal(houndModeKind({ houndActive: false, clickStarted: true }), 'off');
  assert.equal(houndModeKind({ houndActive: true, clickStarted: false }), 'manual');
  assert.equal(houndModeKind({ houndActive: true, clickStarted: true }), 'clickStarted');
});

// ── the refusal stays visible, the confirmation text ─────────────────────────────────────────────────────

test('FR-161: a refusal shown while Hound mode is off is not cleared by a status render; a new engagement clears it', () => {
  assert.equal(shouldClearHoundRefusal({ houndActive: false, partner: null, prevPartner: null }), false);
  assert.equal(shouldClearHoundRefusal({ houndActive: false, partner: 'Q3FOX', prevPartner: null }), false);
  assert.equal(shouldClearHoundRefusal({ houndActive: true, partner: 'Q3FOX', prevPartner: 'Q3FOX' }), false, 'the same partner');
  assert.equal(shouldClearHoundRefusal({ houndActive: true, partner: null, prevPartner: 'Q3FOX' }), false, 'a pick refused during an engagement');
  assert.equal(shouldClearHoundRefusal({ houndActive: true, partner: 'Q4OTH', prevPartner: 'Q3FOX' }), true);
  assert.match(houndRefusalText('offset-below-1000-hz'), /1000 Hz or higher/);
});

test('FR-163/FR-164: the daemon\'s questions are shown as they are; an older statement gets the old question appended', () => {
  const worked = 'Q3FOX is already in your log on this band. A Fox counts one QSO per band. Call it again?';
  assert.equal(confirmDialogText(worked), worked);
  const leave = 'Q3FOX has sent you its report and its RR73 may still come. Leave this QSO? It will not be in your log.';
  assert.equal(confirmDialogText(leave), leave);
  assert.equal(confirmDialogText('This callsign looks implausible.'), 'This callsign looks implausible.\n\nTransmit to this target anyway?');
});

// ── wiring, pinned as text (main.js touches the DOM at load, so it is read, not imported) ────────────────

const here = dirname(fileURLToPath(import.meta.url));
const main = readFileSync(join(here, 'main.js'), 'utf8').replace(/\r\n/g, '\n');
const api  = readFileSync(join(here, 'api.js'), 'utf8').replace(/\r\n/g, '\n');
const html = readFileSync(join(here, '..', 'index.html'), 'utf8').replace(/\r\n/g, '\n');

test('FR-161: the engage-decode double-click sends houndPick on the first post AND on the confirmation retry', () => {
  const posts = [...main.matchAll(/postTxEngageDecode\(\s*r\.message,[^)]*\)/g)].map((m) => m[0]);
  assert.equal(posts.length, 2);
  for (const p of posts) assert.match(p, /houndPick\s*\)$/, p);
  assert.match(main, /const houndPick = rowClass\.fox && rowClass\.foxCallable && houndKind === 'off';/);
});

test('FR-161: houndPick is posted only when true, so every other pick is unchanged', () => {
  assert.match(api, /\.\.\.\(houndPick \? \{ houndPick: true \} : \{\}\)/);
});

test('FR-160: an uncallable Fox row does nothing on a double-click unless Hound mode was ticked by hand', () => {
  assert.match(main, /if \(rowClass\.fox && !rowClass\.foxCallable && houndKind !== 'manual'\) return;/);
});

test('FR-160/FR-163: handleDecodes decorates Fox rows, and the badges are text, not colour', () => {
  assert.match(main, /if \(rowClass\.fox\) decorateFoxRow\(tr, messageCell, r, rowClass\);/);
  assert.match(main, /badge\.textContent = 'Fox';/);
  assert.match(main, /worked\.textContent = 'worked';/);
  assert.match(main, /if \(cls\.foxCallable\) tr\.style\.cursor = 'pointer';/);
});

test('FR-162: the switch row starts hidden, the notice has its second line, and the label explains Hound mode', () => {
  assert.match(html, /<div id="hound-mode-row" class="tx-pileup-row" hidden>/);
  assert.match(html, /id="hound-notice-line2"/);
  assert.match(html, /double-click a decode marked Fox/);
});

test('FR-162: the page reads tx.showHoundSwitch from the config and renders from the pure rule', () => {
  assert.match(main, /houndSwitchSetting = config\.tx\?\.showHoundSwitch === true;/);
  assert.match(main, /houndUiState\(\{ houndActive, showHoundSwitch: houndSwitchSetting, clickStarted: currentHoundClickStarted \}\)/);
});

test('FR-161: the status render keeps a refusal that was shown while Hound mode is off', () => {
  assert.match(main, /shouldClearHoundRefusal\(\{ houndActive: currentTxRole === 'hound', partner, prevPartner \}\)/);
  assert.doesNotMatch(main, /if \(!houndActive \|\| \(partner != null && partner !== prevPartner\)\) showHoundRefusal\(null\);/);
});

test('FR-162: Settings posts tx.showHoundSwitch only when changed, from its own checkbox', () => {
  const settings = readFileSync(join(here, 'settings.js'), 'utf8').replace(/\r\n/g, '\n');
  const page     = readFileSync(join(here, '..', 'settings.html'), 'utf8').replace(/\r\n/g, '\n');
  assert.match(settings, /changedSetting\('showHoundSwitch', _loadedShowHoundSwitch, /);
  assert.match(settings, /_loadedShowHoundSwitch\s*=\s*tx\.showHoundSwitch \?\? false;/);
  assert.match(page, /id="tx-show-hound-switch"/);
  assert.match(page, /Show the Hound mode switch on the main page/);
  assert.match(page, /double-click a decode marked Fox/);
});
