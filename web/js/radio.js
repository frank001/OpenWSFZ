/**
 * The Radio control window (issue #252 step 2, FR-122): Transmit and Receiver tabs over
 * `GET /api/v1/rig/controls` and the rig POST endpoints. Opened in the main page's modal dialog like
 * Settings (`?embedded=1`). It polls about once a second while it is open, which IS the daemon's 5 s
 * lease; closing removes the iframe and so ends the polling.
 *
 * The window never shows a value it sent unless the radio read it back: a set shows the read-back or
 * the daemon's reason, and on a failure the control returns to the last value the radio reported.
 */

import {
  isEmbedded, getRigControls, postRigPower, postRigMode, postRigLevel, postRigFunc,
} from './api.js';
import { strengthToSUnits, powerLimits, visibleTabs, bannerText } from './radioLogic.js';

/** `postMessage` type that asks the main page to close the Radio window. */
const RADIO_CLOSE_MESSAGE = 'owsfz.radio.close';
const POLL_MS = 1000;

/** @param {string} id @returns {any} */
const $ = (id) => document.getElementById(id);

/** Readable text for the daemon's refusal reasons. */
const REASONS = {
  transmitting: 'not while transmitting',
  'over-cap': 'above the power cap',
  'out-of-range': 'out of range',
  'not-a-step': 'not a step this radio offers',
  'not-allowed': 'not allowed',
  'not-connected': 'not connected',
  'not-settable': 'this radio cannot set it',
  'not-in-mode-list': 'not a mode of this radio',
};
/** @param {{status: number, body: any}} res */
const reasonOf = (res) => REASONS[res.body?.reason] ?? res.body?.reason ?? `error ${res.status}`;

/** @type {any} the last reply of /rig/controls */
let last = null;

// ── Tabs (role="tab", like Settings) ───────────────────────────────────────

const tabs = {
  transmit: { btn: $('radio-tab-btn-transmit'), panel: $('radio-tab-transmit') },
  receiver: { btn: $('radio-tab-btn-receiver'), panel: $('radio-tab-receiver') },
};

/** @param {'transmit'|'receiver'} which */
function activateTab(which) {
  for (const [name, t] of Object.entries(tabs)) {
    const on = name === which;
    t.btn.classList.toggle('active', on);
    t.btn.setAttribute('aria-selected', String(on));
    t.panel.classList.toggle('active', on);
  }
}
tabs.transmit.btn.addEventListener('click', () => activateTab('transmit'));
tabs.receiver.btn.addEventListener('click', () => activateTab('receiver'));

// ── Rendering ──────────────────────────────────────────────────────────────

/** A control the operator is editing right now is not overwritten by a poll. */
const editing = (el) => document.activeElement === el;

/** @param {HTMLSelectElement} sel @param {Array<[string,string]>} options @param {string} value */
function fillSelect(sel, options, value) {
  const wanted = JSON.stringify(options);
  if (sel.dataset.options !== wanted) {
    sel.replaceChildren(...options.map(([v, text]) => {
      const o = document.createElement('option');
      o.value = v; o.textContent = text;
      return o;
    }));
    sel.dataset.options = wanted;
  }
  if (!editing(sel)) sel.value = value;
}

/** @param {string} id @param {boolean} shown */
const show = (id, shown) => { $(id).hidden = !shown; };

/** @param {any} c the controls reply (or null) */
function render(c) {
  const banner = bannerText(c);
  $('radio-banner').textContent = banner;
  $('radio-banner').hidden = banner === '';
  const usable = banner === '';
  const keyed = usable && c.keyed === true;

  const vis = visibleTabs(c);
  tabs.transmit.btn.hidden = !vis.transmit;
  tabs.receiver.btn.hidden = !vis.receiver;
  if (usable && !vis.transmit && vis.receiver) activateTab('receiver');

  // ── Transmit ──
  const ind = $('radio-tx-indicator');
  ind.textContent = keyed ? 'TRANSMITTING' : 'Receiving';
  ind.classList.toggle('on', keyed);

  const lim = usable ? powerLimits(c.power, c.capWatts) : null;
  const range = $('radio-power-range'), num = $('radio-power-number');
  const powerOk = lim !== null;
  for (const el of [range, num]) {
    el.disabled = !powerOk;
    if (lim) { el.min = String(lim.min); el.max = String(lim.max); }
  }
  if (powerOk && typeof c.power.watts === 'number' && !editing(range) && !editing(num)) {
    range.value = num.value = String(Math.round(c.power.watts));
  }
  if (!powerOk && usable) $('radio-power-msg').textContent = 'range not known yet';

  const modes = c?.modes ?? [];
  const modeSel = $('radio-mode');
  const shownModes = c?.mode && !modes.includes(c.mode) ? [c.mode, ...modes] : modes;
  fillSelect(modeSel, shownModes.map((m) => [m, m]), c?.mode ?? '');
  modeSel.disabled = !usable || keyed || modes.length === 0;
  if (keyed) $('radio-mode-msg').textContent = 'not while transmitting';
  else if ($('radio-mode-msg').textContent === 'not while transmitting') $('radio-mode-msg').textContent = '';

  const m = c?.meters ?? {};
  const fmt = (v, digits) => (keyed && typeof v === 'number' ? v.toFixed(digits) : '—');
  $('radio-meter-output').textContent =
    keyed && typeof m.outputWatts === 'number' ? `${m.outputWatts.toFixed(1)} W`
    : keyed && typeof m.outputFraction === 'number' ? `${(m.outputFraction * 100).toFixed(0)} %` : '—';
  $('radio-meter-swr').textContent = fmt(m.swr, 1);
  $('radio-meter-alc').textContent = fmt(m.alc, 2);
  $('radio-meter-hint').hidden = keyed;
  document.querySelector('.radio-meters')?.classList.toggle('greyed', !keyed);

  // ── Receiver ──
  const r = c?.receiver ?? {};
  const s = typeof m.strengthDb === 'number' && !keyed ? m.strengthDb : null;
  $('radio-smeter-text').textContent = s === null ? '—' : `${strengthToSUnits(s)} (${Math.round(s)} dB)`;
  if (s !== null) $('radio-smeter').value = Math.max(-54, Math.min(60, s));
  $('radio-smeter-hint').textContent = keyed ? 'not while transmitting' : '';
  $('radio-field-smeter').classList.toggle('greyed', keyed);

  const dbOptions = (list) => [['0', 'Off'], ...(list ?? []).filter((v) => v !== 0).map((v) => [String(v), `${v} dB`])];
  show('radio-field-preamp', r.preampOptions != null);
  fillSelect($('radio-preamp'), dbOptions(r.preampOptions), String(r.preampDb ?? 0));
  show('radio-field-att', r.attOptions != null);
  fillSelect($('radio-att'), dbOptions(r.attOptions), String(r.attDb ?? 0));
  $('radio-preamp').disabled = $('radio-att').disabled = !usable;

  for (const [id, field, value] of [['radio-nb', 'radio-field-nb', r.nb], ['radio-nr', 'radio-field-nr', r.nr]]) {
    show(field, value != null);
    if (value != null && !editing($(id))) $(id).checked = value;
    $(id).disabled = !usable;
  }

  for (const [id, field, rng, value] of [['radio-af', 'radio-field-af', r.afRange, r.af], ['radio-rf', 'radio-field-rf', r.rfRange, r.rf]]) {
    show(field, rng != null);
    const el = $(id);
    if (rng) { el.min = String(rng.min); el.max = String(rng.max); }
    if (typeof value === 'number' && !editing(el)) el.value = String(value);
    el.disabled = !usable;
  }
}

// ── Sets: show the read-back or the reason, never an unconfirmed value ─────

/**
 * @param {string} msgId  element beside the control
 * @param {Promise<{ok: boolean, status: number, body: any}>} request
 * @param {(body: any) => string} onOk  applies the read-back, returns the text to show
 */
async function applySet(msgId, request, onOk) {
  $(msgId).textContent = 'setting…';
  try {
    const res = await request;
    if (res.ok) {
      $(msgId).textContent = onOk(res.body);
    } else {
      $(msgId).textContent = reasonOf(res);
      render(last);   // back to the last value the radio reported
    }
  } catch {
    $(msgId).textContent = 'no answer from the daemon';
    render(last);
  }
}

/** Power, sent on release (the `change` event), clamped to the slider's limits. */
function commitPower(source) {
  const lim = powerLimits(last?.power, last?.capWatts);
  if (!lim) return;
  const w = Math.min(lim.max, Math.max(lim.min, Number(source.value)));
  if (!Number.isFinite(w)) return;
  applySet('radio-power-msg', postRigPower(w), (b) => {
    const back = b.readBackWatts;
    if (typeof back === 'number') $('radio-power-range').value = $('radio-power-number').value = String(Math.round(back));
    return typeof back === 'number' ? `rig: ${back.toFixed(1)} W` : 'set';
  });
}
$('radio-power-range').addEventListener('change', (e) => commitPower(e.target));
$('radio-power-number').addEventListener('change', (e) => commitPower(e.target));

$('radio-mode').addEventListener('change', (e) => {
  applySet('radio-mode-msg', postRigMode(e.target.value), (b) => {
    if (b.readBackMode) $('radio-mode').value = b.readBackMode;
    return b.readBackMode ? `rig: ${b.readBackMode}` : 'set';
  });
});

for (const [id, name, msg] of [['radio-preamp', 'PREAMP', 'radio-preamp-msg'], ['radio-att', 'ATT', 'radio-att-msg']]) {
  $(id).addEventListener('change', (e) => {
    applySet(msg, postRigLevel(name, Number(e.target.value)), (b) => {
      $(id).value = String(Math.round(b.readBack));
      return `rig: ${Math.round(b.readBack) === 0 ? 'Off' : `${Math.round(b.readBack)} dB`}`;
    });
  });
}

for (const [id, name, msg] of [['radio-nb', 'NB', 'radio-nb-msg'], ['radio-nr', 'NR', 'radio-nr-msg']]) {
  $(id).addEventListener('change', (e) => {
    applySet(msg, postRigFunc(name, e.target.checked), (b) => {
      $(id).checked = b.readBack === true;
      return `rig: ${b.readBack ? 'on' : 'off'}`;
    });
  });
}

for (const [id, name, msg] of [['radio-af', 'AF', 'radio-af-msg'], ['radio-rf', 'RF', 'radio-rf-msg']]) {
  $(id).addEventListener('change', (e) => {
    applySet(msg, postRigLevel(name, Number(e.target.value)), (b) => {
      $(id).value = String(b.readBack);
      return `rig: ${Number(b.readBack).toFixed(2)}`;
    });
  });
}

// ── Polling: each GET is the lease ─────────────────────────────────────────

async function tick() {
  try {
    last = await getRigControls();
    render(last);
  } catch {
    last = null;
    render(null);
  } finally {
    setTimeout(tick, POLL_MS);
  }
}

// ── Embedded in the main page's modal dialog (like Settings) ───────────────

function requestParentClose() {
  window.parent.postMessage({ type: RADIO_CLOSE_MESSAGE }, location.origin);
}

if (isEmbedded) {
  document.documentElement.classList.add('settings-embedded');
  const back = $('back-link');
  back.textContent = 'Close';
  back.addEventListener('click', (e) => { e.preventDefault(); requestParentClose(); });
  document.addEventListener('keydown', (e) => {
    if (e.key !== 'Escape') return;
    e.preventDefault();
    requestParentClose();
  });
}

render(null);
tick();
