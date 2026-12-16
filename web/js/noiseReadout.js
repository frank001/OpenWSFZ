/**
 * Level and mains-hum read-out for the status bar (NOISE-HUM, FR-187).
 *
 * Pure functions only: the page (main.js) feeds them the rows of the `noise` WebSocket event and of
 * `GET /api/v1/noise/history`, and puts what they return into the DOM. The page computes no alert: it draws the
 * `alert` flag and `baseline` the daemon sends with each row.
 *
 * A row is `{ utc, dialMhz, levelDbfs, floorDb, ft8BandDb, hum50Db, hum100Db, tx, alert, baseline, humDb }`:
 * numbers, the cycle stamp (`yyMMdd_HHmmss`, UTC) and flags, nothing else.
 *
 * @module noiseReadout
 */

/** 60 minutes of 15 s windows. */
export const HISTORY_MAX = 240;

/** One cycle is 15 s; a row is due this long after its stamp, plus the decode latency. */
const CYCLE_MS = 15_000;

/**
 * A reading older than this (past the end of its own window) is no longer shown: capture is down or decoding is off,
 * and a stale number is worse than a dash. Three cycles.
 */
export const STALE_AFTER_MS = 3 * CYCLE_MS;

/** Trend line box, in SVG user units (about 60 x 16 px on screen). */
export const TREND_WIDTH  = 60;
export const TREND_HEIGHT = 16;
const TREND_PAD = 1;

/** The level of an empty capture is -999 in the file; a trend line floored here still shows the dip. */
export const TREND_LEVEL_FLOOR_DBFS = -120;

const MINUS = '−';
const DASH  = '—';
const ALERT_MARK = '▲';

/**
 * Appends a row and keeps the newest {@link HISTORY_MAX}. Does not change the array it is given.
 * @param {object[]} history  oldest first
 * @param {object}   row
 * @returns {object[]}
 */
export function pushRow(history, row) {
  const next = history.concat([row]);
  return next.length > HISTORY_MAX ? next.slice(next.length - HISTORY_MAX) : next;
}

/**
 * The history as the daemon sent it: oldest first, at most {@link HISTORY_MAX}, rows without numbers dropped.
 * @param {unknown} rows
 * @returns {object[]}
 */
export function normaliseHistory(rows) {
  if (!Array.isArray(rows)) return [];
  const ok = rows.filter((r) => r && typeof r.utc === 'string' && Number.isFinite(r.levelDbfs) && Number.isFinite(r.humDb));
  return ok.length > HISTORY_MAX ? ok.slice(ok.length - HISTORY_MAX) : ok;
}

/** Whole dB with an explicit sign and a true minus, `+18` / `−46` / `+0`. */
export function formatSigned(db) {
  const n = Math.round(db);
  if (n < 0) return `${MINUS}${-n}`;
  return `+${n}`;
}

/** Epoch milliseconds of a `yyMMdd_HHmmss` UTC stamp, or NaN. */
export function parseUtcStamp(stamp) {
  const m = /^(\d{2})(\d{2})(\d{2})_(\d{2})(\d{2})(\d{2})$/.exec(stamp ?? '');
  if (!m) return NaN;
  return Date.UTC(2000 + Number(m[1]), Number(m[2]) - 1, Number(m[3]), Number(m[4]), Number(m[5]), Number(m[6]));
}

/**
 * True when the newest row is too old to show: its window closed more than {@link STALE_AFTER_MS} ago.
 * @param {object|undefined} row
 * @param {number} nowMs
 */
export function isStale(row, nowMs) {
  if (!row) return true;
  const start = parseUtcStamp(row.utc);
  if (Number.isNaN(start)) return true;
  return nowMs - (start + CYCLE_MS) > STALE_AFTER_MS;
}

/**
 * The points attribute of a trend polyline for `values` (oldest first): the newest value at the right edge, one slot per
 * cycle of the full hour (so a short history is drawn on the right, time-true), scaled to the series' own minimum and
 * maximum. A flat series is a centred horizontal line. Fewer than two values give no line.
 * @param {number[]} values
 * @returns {string}
 */
export function trendPoints(values) {
  const v = values.slice(-HISTORY_MAX);
  if (v.length < 2) return '';
  let lo = Infinity, hi = -Infinity;
  for (const x of v) { if (x < lo) lo = x; if (x > hi) hi = x; }
  const span = hi - lo;
  const usable = TREND_HEIGHT - 2 * TREND_PAD;
  const offset = HISTORY_MAX - v.length;
  return v.map((x, i) => {
    const px = ((offset + i) / (HISTORY_MAX - 1)) * TREND_WIDTH;
    const py = span === 0 ? TREND_HEIGHT / 2 : TREND_PAD + usable * (1 - (x - lo) / span);
    return `${px.toFixed(1)},${py.toFixed(1)}`;
  }).join(' ');
}

/** One line per number the daemon sent, for the `title` attribute. */
export function tooltipText(row) {
  if (!row) return 'No level measurement yet.';
  const t = parseUtcStamp(row.utc);
  const hhmmss = Number.isNaN(t) ? row.utc : new Date(t).toISOString().slice(11, 19);
  const f1 = (x) => (Math.round(x * 10) / 10).toFixed(1);
  const lines = [
    `Cycle ${hhmmss} UTC${row.tx ? ' (we transmitted: not used for the alert)' : ''}`,
    `Level ${f1(row.levelDbfs)} dBFS`,
    `Hum 50 Hz band ${f1(row.hum50Db)} dB over floor`,
    `Hum 100 Hz band ${f1(row.hum100Db)} dB over floor`,
    `Floor ${f1(row.floorDb)}, FT8 band ${f1(row.ft8BandDb)} (night-report units)`,
  ];
  if (row.baseline !== null && row.baseline !== undefined) lines.push(`Hum baseline (30 min median) ${f1(row.baseline)} dB`);
  if (row.alert) lines.push('Hum alert: the last 4 cycles are 10 dB or more above the baseline');
  return lines.join('\n');
}

/**
 * Everything the page draws, from the history and the clock.
 * @param {object[]} history  oldest first
 * @param {number}   nowMs
 * @returns {{levelText:string, humText:string, alert:boolean, title:string, levelPoints:string, humPoints:string, hasData:boolean}}
 */
export function describeReadout(history, nowMs) {
  const last = history.length ? history[history.length - 1] : undefined;
  if (isStale(last, nowMs)) {
    return { levelText: DASH, humText: DASH, alert: false, title: 'No recent level measurement.', levelPoints: '', humPoints: '', hasData: false };
  }
  const alert = last.alert === true;
  return {
    levelText:   `${formatSigned(last.levelDbfs)} dBFS`,
    humText:     `${formatSigned(last.humDb)} dB${alert ? ` ${ALERT_MARK}` : ''}`,
    alert,
    title:       tooltipText(last),
    levelPoints: trendPoints(history.map((r) => Math.max(r.levelDbfs, TREND_LEVEL_FLOOR_DBFS))),
    humPoints:   trendPoints(history.map((r) => r.humDb)),
    hasData:     true,
  };
}
