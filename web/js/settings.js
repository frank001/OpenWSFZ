/**
 * Settings page logic.
 * - Loads audio devices and current config from the API on page load.
 * - Populates the device selector, port field, and logging controls.
 * - Handles Save: POSTs updated config and shows success/error feedback.
 *
 * @module settings
 */

import { isEmbedded, getConfig, getDevices, getOutputDevices, postConfig, getStatus, getSerialPorts, getFrequencies, postFrequencies, postCatRetry, postPttTest, postSystemRestart, getApiKey, getLogsTail, getRegionDataStatus, postRegionDataRefresh, getRegionDataLookup } from './api.js';
import { resolveUnknownCheckboxDisplay } from './decodeNoiseSuppression.js';
import { changedSetting, unlistedDevice, deviceFriendlyName, remoteAccessWarningNeeded } from './settingsLogic.js';
import { pttRefusalSentence } from './pttReasons.js';
import { waitForNewInstance, followCatUntilSettled } from './restartLogic.js';
import { startStatusPoll } from './statusPoll.js';
import { createPaletteEditor } from './paletteEditor.js';
import { decoderEffortShown, decoderThreadsPayload, decoderThreadsLoaded, decoderThreadsAutoHint, decoderChoicePayload } from './decoderThreads.js';

const deviceSelect          = /** @type {HTMLSelectElement} */ (document.getElementById('device-select'));
const outputDeviceSelect    = /** @type {HTMLSelectElement} */ (document.getElementById('output-device-select'));
const portInput             = /** @type {HTMLInputElement}  */ (document.getElementById('port-input'));
const cycleCountdownToggle  = /** @type {HTMLInputElement}  */ (document.getElementById('cycle-countdown-toggle'));
const logLevelSelect        = /** @type {HTMLSelectElement} */ (document.getElementById('log-level-select'));
const saveBtn               = /** @type {HTMLButtonElement} */ (document.getElementById('save-btn'));
const feedback              = /** @type {HTMLElement}       */ (document.getElementById('feedback'));
const unsavedBadge          = /** @type {HTMLElement}       */ (document.getElementById('unsaved-badge'));
const backLink              = /** @type {HTMLAnchorElement} */ (document.getElementById('back-link'));

// Decode log controls (p9)
const decodeLogEnabled      = /** @type {HTMLInputElement}  */ (document.getElementById('decode-log-enabled'));
const decodeLogPath         = /** @type {HTMLInputElement}  */ (document.getElementById('decode-log-path'));
const decodeLogDialFreq     = /** @type {HTMLInputElement}  */ (document.getElementById('decode-log-dial-freq'));
const decodeLogDependent    = /** @type {HTMLElement}       */ (document.getElementById('decode-log-dependent'));
const decodeLogDialFreqHint = /** @type {HTMLElement}       */ (document.getElementById('decode-log-dial-freq-hint'));

// CAT controls (p16)
const catEnabled         = /** @type {HTMLInputElement}  */ (document.getElementById('cat-enabled'));
const catRigModel        = /** @type {HTMLSelectElement} */ (document.getElementById('cat-rig-model'));
const catSerialPort      = /** @type {HTMLSelectElement} */ (document.getElementById('cat-serial-port'));
const catSerialRefreshBtn = /** @type {HTMLButtonElement} */ (document.getElementById('cat-serial-refresh'));
const catBaudRate        = /** @type {HTMLInputElement}  */ (document.getElementById('cat-baud-rate'));
const catRigctldHost     = /** @type {HTMLInputElement}  */ (document.getElementById('cat-rigctld-host'));
const catRigctldPort     = /** @type {HTMLInputElement}  */ (document.getElementById('cat-rigctld-port'));
// Issue #252: optional rigctld launch, power cap and transmit interlock.
const catLaunchEnabled   = /** @type {HTMLInputElement}  */ (document.getElementById('cat-launch-enabled'));
const catLaunchPath      = /** @type {HTMLInputElement}  */ (document.getElementById('cat-launch-path'));
const catLaunchModel     = /** @type {HTMLInputElement}  */ (document.getElementById('cat-launch-model'));
const catLaunchRigPort   = /** @type {HTMLInputElement}  */ (document.getElementById('cat-launch-rigport'));
const catLaunchBaud      = /** @type {HTMLInputElement}  */ (document.getElementById('cat-launch-baud'));
const catLaunchExtra     = /** @type {HTMLTextAreaElement}*/ (document.getElementById('cat-launch-extra'));
const catLaunchState     = /** @type {HTMLElement}       */ (document.getElementById('cat-launch-state'));
const catMaxPower        = /** @type {HTMLInputElement}  */ (document.getElementById('cat-max-power'));
const txInterlockEnabled = /** @type {HTMLInputElement}  */ (document.getElementById('tx-interlock-enabled'));
const txInterlockMode    = /** @type {HTMLInputElement}  */ (document.getElementById('tx-interlock-mode'));
const catPollInterval    = /** @type {HTMLInputElement}  */ (document.getElementById('cat-poll-interval'));
const catSerialFields    = /** @type {HTMLElement}       */ (document.getElementById('cat-serial-fields'));
const catRigctldFields   = /** @type {HTMLElement}       */ (document.getElementById('cat-rigctld-fields'));
const catStatusValue     = /** @type {HTMLElement}       */ (document.getElementById('cat-status-value'));
const catRetryBtn        = /** @type {HTMLButtonElement} */ (document.getElementById('cat-retry-btn'));

// PTT Config controls (cat-tx-ptt, FR-057).
const pttMethod            = /** @type {HTMLSelectElement} */ (document.getElementById('ptt-method'));
const pttSerialFields      = /** @type {HTMLElement}       */ (document.getElementById('ptt-serial-fields'));
const pttSerialPort        = /** @type {HTMLSelectElement} */ (document.getElementById('ptt-serial-port'));
const pttSerialRefreshBtn  = /** @type {HTMLButtonElement} */ (document.getElementById('ptt-serial-refresh'));
const pttSerialLine        = /** @type {HTMLSelectElement} */ (document.getElementById('ptt-serial-line'));
const pttTimingFields      = /** @type {HTMLElement}       */ (document.getElementById('ptt-timing-fields'));
const pttLeadTimeMs        = /** @type {HTMLInputElement}  */ (document.getElementById('ptt-lead-time-ms'));
const pttTailTimeMs        = /** @type {HTMLInputElement}  */ (document.getElementById('ptt-tail-time-ms'));
const pttWatchdogTimeoutMs = /** @type {HTMLInputElement}  */ (document.getElementById('ptt-watchdog-timeout-ms'));
const pttTestBtn           = /** @type {HTMLButtonElement} */ (document.getElementById('ptt-test-btn'));
const pttTestBadge         = /** @type {HTMLElement}       */ (document.getElementById('ptt-test-badge'));

// FR-137: what the daemon is running now, and the ptt section as the page loaded it.
const pttRunningLine       = /** @type {HTMLElement} */ (document.getElementById('ptt-running'));
const pttRestartNotice     = /** @type {HTMLElement} */ (document.getElementById('ptt-restart-notice'));
const pttRestartText       = /** @type {HTMLElement} */ (document.getElementById('ptt-restart-text'));
const pttRestartNoticeLink = /** @type {HTMLAnchorElement} */ (document.getElementById('ptt-restart-notice-link'));
/** @type {ReturnType<typeof collectPtt>|null} */
let _loadedPtt = null;
/** @type {string|null} */
let _pttRunning = null;
/** The saved ptt.method as this page last knew it; null until the configuration is loaded. */
let _savedPttMethod = null;
/** True while a PTT test is in progress, so a status poll does not re-enable the button. */
let _pttTestRunning = false;

// FR-134: the one switch that stops all transmitting.
const txTransmitAllowed = /** @type {HTMLInputElement} */ (document.getElementById('tx-transmit-allowed'));
/** The value the page loaded; the save posts it only when the operator changed it. */
let _loadedTransmitAllowed = true;

// FR-162: "Show the Hound mode switch on the main page" (tx.showHoundSwitch, stored in the daemon config).
const txShowHoundSwitch = /** @type {HTMLInputElement} */ (document.getElementById('tx-show-hound-switch'));
let _loadedShowHoundSwitch = false;

// Restart Daemon action (remote-daemon-restart).
const restartDaemonBtn     = /** @type {HTMLButtonElement} */ (document.getElementById('restart-daemon-btn'));
const restartDaemonStatus  = /** @type {HTMLElement}       */ (document.getElementById('restart-daemon-status'));
const remoteAccessRestartLink = /** @type {HTMLAnchorElement} */ (document.getElementById('remote-access-restart-link'));

// General tab controls (callsign, grid, watchdog, retry moved from TX fieldset)
const txCallsign        = /** @type {HTMLInputElement} */ (document.getElementById('general-callsign'));
const txGrid            = /** @type {HTMLInputElement} */ (document.getElementById('general-grid'));
const txWatchdogMinutes = /** @type {HTMLInputElement} */ (document.getElementById('general-watchdog-minutes'));
const txRetryCount      = /** @type {HTMLInputElement} */ (document.getElementById('general-retry-count'));

// TX Mode and Partner Selection (qso-caller)
const generalTxRole               = /** @type {HTMLSelectElement} */ (document.getElementById('general-tx-role'));
const generalCallerPartnerSelect  = /** @type {HTMLSelectElement} */ (document.getElementById('general-caller-partner-select'));
const callerPartnerSelectGroup    = /** @type {HTMLElement}       */ (document.getElementById('caller-partner-select-group'));

// QSO log confirmation dialog toggle (qso-log-dialog)
const generalQsoConfirmation = /** @type {HTMLInputElement} */ (document.getElementById('general-qso-confirmation'));

/**
 * Role value captured on page load. Used to detect a role change on save so
 * a restart notice can be shown (task 8.7).
 * @type {string}
 */
let _loadedTxRole = 'Answerer';

// Logging controls
const loggingFileEnabled    = /** @type {HTMLInputElement}  */ (document.getElementById('logging-file-enabled'));
const loggingDirectory      = /** @type {HTMLInputElement}  */ (document.getElementById('logging-directory'));
const loggingFileLogLevel   = /** @type {HTMLSelectElement} */ (document.getElementById('logging-file-log-level'));
const loggingSchedule       = /** @type {HTMLSelectElement} */ (document.getElementById('logging-rotation-schedule'));
const loggingTime           = /** @type {HTMLInputElement}  */ (document.getElementById('logging-rotation-time'));
const loggingDay            = /** @type {HTMLSelectElement} */ (document.getElementById('logging-rotation-day'));
const loggingMaxFiles       = /** @type {HTMLInputElement}  */ (document.getElementById('logging-max-files'));
// Audio archive controls (config-save-preserves-unsent-settings, Part C).
const archiveMode           = /** @type {HTMLSelectElement} */ (document.getElementById('archive-mode'));
const archiveDirectory      = /** @type {HTMLInputElement}  */ (document.getElementById('archive-directory'));
const archiveMaxSizeMb      = /** @type {HTMLInputElement}  */ (document.getElementById('archive-max-size-mb'));
const archiveMaxAgeHours    = /** @type {HTMLInputElement}  */ (document.getElementById('archive-max-age-hours'));
const archiveWriteManifest  = /** @type {HTMLInputElement}  */ (document.getElementById('archive-write-manifest'));

// Bounds the daemon enforces (400 otherwise) — mirrors CycleAudioArchiveConfig.MinMaxSizeMb,
// MinMaxAgeHours and MaxMaxAgeHours. 0 or a negative value would make the retention sweep delete
// the whole archive, so the page refuses to send one.
const ARCHIVE_MIN_SIZE_MB   = 1;
const ARCHIVE_MIN_AGE_HOURS = 1;
const ARCHIVE_MAX_AGE_HOURS = 87600;

const loggingDependent      = /** @type {HTMLElement}       */ (document.getElementById('logging-dependent'));
const loggingTimeGroup      = /** @type {HTMLElement}       */ (document.getElementById('logging-time-group'));
const loggingDayGroup       = /** @type {HTMLElement}       */ (document.getElementById('logging-day-group'));

// Frequencies tab controls (FR-043)
const freqTbody  = /** @type {HTMLTableSectionElement} */ (document.getElementById('freq-tbody'));
const addFreqBtn = /** @type {HTMLButtonElement}       */ (document.getElementById('add-freq-btn'));

// Native shim version display (daemon-status-visibility)
const shimVersionValue = /** @type {HTMLElement} */ (document.getElementById('shim-version-value'));

// Region data tab controls (region-lookup-data-refresh, f-006 §6.5)
const regionDataStatusSummary = /** @type {HTMLElement}       */ (document.getElementById('region-data-status-summary'));
const regionDataRefreshBtn    = /** @type {HTMLButtonElement} */ (document.getElementById('region-data-refresh-btn'));
const regionDataLookupInput   = /** @type {HTMLInputElement}  */ (document.getElementById('region-data-lookup-input'));
const regionDataLookupBtn     = /** @type {HTMLButtonElement} */ (document.getElementById('region-data-lookup-btn'));
const regionDataLookupResult  = /** @type {HTMLElement}       */ (document.getElementById('region-data-lookup-result'));

// decode-noise-suppression: Region data tab's suppression controls.
const suppressUnknownRegion   = /** @type {HTMLInputElement}  */ (document.getElementById('suppress-unknown-region'));
const suppressSynthetic       = /** @type {HTMLInputElement}  */ (document.getElementById('suppress-synthetic'));

// External Programs tab controls (gridtracker-udp-reporting).
const extRepEnabled        = /** @type {HTMLInputElement}         */ (document.getElementById('ext-rep-enabled'));
const extRepTbody          = /** @type {HTMLTableSectionElement}  */ (document.getElementById('ext-rep-tbody'));
const addExtRepTargetBtn   = /** @type {HTMLButtonElement}        */ (document.getElementById('add-ext-rep-target-btn'));
const extRepHonourInbound  = /** @type {HTMLInputElement}         */ (document.getElementById('ext-rep-honour-inbound'));
const extRepRestrictReplies = /** @type {HTMLInputElement}        */ (document.getElementById('ext-rep-restrict-replies-to-filter'));

// PSK Reporter upload (psk-reporter-upload, #262). host and port are configuration-file only and are NOT on this page.
const pskReporterEnabled = /** @type {HTMLInputElement} */ (document.getElementById('psk-reporter-enabled'));
const pskReporterAntenna = /** @type {HTMLInputElement} */ (document.getElementById('psk-reporter-antenna'));
const pskReporterLocator = /** @type {HTMLInputElement} */ (document.getElementById('psk-reporter-locator'));
const pskReporterLocatorError = /** @type {HTMLElement}  */ (document.getElementById('psk-reporter-locator-error'));
const pskReporterStatusLine   = /** @type {HTMLElement}  */ (document.getElementById('psk-reporter-status'));

// Advanced Decoder Settings controls (decoder-settings-page)
const decoderK     = /** @type {HTMLInputElement}  */ (document.getElementById('decoder-k'));
const decoderCorr  = /** @type {HTMLInputElement}  */ (document.getElementById('decoder-corr'));
const decoderNhard = /** @type {HTMLInputElement}  */ (document.getElementById('decoder-nhard'));
const decoderReset = /** @type {HTMLButtonElement} */ (document.getElementById('decoder-reset'));
// DR-2 / operator threads setting: the lean engine's effort and worker-thread count (decoder.effort, decoder.threads).
const decoderEffort  = /** @type {HTMLSelectElement} */ (document.getElementById('decoder-effort'));
const decoderThreads = /** @type {HTMLInputElement}  */ (document.getElementById('decoder-threads'));
const decoderThreadsHost = /** @type {HTMLElement}    */ (document.getElementById('decoder-threads-host'));
const decoderThreadsAuto = /** @type {HTMLElement}    */ (document.getElementById('decoder-threads-auto'));
// decodes-before-slot-end (FR-131): the partial pass switch and its cut (decoder.partialPassEnabled, decoder.partialPassAtSeconds).
const decoderPartial   = /** @type {HTMLInputElement} */ (document.getElementById('decoder-partial'));
const decoderPartialAt = /** @type {HTMLInputElement} */ (document.getElementById('decoder-partial-at'));
/**
 * True while the thread field is automatic: set on load (absent or 0 stored) and by "Reset to defaults"; cleared the moment the operator types or steps
 * the field (the 'input' event, which a programmatic .value assignment does not fire). Automatic posts 0, so a save never freezes the auto value.
 */
let _decoderThreadsAuto = true;
let _hostProcessorCount = null;
function syncDecoderThreadsAutoHint() {
  if (!decoderThreadsAuto) return;
  const text = _decoderThreadsAuto ? decoderThreadsAutoHint(_hostProcessorCount) : '';
  decoderThreadsAuto.textContent = text;
  decoderThreadsAuto.hidden = text === '';
}
/** The raw stored effort string and what the select showed for it; an unknown stored word shows the default and is sent back as stored until the operator changes the select. */
let _decoderEffortLoadedRaw = null, _decoderEffortShown = 'normal';

// Remote access controls (lan-remote-access)
const remoteAccessEnabled         = /** @type {HTMLInputElement}  */ (document.getElementById('remote-access-enabled'));
const remoteAccessPassphrase      = /** @type {HTMLInputElement}  */ (document.getElementById('remote-access-passphrase'));
const remoteAccessPassphraseGroup = /** @type {HTMLElement}       */ (document.getElementById('remote-access-passphrase-group'));
const remoteAccessPassToggle      = /** @type {HTMLButtonElement} */ (document.getElementById('remote-access-passphrase-toggle'));
const remoteAccessRestartWarning  = /** @type {HTMLElement}       */ (document.getElementById('remote-access-restart-warning'));
const remoteAccessDisclaimer      = /** @type {HTMLElement}       */ (document.getElementById('remote-access-disclaimer'));

// D-LAN-005: update the back-link to carry the API key so navigating back to the
// main page does not trigger an auth redirect.
// `backLink` is already captured at module scope above.
(function () {
  const key = getApiKey();
  if (key && backLink) {
    backLink.href = '/?key=' + encodeURIComponent(key);
  }
})();

// ── Tab switching (FR-035) ────────────────────────────────────────────────

const TAB_STORAGE_KEY = 'settings-tab';
const tabBtns   = /** @type {NodeListOf<HTMLButtonElement>} */ (document.querySelectorAll('.settings-tab-btn'));
const tabPanels = /** @type {NodeListOf<HTMLElement>}       */ (document.querySelectorAll('.settings-tab-panel'));

/** The Colours tab's editor, once it exists (it is created further down). */
let _paletteEditorForTabs = null;

function activateTab(panelId) {
  tabBtns.forEach(btn => {
    const isActive = btn.getAttribute('aria-controls') === panelId;
    btn.classList.toggle('active', isActive);
    btn.setAttribute('aria-selected', String(isActive));
  });
  tabPanels.forEach(panel => {
    panel.classList.toggle('active', panel.id === panelId);
  });
  sessionStorage.setItem(TAB_STORAGE_KEY, panelId);
  document.getElementById('settings-form').classList.toggle('on-colours', panelId === 'tab-colours');
  _paletteEditorForTabs?.setVisible(panelId === 'tab-colours');
}

tabBtns.forEach(btn => {
  btn.addEventListener('click', async () => {
    const panelId = btn.getAttribute('aria-controls');
    if (!panelId) return;
    // FR-145: unsaved colour changes are asked about before the tab is left.
    if (panelId !== 'tab-colours' && _paletteEditorForTabs?.dirty() && !(await _paletteEditorForTabs.leave())) return;
    activateTab(panelId);
  });
});

// Restore last active tab on load.
const savedTab = sessionStorage.getItem(TAB_STORAGE_KEY);
if (savedTab && document.getElementById(savedTab)) {
  activateTab(savedTab);
}

// ── Serial port enumeration (FR-038) ─────────────────────────────────────

let portsLoaded = false;

/**
 * Populates a serial-port <select> from GET /api/v1/serial/ports, preserving/prepending
 * its currently-configured value. Shared by the CAT and PTT serial-port fields (cat-tx-ptt
 * task 17.6) — each field owns its own "loaded" flag and select element, so refreshing one
 * never touches the other.
 * @param {HTMLSelectElement} selectEl
 */
async function loadSerialPortsInto(selectEl) {
  try {
    const ports      = await getSerialPorts();
    const configured = selectEl.value;

    selectEl.innerHTML = '';
    if (ports.length === 0) {
      const opt = document.createElement('option');
      opt.value       = configured || '';
      opt.textContent = configured ? configured : '(no ports found)';
      selectEl.appendChild(opt);
    } else {
      // If the configured value is not in the list, prepend it.
      const allPorts = ports.includes(configured) || !configured
        ? ports
        : [configured, ...ports];

      for (const p of allPorts) {
        const opt = document.createElement('option');
        opt.value       = p;
        opt.textContent = p;
        selectEl.appendChild(opt);
      }
      selectEl.value = configured || ports[0] || '';
    }
  } catch {
    // Best-effort; leave the select with its current content.
  }
}

async function loadSerialPorts() {
  await loadSerialPortsInto(catSerialPort);
  portsLoaded = true;
}

catRigModel.addEventListener('change', () => {
  updateCatVisibility();
  if (catRigModel.value === 'SerialCat' && !portsLoaded) {
    loadSerialPorts();
  }
});

catSerialRefreshBtn.addEventListener('click', () => {
  portsLoaded = false;
  loadSerialPorts();
});

// ── PTT serial port enumeration (cat-tx-ptt, task 17.6) ──────────────────

let pttPortsLoaded = false;

async function loadPttSerialPorts() {
  await loadSerialPortsInto(pttSerialPort);
  pttPortsLoaded = true;
}

pttMethod.addEventListener('change', () => {
  updatePttVisibility();
  if (pttMethod.value === 'SerialRtsDtr' && !pttPortsLoaded) {
    loadPttSerialPorts();
  }
});

pttSerialRefreshBtn.addEventListener('click', () => {
  pttPortsLoaded = false;
  loadPttSerialPorts();
});

// ── Dial frequency lock (FR-037) ──────────────────────────────────────────

function updateDialFreqLock() {
  const locked = catEnabled.checked;
  decodeLogDialFreq.disabled = locked;
  if (locked) {
    decodeLogDialFreqHint.textContent =
      'Overridden by CAT — the live rig frequency is used while polling is active.';
  } else {
    decodeLogDialFreqHint.textContent =
      'Your radio\'s VFO setting — written to each ALL.TXT line. ' +
      'Leave at 0.000 if you do not need this column.';
  }
}

catEnabled.addEventListener('change', updateDialFreqLock);

// ── Opaque server-managed fields (FR-039) ────────────────────────────────
// Fields the UI does not expose as editable must be carried forward unchanged
// when saving, to prevent the POST from resetting them to null.

let catOpaqueFields = {};

/**
 * D-LINUX-001: on platforms with no audio device enumeration (e.g. Linux,
 * where GET /api/v1/audio/devices returns [] by design and the audio device
 * is configured manually in the JSON config file, such as "pulse"), the
 * device <select> has no option matching the configured audioDeviceId. The
 * dropdown therefore falls back to its empty "(none)" selection even though
 * a device IS configured. Populated here on load whenever that situation is
 * detected; carried forward verbatim by the Save handler so an unrelated
 * settings save does not silently null out the manually-configured device.
 * @type {{audioDeviceId?: string|null, audioDeviceFriendlyName?: string|null}}
 */
let audioOpaqueFields = {};

// FR-138: the configured devices the daemon did not list when the page loaded.
/** @type {ReturnType<typeof unlistedDevice>} */
let _unlistedCapture = null;
/** @type {ReturnType<typeof unlistedDevice>} */
let _unlistedOutput = null;

/** Adds the "not in the current device list" option when the configured id is not offered. */
function addUnlistedOption(select, configuredId, configuredName) {
  const unlisted = unlistedDevice(configuredId, configuredName, Array.from(select.options, o => o.value));
  if (unlisted) {
    const opt = document.createElement('option');
    opt.value       = unlisted.id;
    opt.textContent = unlisted.label;
    select.appendChild(opt);
  }
  return unlisted;
}

// D-LINUX-001: once the operator deliberately interacts with the device
// dropdown, its value (including an explicit "(none)") is authoritative —
// stop carrying forward the stale opaque value so a genuine clear-selection
// is respected rather than silently reverted.
deviceSelect.addEventListener('change', () => { audioOpaqueFields = {}; });

// decode-noise-suppression (design.md Decision 3): SuppressUnknownRegion is a tri-state
// persisted value (null = "operator hasn't decided yet", true/false = explicit). The checkbox
// itself only ever shows a boolean (the persisted value once explicit, or the live-resolved
// effective value while still unset — see renderRegionDataStatus below), so a boolean
// checked/unchecked read alone cannot tell "unset, currently displaying the computed default"
// apart from "explicitly set to this same value." `_suppressUnknownRegionRaw` tracks the actual
// tri-state value to send on Save: seeded from the persisted config on load (task 4.2), and only
// ever promoted from null to an explicit boolean by the 'change' listener below on genuine user
// interaction (never by the programmatic `.checked =` assignment in renderRegionDataStatus).
/** @type {boolean|null} */
let _suppressUnknownRegionRaw = null;

if (suppressUnknownRegion) {
  suppressUnknownRegion.addEventListener('change', () => {
    _suppressUnknownRegionRaw = suppressUnknownRegion.checked;
  });
}

// ── Colours (FR-145) ──────────────────────────────────────────────────────

const paletteEditor = createPaletteEditor({ onChange: () => syncDirtyUI() });
_paletteEditorForTabs = paletteEditor;
paletteEditor.setVisible(document.getElementById('tab-colours').classList.contains('active'));

// ── Dirty-state snapshot (FR-040) ────────────────────────────────────────

/** JSON string of form values captured immediately after a successful page load.
 *  Compared against the current form state to determine the dirty flag.
 *  @type {string}
 */
let _cleanSnapshot = '';

/**
 * Serialise all editable form fields into the same shape as the postConfig
 * payload.  Used for dirty-state detection; NOT used for the actual save
 * (the save handler remains the authoritative source to avoid duplication).
 *
 * @returns {string}  JSON string of the current form values.
 */
function snapshotForm() {
  return JSON.stringify({
    // FR-145: the unsaved colour changes are part of the form, so the dirty guard covers them.
    _palette:             paletteEditor.snapshot(),
    audioDeviceId:        deviceSelect.value.trim() || null,
    audioOutputDeviceId:  outputDeviceSelect.value.trim() || null,
    port:                 portInput.value,
    showCycleCountdown:   cycleCountdownToggle.checked,
    logLevel:             logLevelSelect.value,
    decodeLog: {
      enabled:            decodeLogEnabled.checked,
      path:               decodeLogPath.value.trim(),
      dialFrequencyMHz:   decodeLogDialFreq.value,
    },
    logging: {
      fileEnabled:        loggingFileEnabled.checked,
      directory:          loggingDirectory.value.trim(),
      fileLogLevel:       loggingFileLogLevel.value,
      rotationSchedule:   loggingSchedule.value,
      rotationTime:       loggingTime.value,
      rotationDayOfWeek:  loggingDay.value,
      maxFiles:           loggingMaxFiles.value,
    },
    cat: {
      enabled:            catEnabled.checked,
      rigModel:           catRigModel.value,
      serialPort:         catSerialPort.value.trim(),
      baudRate:           catBaudRate.value,
      rigctldHost:        catRigctldHost.value.trim(),
      rigctldPort:        catRigctldPort.value,
      pollIntervalSeconds: catPollInterval.value,
      launch: [catLaunchEnabled.checked, catLaunchPath.value, catLaunchModel.value,
               catLaunchRigPort.value, catLaunchBaud.value, catLaunchExtra.value,
               catMaxPower.value, txInterlockEnabled.checked, txInterlockMode.value],
    },
    // cat-tx-ptt (FR-057): include PTT Config in dirty-state comparison (FR-040).
    ptt: {
      method:            pttMethod.value,
      serialPort:        pttSerialPort.value.trim(),
      serialLine:        pttSerialLine.value,
      leadTimeMs:        pttLeadTimeMs.value,
      tailTimeMs:        pttTailTimeMs.value,
      watchdogTimeoutMs: pttWatchdogTimeoutMs.value,
    },
    tx: {
      callsign:             txCallsign.value.trim(),
      grid:                 txGrid.value.trim().toUpperCase(),
      watchdogMinutes:      txWatchdogMinutes.value,
      retryCount:           txRetryCount.value,
      role:                 generalTxRole?.value ?? 'Answerer',
      callerPartnerSelect:  generalCallerPartnerSelect?.value ?? 'First',
      qsoConfirmation:      generalQsoConfirmation?.checked ?? true,
      transmitAllowed:      txTransmitAllowed.checked,
      showHoundSwitch:      txShowHoundSwitch?.checked ?? false,
    },
    // FR-043: include frequency table in dirty-state comparison (FR-040).
    _frequencies:         snapshotFrequencies(),
    // lan-remote-access: include remote access controls in dirty-state snapshot (task 5.6).
    remoteAccess: {
      enabled:    remoteAccessEnabled.checked,
      passphrase: remoteAccessPassphrase.value,
    },
    // decoder-settings-page: include decoder controls in dirty-state snapshot.
    decoder: {
      kMinScorePass2:   decoderK.value,
      osdCorrThreshold: decoderCorr.value,
      osdNhardMax:      decoderNhard.value,
      effort:  decoderEffort.value,
      threads: (_decoderThreadsAuto ? 'auto:' : 'set:') + decoderThreads.value,
      partialPassEnabled:   decoderPartial.checked,
      partialPassAtSeconds: decoderPartialAt.value,
    },
    // decode-noise-suppression: include both suppression controls in dirty-state snapshot.
    // suppressUnknownRegion uses the tri-state _suppressUnknownRegionRaw (not the checkbox's
    // display value) so a live-effective-value display update never registers as a false dirty.
    decodeNoiseSuppression: {
      suppressUnknownRegion: _suppressUnknownRegionRaw,
      suppressSynthetic:     suppressSynthetic?.checked ?? true,
    },
    // gridtracker-udp-reporting: include the External Programs tab in dirty-state comparison.
    externalReporting: {
      enabled:                                extRepEnabled?.checked ?? false,
      targets:                                collectExtRepTargets(),
      honourInboundCommands:                  extRepHonourInbound?.checked ?? false,
      restrictExternalRepliesToDecodeFilter:  extRepRestrictReplies?.checked ?? false,
    },
    // PSK Reporter upload (#262): the dirty state covers the two controls on this page.
    pskReporter: {
      enabled:            pskReporterEnabled?.checked ?? false,
      antennaInformation: pskReporterAntenna?.value ?? '',
      locator:            pskReporterLocator?.value ?? '',
    },
    // Audio archive group (FR-040 dirty state).
    cycleAudioArchive: {
      mode:          archiveMode.value,
      directory:     archiveDirectory.value.trim(),
      maxSizeMb:     archiveMaxSizeMb.value,
      maxAgeHours:   archiveMaxAgeHours.value,
      writeManifest: archiveWriteManifest.checked,
    },
  });
}

// ── Dirty-state tracking (FR-040) ────────────────────────────────────────

function isDirty() {
  return snapshotForm() !== _cleanSnapshot;
}

function onBeforeUnload(event) {
  event.preventDefault();
  // event.returnValue must be set for legacy Chromium compatibility.
  event.returnValue = '';
}

function syncDirtyUI() {
  const dirty = isDirty();
  unsavedBadge.hidden = !dirty;

  // Guard: add/remove beforeunload only as needed to avoid stale listeners.
  if (dirty) {
    window.addEventListener('beforeunload', onBeforeUnload);
  } else {
    window.removeEventListener('beforeunload', onBeforeUnload);
  }
}

// Register form-level event delegation so every field edit is caught.
document.getElementById('settings-form').addEventListener('input',  syncDirtyUI);
document.getElementById('settings-form').addEventListener('change', syncDirtyUI);

// ── Breadcrumb navigation guard (FR-041) ─────────────────────────────────

/** The FR-041 question, shared by the back link and the embedded panel's close paths. */
const UNSAVED_CHANGES_PROMPT = 'You have unsaved changes. Leave without saving?';

/**
 * Asks the FR-041 question if the form is dirty.
 * @returns {boolean} true if the caller may leave (clean, or the operator confirmed)
 */
/**
 * The close paths ask synchronously, the colour question cannot: with unsaved colour changes the
 * answer is "no" for now, and `proceed` runs once the operator has saved or discarded them.
 */
function mayLeave(proceed) {
  if (paletteEditor.dirty()) {
    paletteEditor.leave().then(may => { if (may) proceed(); });
    return false;
  }
  return confirmLeaveIfDirty();
}

function confirmLeaveIfDirty() {
  if (!isDirty()) return true;
  const confirmed = window.confirm(UNSAVED_CHANGES_PROMPT);
  // Stand down the beforeunload guard on confirm — the operator has already agreed to discard.
  // Without this, the browser fires beforeunload as part of a navigation and produces a second,
  // redundant prompt.
  if (confirmed) window.removeEventListener('beforeunload', onBeforeUnload);
  return confirmed;
}

backLink.addEventListener('click', event => {
  if (!isEmbedded) {
    // Direct visit (FR-041).
    if (!mayLeave(() => backLink.click())) event.preventDefault();
    return;
  }
  // Embedded in the main page's panel (#212, FR-087): the link reads Close and asks the main page
  // to close the panel (which asks requestClose() below); it never navigates the iframe.
  event.preventDefault();
  requestParentClose();
});

// ── Embedded panel mode (#212, FR-087) ───────────────────────────────────

/** `postMessage` type that asks the main page to close the Settings panel. */
const SETTINGS_CLOSE_MESSAGE = 'owsfz.settings.close';

function requestParentClose() {
  window.parent.postMessage({ type: SETTINGS_CLOSE_MESSAGE }, location.origin);
}

if (isEmbedded) {
  document.documentElement.classList.add('settings-embedded');
  backLink.textContent = 'Close';

  // The main page's close function calls this synchronously: it runs the FR-041 prompt when the
  // form is dirty and returns whether the panel may close. (Same-origin direct call; a postMessage
  // reply protocol would add nothing but a round trip.)
  /** @type {any} */ (window).owsfzSettings = { requestClose: () => mayLeave(requestParentClose) };

  // Escape with focus inside the iframe: the key never reaches the main page's document.
  document.addEventListener('keydown', event => {
    if (event.key !== 'Escape') return;
    if (document.getElementById('palette-unsaved').open) return;   // Escape cancels that question
    event.preventDefault();
    requestParentClose();
  });
}

// ── Frequencies tab (FR-043) ─────────────────────────────────────────────

/**
 * Read the current frequency table rows as an array of entry objects.
 * @returns {Array<{protocol: string, frequencyMHz: number, description: string}>}
 */
function collectFrequencies() {
  const rows = /** @type {NodeListOf<HTMLTableRowElement>} */ (
    freqTbody.querySelectorAll('tr[data-freq-row]')
  );
  return Array.from(rows).map(row => ({
    protocol:     /** @type {HTMLInputElement} */ (row.querySelector('.freq-protocol')).value.trim() || 'FT8',
    frequencyMHz: parseFloat(/** @type {HTMLInputElement} */ (row.querySelector('.freq-mhz')).value) || 0,
    description:  /** @type {HTMLInputElement} */ (row.querySelector('.freq-desc')).value.trim(),
  }));
}

/**
 * Serialise the frequency table contents for the dirty-state snapshot.
 * @returns {string}
 */
function snapshotFrequencies() {
  return JSON.stringify(collectFrequencies());
}

/**
 * Build and append a single frequency table row.
 * @param {string}  protocol
 * @param {number}  frequencyMHz
 * @param {string}  description
 */
function appendFreqRow(protocol, frequencyMHz, description) {
  const tr = document.createElement('tr');
  tr.setAttribute('data-freq-row', '');

  // SEC-003: Build the row via DOM APIs so no server-derived value is ever
  // assigned to innerHTML. A crafted description such as
  // <img src=x onerror=alert(1)> would execute if assigned via innerHTML.

  /** @param {string} type @param {string} cls @param {string} val */
  function makeInputCell(type, cls, val) {
    const td  = tr.insertCell();
    const inp = document.createElement('input');
    inp.type      = type;
    inp.className = cls;
    inp.value     = val;
    if (type === 'number') {
      inp.step = '0.001';
      inp.min  = '0';
    }
    td.appendChild(inp);
    return inp;
  }

  makeInputCell('text',   'freq-protocol', protocol);
  makeInputCell('number', 'freq-mhz',      frequencyMHz.toFixed(3));
  makeInputCell('text',   'freq-desc',     description);

  const tdDel = tr.insertCell();
  const btn   = document.createElement('button');
  btn.type        = 'button';
  btn.className   = 'freq-delete-btn';
  btn.setAttribute('aria-label', 'Delete row');
  btn.textContent = '✕';
  btn.addEventListener('click', () => {
    tr.remove();
    syncDirtyUI();  // FR-040: deleting a row marks the form dirty
  });
  tdDel.appendChild(btn);

  freqTbody.appendChild(tr);
}

/** Simple HTML attribute escape. */
function escAttr(s) {
  return s.replace(/&/g, '&amp;').replace(/"/g, '&quot;');
}

/**
 * Render the full frequency table from an array of entries.
 * Clears any existing rows (including the placeholder).
 * @param {Array<{protocol: string, frequencyMHz: number, description: string}>} entries
 */
function renderFreqTable(entries) {
  freqTbody.innerHTML = '';

  if (entries.length === 0) {
    const tr = document.createElement('tr');
    tr.innerHTML = '<td colspan="4" class="freq-placeholder"><em>No frequencies configured — click Add to begin</em></td>';
    freqTbody.appendChild(tr);
    return;
  }

  for (const e of entries) {
    appendFreqRow(e.protocol, e.frequencyMHz, e.description ?? '');
  }
}

addFreqBtn.addEventListener('click', () => {
  // Remove the placeholder row if present.
  const placeholder = freqTbody.querySelector('.freq-placeholder');
  if (placeholder) placeholder.closest('tr').remove();

  appendFreqRow('FT8', 0.000, '');
  syncDirtyUI();  // FR-040: adding a row marks the form dirty
});

// ── External Programs tab (gridtracker-udp-reporting) ───────────────────

/**
 * Read the current external-reporting target table rows as an array of target objects.
 * @returns {Array<{name: string, host: string, port: number, enabled: boolean}>}
 */
function collectExtRepTargets() {
  if (!extRepTbody) return [];
  const rows = /** @type {NodeListOf<HTMLTableRowElement>} */ (
    extRepTbody.querySelectorAll('tr[data-ext-rep-row]')
  );
  return Array.from(rows).map(row => ({
    name:    /** @type {HTMLInputElement} */ (row.querySelector('.ext-rep-name')).value.trim(),
    host:    /** @type {HTMLInputElement} */ (row.querySelector('.ext-rep-host')).value.trim() || '127.0.0.1',
    port:    parseInt(/** @type {HTMLInputElement} */ (row.querySelector('.ext-rep-port')).value, 10) || 0,
    enabled: /** @type {HTMLInputElement} */ (row.querySelector('.ext-rep-target-enabled')).checked,
  }));
}

/**
 * Build and append a single external-reporting target table row.
 * @param {string}  name
 * @param {string}  host
 * @param {number}  port
 * @param {boolean} enabled
 */
function appendExtRepRow(name, host, port, enabled) {
  const tr = document.createElement('tr');
  tr.setAttribute('data-ext-rep-row', '');

  // SEC-003: build the row via DOM APIs so no server-derived value is ever assigned to innerHTML.

  /** @param {string} type @param {string} cls @param {string} val */
  function makeInputCell(type, cls, val) {
    const td  = tr.insertCell();
    const inp = document.createElement('input');
    inp.type      = type;
    inp.className = cls;
    inp.value     = val;
    if (type === 'number') {
      inp.step = '1';
      inp.min  = '1';
      inp.max  = '65535';
    }
    td.appendChild(inp);
    return inp;
  }

  makeInputCell('text',   'ext-rep-name', name);
  makeInputCell('text',   'ext-rep-host', host);
  makeInputCell('number', 'ext-rep-port', String(port));

  const tdEnabled = tr.insertCell();
  const enabledCb = document.createElement('input');
  enabledCb.type      = 'checkbox';
  enabledCb.className = 'ext-rep-target-enabled';
  enabledCb.checked   = enabled;
  tdEnabled.appendChild(enabledCb);

  const tdDel = tr.insertCell();
  const btn   = document.createElement('button');
  btn.type        = 'button';
  btn.className   = 'freq-delete-btn';
  btn.setAttribute('aria-label', 'Delete row');
  btn.textContent = '✕';
  btn.addEventListener('click', () => {
    tr.remove();
    syncDirtyUI();  // FR-040: deleting a row marks the form dirty
  });
  tdDel.appendChild(btn);

  extRepTbody.appendChild(tr);
}

/**
 * Render the full external-reporting target table from an array of entries.
 * Clears any existing rows (including the placeholder).
 * @param {Array<{name: string, host: string, port: number, enabled: boolean}>} entries
 */
function renderExtRepTable(entries) {
  if (!extRepTbody) return;
  extRepTbody.innerHTML = '';

  if (entries.length === 0) {
    const tr = document.createElement('tr');
    tr.innerHTML = '<td colspan="5" class="freq-placeholder"><em>No targets configured — click Add target to begin</em></td>';
    extRepTbody.appendChild(tr);
    return;
  }

  for (const t of entries) {
    appendExtRepRow(t.name ?? '', t.host ?? '127.0.0.1', t.port ?? 2237, t.enabled ?? true);
  }
}

if (addExtRepTargetBtn) {
  addExtRepTargetBtn.addEventListener('click', () => {
    // Remove the placeholder row if present.
    const placeholder = extRepTbody.querySelector('.freq-placeholder');
    if (placeholder) placeholder.closest('tr').remove();

    appendExtRepRow('', '127.0.0.1', 2237, true);
    syncDirtyUI();  // FR-040: adding a row marks the form dirty
  });
}

// ── Load config and devices ───────────────────────────────────────────────

document.addEventListener('DOMContentLoaded', async () => {
  try {
    const [config, devices, outputDevices, status, frequencies] = await Promise.all([
      getConfig(), getDevices(), getOutputDevices(), getStatus(), getFrequencies(),
    ]);

    // Populate device selector.
    deviceSelect.innerHTML = '';
    const noneOpt = document.createElement('option');
    noneOpt.value       = '';
    noneOpt.textContent = '(none)';
    deviceSelect.appendChild(noneOpt);

    if (devices.length === 0) {
      // D-LINUX-001: the daemon has no audio device enumeration on Linux.
      // Add a real selectable option so the dropdown is not visually broken
      // and Save naturally sends the correct device ID without any opaque
      // field carry-forward logic being needed.
      const sysOpt = document.createElement('option');
      sysOpt.value       = 'pulse';
      sysOpt.textContent = 'System default (PulseAudio)';
      deviceSelect.appendChild(sysOpt);
    } else {
      for (const dev of devices) {
        const opt = document.createElement('option');
        opt.value       = dev.id;
        opt.textContent = dev.name;
        deviceSelect.appendChild(opt);
      }
    }

    // Pre-select the configured device (p7: use audioDeviceId, not audioDeviceName).
    // On Linux (empty device list) fall back to 'pulse' so the synthetic
    // "System default (PulseAudio)" option is always pre-selected.
    _unlistedCapture = addUnlistedOption(deviceSelect, config.audioDeviceId, config.audioDeviceFriendlyName);
    deviceSelect.value = config.audioDeviceId || (devices.length === 0 ? 'pulse' : '');

    // D-LINUX-001: audioOpaqueFields is retained as a safety net for any edge
    // case where deviceSelect.value ends up empty despite the synthetic option
    // (e.g. a future platform with empty enumeration but a non-pulse device ID).
    audioOpaqueFields = (devices.length === 0)
        ? {
            audioDeviceId:           config.audioDeviceId || 'pulse',
            audioDeviceFriendlyName: config.audioDeviceFriendlyName ?? null,
          }
        : {};

    // Populate output device selector.
    outputDeviceSelect.innerHTML = '';
    const noOutputOpt = document.createElement('option');
    noOutputOpt.value       = '';
    noOutputOpt.textContent = '— No device —';
    outputDeviceSelect.appendChild(noOutputOpt);

    for (const dev of outputDevices) {
      const opt = document.createElement('option');
      opt.value       = dev.id;
      opt.textContent = dev.name;
      outputDeviceSelect.appendChild(opt);
    }

    // Pre-select the configured output device; one that is not listed is kept (FR-138).
    _unlistedOutput = addUnlistedOption(
      outputDeviceSelect, config.audioOutputDeviceId, config.audioOutputFriendlyName);
    outputDeviceSelect.value = config.audioOutputDeviceId ?? '';

    // Pre-fill port.
    portInput.value = String(config.port);

    // Pre-check cycle countdown.
    cycleCountdownToggle.checked = config.showCycleCountdown ?? false;

    // Pre-select console log level.
    logLevelSelect.value = config.logLevel ?? 'Information';

    // Pre-fill decode log controls (p9).
    const dl = config.decodeLog ?? {};
    decodeLogEnabled.checked  = dl.enabled          ?? false;
    decodeLogPath.value       = dl.path             ?? 'ALL.TXT';
    decodeLogDialFreq.value   = String(dl.dialFrequencyMHz ?? 0.0);
    updateDecodeLogVisibility();

    // Pre-fill logging controls (p6).
    const lg = config.logging ?? {};
    loggingFileEnabled.checked  = lg.fileEnabled       ?? false;
    loggingDirectory.value      = lg.directory         ?? 'logs';
    // Normalise legacy Serilog names (Verbose → Trace, Fatal → Critical) that may
    // appear in config files written before the UI adopted MEL terminology.
    loggingFileLogLevel.value   = normaliseMelLevel(lg.fileLogLevel);
    loggingSchedule.value       = lg.rotationSchedule  ?? 'daily';
    loggingTime.value           = lg.rotationTime      ?? '00:00';
    loggingDay.value            = lg.rotationDayOfWeek ?? 'Monday';
    loggingMaxFiles.value       = String(lg.maxFiles   ?? 7);

    updateLoggingVisibility();

    // Pre-fill audio archive controls. Defaults mirror CycleAudioArchiveConfig.
    const arch = config.cycleAudioArchive ?? {};
    archiveMode.value            = arch.mode          ?? 'off';
    archiveDirectory.value       = arch.directory     ?? '';
    archiveMaxSizeMb.value       = String(arch.maxSizeMb   ?? 2048);
    archiveMaxAgeHours.value     = String(arch.maxAgeHours ?? 168);
    archiveWriteManifest.checked = arch.writeManifest ?? true;

    // Pre-fill CAT controls (p16).
    const cat = config.cat ?? {};
    catEnabled.checked      = cat.enabled          ?? false;
    catRigModel.value       = cat.rigModel         ?? 'SerialCat';
    catBaudRate.value       = String(cat.baudRate   ?? 9600);
    catRigctldHost.value    = cat.rigctldHost       ?? '127.0.0.1';
    catRigctldPort.value    = String(cat.rigctldPort ?? 4532);
    catPollInterval.value   = String(cat.pollIntervalSeconds ?? 1);
    const launch = cat.rigctldLaunch ?? {};
    catLaunchEnabled.checked = launch.enabled        ?? false;
    catLaunchPath.value      = launch.executablePath ?? '';
    catLaunchModel.value     = String(launch.modelNumber ?? 0);
    catLaunchRigPort.value   = launch.rigPort        ?? '';
    catLaunchBaud.value      = String(launch.baudRate ?? 0);
    catLaunchExtra.value     = (launch.extraArguments ?? []).join('\n');
    catMaxPower.value        = cat.maxRfPowerWatts == null ? '' : String(cat.maxRfPowerWatts);
    const interlock = (config.tx ?? {}).rigInterlock ?? {};
    txInterlockEnabled.checked = interlock.enabled      ?? false;
    txInterlockMode.value      = interlock.requiredMode ?? '';
    showLaunchState(status);
    updateCatVisibility();

    // Pre-populate the serial port select with the configured value so the Save
    // handler can read it before loadSerialPorts() completes.
    const configuredPort = cat.serialPort ?? '';
    catSerialPort.innerHTML = '';
    const initialOpt = document.createElement('option');
    initialOpt.value       = configuredPort;
    initialOpt.textContent = configuredPort || 'Loading ports…';
    catSerialPort.appendChild(initialOpt);
    catSerialPort.value = configuredPort;

    // Show live CAT status from the daemon status endpoint.
    updateCatStatusBadge(status?.catConnectionStatus ?? null, status?.catReason);

    // Native shim version, read-only (daemon-status-visibility).
    if (shimVersionValue) {
      shimVersionValue.textContent = status?.shimVersion != null
        ? String(status.shimVersion)
        : '—';
    }

    // FR-039: carry forward server-managed fields that the UI does not edit.
    catOpaqueFields = {
      lastPolledFrequencyMHz: cat.lastPolledFrequencyMHz ?? null,
    };

    // FR-037: update dial frequency lock state based on loaded CAT enabled flag.
    updateDialFreqLock();

    // FR-038: populate the serial port list if SerialCat is the active transport.
    // Awaited here (§8.1) so the baseline snapshot is captured after the select
    // is populated, preventing a spurious dirty state from the programmatic DOM
    // update that loadSerialPorts() performs.
    if (catRigModel.value === 'SerialCat') {
      await loadSerialPorts();
    }

    // Pre-fill PTT Config controls (cat-tx-ptt, FR-057).
    const ptt = config.ptt ?? {};
    pttMethod.value            = ptt.method            ?? 'AudioVox';
    pttSerialLine.value        = ptt.serialLine         ?? 'Rts';
    pttLeadTimeMs.value        = String(ptt.leadTimeMs        ?? 50);
    pttTailTimeMs.value        = String(ptt.tailTimeMs        ?? 50);
    pttWatchdogTimeoutMs.value = String(ptt.watchdogTimeoutMs ?? 20000);
    updatePttVisibility();

    // Pre-populate the PTT serial port select with the configured value so Save can read
    // it before loadPttSerialPorts() completes (mirrors the CAT serial port pattern above).
    const configuredPttPort = ptt.serialPort ?? '';
    pttSerialPort.innerHTML = '';
    const initialPttOpt = document.createElement('option');
    initialPttOpt.value       = configuredPttPort;
    initialPttOpt.textContent = configuredPttPort || 'Loading ports…';
    pttSerialPort.appendChild(initialPttOpt);
    pttSerialPort.value = configuredPttPort;

    if (pttMethod.value === 'SerialRtsDtr') {
      await loadPttSerialPorts();
    }

    // FR-137: the baseline the save compares with, taken with the port list in place.
    _loadedPtt = collectPtt();

    // The Test button reflects the RUNNING method, not the form's current selection —
    // see _livePttMethodIsAudioVox's own doc comment.
    _pttRunning = status?.pttMethodRunning ?? null;
    _savedPttMethod = ptt.method ?? 'AudioVox';
    _livePttMethodIsAudioVox = pttNeverKeys(_pttRunning ?? _savedPttMethod);
    showRunningPtt(_savedPttMethod);
    updatePttTestAvailability();
    resetPttTestBadge();

    // TX auto-answer (ft8-qso-answerer-v1).
    const tx = config.tx ?? {};
    _loadedTransmitAllowed    = tx.transmitAllowed ?? true;
    txTransmitAllowed.checked = _loadedTransmitAllowed;
    _loadedShowHoundSwitch    = tx.showHoundSwitch ?? false;
    if (txShowHoundSwitch) txShowHoundSwitch.checked = _loadedShowHoundSwitch;
    txCallsign.value          = tx.callsign        ?? 'Q1OFZ';
    txGrid.value              = tx.grid            ?? 'JO33';
    // A-02: pre-populate numeric TX fields so Save does not submit browser default (0).
    txWatchdogMinutes.value   = String(tx.watchdogMinutes ?? 4);
    txRetryCount.value        = String(tx.retryCount      ?? 3);

    // qso-caller: pre-fill TX mode and partner selection (task 8.3).
    const loadedRole = tx.role ?? 'Answerer';
    _loadedTxRole = loadedRole;
    if (generalTxRole) generalTxRole.value = loadedRole;
    if (generalCallerPartnerSelect)
      generalCallerPartnerSelect.value = tx.callerPartnerSelect ?? 'First';
    updateCallerPartnerSelectVisibility();

    // qso-log-dialog: pre-fill QSO confirmation toggle (task 8.3).
    if (generalQsoConfirmation)
      generalQsoConfirmation.checked = tx.qsoConfirmation ?? true;

    // FR-043: populate the frequencies table.
    renderFreqTable(Array.isArray(frequencies) ? frequencies : []);

    // Pre-fill remote access controls (task 5.2).
    const ra = config.remoteAccess ?? {};
    remoteAccessEnabled.checked    = ra.enabled    ?? false;
    remoteAccessPassphrase.value   = ra.passphrase ?? '';
    _loadedRemoteAccess            = currentRemoteAccess();
    _remoteAccessRestartDue        = status?.remoteAccessRestartDue ?? false;
    updateRemoteAccessVisibility();

    // Pre-fill decoder settings (decoder-settings-page).
    const dec = config.decoder ?? {};
    decoderK.value     = String(dec.kMinScorePass2   ?? 10);
    decoderCorr.value  = String(dec.osdCorrThreshold ?? 0.10);
    decoderNhard.value = String(dec.osdNhardMax      ?? 24);
    decoderPartial.checked = dec.partialPassEnabled   ?? true;
    decoderPartialAt.value = String(dec.partialPassAtSeconds ?? 13);
    // Effort / threads: an absent key shows the code default; an unknown stored word shows the default too and is not rewritten until the operator changes it.
    _decoderEffortLoadedRaw = typeof dec.effort === 'string' ? dec.effort : null;
    _decoderEffortShown = decoderEffortShown(_decoderEffortLoadedRaw);
    decoderEffort.value = _decoderEffortShown;
    _hostProcessorCount = status?.processorCount ?? null;
    const threadsLoaded = decoderThreadsLoaded(dec.threads, _hostProcessorCount);
    _decoderThreadsAuto = threadsLoaded.auto;
    decoderThreads.value = String(threadsLoaded.value);
    syncDecoderThreadsAutoHint();
    if (decoderThreadsHost) {
      decoderThreadsHost.textContent = Number.isInteger(status?.processorCount) && status.processorCount > 0
        ? `This PC has ${status.processorCount} logical processors.`
        : 'This PC\u2019s processor count is not known.';
    }

    // Pre-fill decode-noise-suppression controls (task 4.2). suppressSynthetic is a plain
    // persisted boolean (task 4.3 — no live-recompute step). suppressUnknownRegion's checkbox
    // display is handled by renderRegionDataStatus (called separately, below) once the
    // region-data status fetch resolves; here we only seed the tri-state value to send back on
    // Save if the operator never touches the control this session.
    const noise = config.decodeNoiseSuppression ?? {};
    if (suppressSynthetic) suppressSynthetic.checked = noise.suppressSynthetic ?? true;
    _suppressUnknownRegionRaw = noise.suppressUnknownRegion ?? null;

    // Pre-fill External Programs tab controls (gridtracker-udp-reporting).
    const extRep = config.externalReporting ?? {};
    if (extRepEnabled) extRepEnabled.checked = extRep.enabled ?? false;
    if (extRepHonourInbound) extRepHonourInbound.checked = extRep.honourInboundCommands ?? false;
    if (extRepRestrictReplies) extRepRestrictReplies.checked = extRep.restrictExternalRepliesToDecodeFilter ?? false;
    updateExtRepRestrictRepliesVisibility();
    renderExtRepTable(Array.isArray(extRep.targets) ? extRep.targets : []);

    // Pre-fill the PSK Reporter upload controls (psk-reporter-upload, #262). An absent block is the inert default.
    const pskRep = config.pskReporter ?? {};
    if (pskReporterEnabled) pskReporterEnabled.checked = pskRep.enabled ?? false;
    if (pskReporterAntenna) pskReporterAntenna.value = pskRep.antennaInformation ?? '';
    if (pskReporterLocator) pskReporterLocator.value = pskRep.locator ?? '';

    // Capture the clean baseline after all fields are fully populated (FR-040).
    _cleanSnapshot = snapshotForm();
    paletteEditor.load();

  } catch (err) {
    showFeedback(`Failed to load settings: ${err.message}`, 'error');
  }
});

// ── CAT visibility helpers (p16) ─────────────────────────────────────────

function updateCatVisibility() {
  const model = catRigModel.value;
  catSerialFields.style.display  = (model === 'SerialCat') ? '' : 'none';
  catRigctldFields.style.display = (model === 'RigCtld')   ? '' : 'none';
}

/** The ptt section as the form holds it now (FR-137: load baseline and save use the same reading). */
function collectPtt() {
  return {
    method:            pttMethod.value,
    serialPort:        pttSerialPort.value.trim() || 'COM7',
    serialLine:        pttSerialLine.value,
    leadTimeMs:        parseInt(pttLeadTimeMs.value, 10)        || 50,
    tailTimeMs:        parseInt(pttTailTimeMs.value, 10)        || 50,
    watchdogTimeoutMs: parseInt(pttWatchdogTimeoutMs.value, 10) || 20000,
  };
}

/** "Running now" and, when the saved method differs, "restart to use it" (FR-137). */
function showRunningPtt(savedMethod) {
  pttRunningLine.hidden = !_pttRunning;
  pttRunningLine.textContent = !_pttRunning ? ''
    : _pttRunning === 'None' ? 'Running now: none (no transmitting on this system)'
    : `Running now: ${_pttRunning}`;
  const differs = !!_pttRunning && _pttRunning !== 'None' && _pttRunning !== savedMethod;
  pttRestartNotice.hidden = !differs;
  pttRestartText.textContent = differs ? `Restart the daemon to use ${savedMethod}.` : '';
}

// ── PTT Config visibility + Test button (cat-tx-ptt, task 17.6, FR-057) ──────

/**
 * True when the RUNNING PTT method (status.pttMethodRunning, FR-137) never asserts PTT — distinct
 * from pttMethod.value, which reflects the operator's current, possibly-unsaved selection. The
 * method is read once at DI-registration time, so a saved change must not make Test appear
 * available for a controller that is not running yet.
 */
let _livePttMethodIsAudioVox = true;

/** Shows/hides the SerialRtsDtr-only and AudioVox-hidden field groups based on the
 * operator's currently-selected (not necessarily saved) ptt-method value. */
function updatePttVisibility() {
  const method = pttMethod.value;
  pttSerialFields.style.display = (method === 'SerialRtsDtr') ? '' : 'none';
  pttTimingFields.style.display = (method === 'AudioVox')     ? 'none' : '';
}

/** True for a method under which the daemon never asserts PTT. */
function pttNeverKeys(method) {
  return method === 'AudioVox' || method === 'None';
}

/** Disables the Test button (with an explanatory tooltip) while the running method never keys. */
function updatePttTestAvailability() {
  pttTestBtn.disabled = _livePttMethodIsAudioVox;
  pttTestBtn.title    = _livePttMethodIsAudioVox
    ? 'The running PTT method is AudioVox — nothing to test. Select CatCommand or ' +
      'SerialRtsDtr, Save, and restart the application to enable Test.'
    : '';
}

/** Resets the result badge to its idle/untested state (called on page load). */
function resetPttTestBadge() {
  pttTestBadge.textContent = 'Not tested';
  pttTestBadge.className   = 'ptt-test-badge ptt-test-idle';
}

/** The state of the rigctld child the daemon starts, and the hint when it could not. */
function showLaunchState(status) {
  catLaunchState.textContent = status?.rigctldLaunchState
    ? `${status.rigctldLaunchState} (restarts: ${status.rigctldRestartCount ?? 0})`
    : '\u2014';
  const launchHint = document.getElementById('cat-launch-path-hint');
  if (launchHint) launchHint.textContent = status?.rigctldLaunchState === 'Invalid'
    ? 'Launch not started: check the path, the model number and the CAT settings (see the log).' : '';
}

/**
 * Redraws everything on the radio tab that comes from the daemon status (FR-136, FR-137). Called
 * while the page is open; `null` means the daemon does not answer.
 */
function applyRadioStatus(status) {
  if (_savedPttMethod === null) return;   // the page has not loaded yet

  updateCatStatusBadge(status ? status.catConnectionStatus : 'Unknown', status?.catReason);
  if (!status) return;

  showLaunchState(status);
  _remoteAccessRestartDue = status.remoteAccessRestartDue ?? false;
  updateRemoteAccessWarning();
  _pttRunning = status.pttMethodRunning ?? null;
  _livePttMethodIsAudioVox = pttNeverKeys(_pttRunning ?? _savedPttMethod);
  showRunningPtt(_savedPttMethod);
  if (!_pttTestRunning) updatePttTestAvailability();
}

startStatusPoll({ getStatus, onStatus: applyRadioStatus, page: window });

/**
 * Update the read-only CAT status badge and retry button visibility.
 * @param {string|null} status  'Connected', 'Connecting', 'Error', 'Disabled', or null
 */
function updateCatStatusBadge(status, reason) {
  const reasonEl = document.getElementById('cat-reason');
  if (reasonEl) {
    // Only on a change: the element is an alert and this runs on every poll.
    if (reasonEl.textContent !== (reason ?? '')) reasonEl.textContent = reason ?? '';
    reasonEl.hidden = !reason;
  }

  const s = (status ?? 'Disabled').toLowerCase();
  catStatusValue.textContent = status ?? 'Disabled';
  catStatusValue.className   = `cat-status-badge cat-${s}`;

  // Retry button is only useful when polling has been suspended after a failure.
  // The backend sets status to 'Error' exactly in that state.
  catRetryBtn.hidden = (status !== 'Error');
}

// ── CAT retry (FR-034) ───────────────────────────────────────────────────

catRetryBtn.addEventListener('click', async () => {
  catRetryBtn.disabled    = true;
  catRetryBtn.textContent = '↻ Retrying…';
  clearFeedback();

  try {
    await postCatRetry();

    // Give the backend time to complete the settle delay and first poll:
    // suspend-loop tick (≤200 ms) + settle delay (150 ms) + serial I/O (≤500 ms).
    await new Promise(r => setTimeout(r, 1500));

    // Re-fetch live status and refresh the badge.
    const status       = await getStatus();
    const newCatStatus = status?.catConnectionStatus ?? null;
    updateCatStatusBadge(newCatStatus, status?.catReason);

    if (newCatStatus === 'Connected') {
      showFeedback('CAT connected ✓', 'success');
    } else {
      showFeedback(status?.catReason ?? 'CAT still unavailable.', 'error');
    }
  } catch (err) {
    showFeedback(`Retry failed — ${err.message}`, 'error');
    catRetryBtn.hidden = false;   // restore button so the operator can try again
  } finally {
    catRetryBtn.textContent = '↺ Retry';
    catRetryBtn.disabled    = false;
  }
});

// ── PTT test (cat-tx-ptt, task 17.6, FR-057) ─────────────────────────────

pttTestBtn.addEventListener('click', async () => {
  _pttTestRunning          = true;
  pttTestBtn.disabled      = true;
  pttTestBadge.textContent = 'Testing…';
  pttTestBadge.className   = 'ptt-test-badge ptt-test-idle';

  try {
    const result = await postPttTest();
    if (result?.result === 'pass') {
      pttTestBadge.textContent = 'Pass';
      pttTestBadge.className   = 'ptt-test-badge ptt-test-pass';
    } else if (result?.result === 'refused') {
      // FR-136: a refusal in words; "not connected" also says why.
      const catReason = result.reason === 'cat-not-connected' ? (await getStatus())?.catReason : null;
      pttTestBadge.textContent = pttRefusalSentence(result.reason, catReason) ?? `Refused: ${result.reason}`;
      pttTestBadge.className   = 'ptt-test-badge ptt-test-error';
    } else {
      pttTestBadge.textContent = result?.message ? `Error — ${result.message}` : 'Error';
      pttTestBadge.className   = 'ptt-test-badge ptt-test-error';
    }
  } catch (err) {
    pttTestBadge.textContent = `Error — ${err.message}`;
    pttTestBadge.className   = 'ptt-test-badge ptt-test-error';
  } finally {
    // Restore to the live-method-derived state rather than unconditionally re-enabling —
    // the live method hasn't changed just because a test ran.
    _pttTestRunning = false;
    updatePttTestAvailability();
  }
});

// ── Restart Daemon (remote-daemon-restart) ────────────────────────────────

/**
 * Switches to the Advanced tab and scrolls the Restart Daemon action into view — used by the
 * restart-required notices next to ptt.method and the Remote Access bind controls, which link
 * to this single action rather than each growing their own restart control.
 * @param {Event} event
 */
function goToRestartDaemonAction(event) {
  event.preventDefault();
  activateTab('tab-advanced');
  restartDaemonBtn.scrollIntoView({ behavior: 'smooth', block: 'center' });
  restartDaemonBtn.focus();
}

pttRestartNoticeLink.addEventListener('click', goToRestartDaemonAction);
remoteAccessRestartLink.addEventListener('click', goToRestartDaemonAction);

/**
 * Redraws what a restart changes (FR-137): the running PTT method, the restart notice, the Test
 * button and badge, and the CAT badge and reason. Unsaved edits in the form are left alone.
 *
 * @param {any} status the new instance's first status
 */
async function showRestartedDaemon(status) {
  const config      = await getConfig();
  const savedMethod = config.ptt?.method ?? 'AudioVox';

  _savedPttMethod          = savedMethod;
  _pttRunning              = status.pttMethodRunning ?? null;
  _livePttMethodIsAudioVox = pttNeverKeys(_pttRunning ?? savedMethod);
  showRunningPtt(savedMethod);
  updatePttTestAvailability();
  resetPttTestBadge();

  await followCatUntilSettled({
    status,
    catEnabled: config.cat?.enabled ?? false,
    getStatus,
    delay,
    onStatus: s => updateCatStatusBadge(s?.catConnectionStatus ?? null, s?.catReason),
  });
}

/** @param {number} ms */
function delay(ms) {
  return new Promise(resolve => setTimeout(resolve, ms));
}

restartDaemonBtn.addEventListener('click', async () => {
  const confirmed = window.confirm(
    'Restart the daemon now?\n\n' +
    'This will briefly disconnect this browser and any other connected operators on the ' +
    'local network. The page will reconnect automatically once the new instance is ready.'
  );
  if (!confirmed) return;

  restartDaemonBtn.disabled         = true;
  restartDaemonStatus.style.display = 'none';
  restartDaemonStatus.textContent   = '';

  try {
    // Read first: only an answer with another instance id comes from the restarted daemon.
    const previousInstanceId = (await getStatus())?.instanceId;
    const result = await postSystemRestart();

    if (result.status === 'refused') {
      // No reconnecting state — no restart is in progress.
      restartDaemonStatus.textContent   = result.message || 'Restart was refused.';
      restartDaemonStatus.style.display = '';
      return;
    }

    restartDaemonStatus.textContent   = '⏳ Restarting — reconnecting…';
    restartDaemonStatus.style.display = '';

    const status = await waitForNewInstance({ getStatus, previousInstanceId, delay });

    restartDaemonStatus.style.display = 'none';
    restartDaemonStatus.textContent   = '';
    await showRestartedDaemon(status);
  } catch (err) {
    restartDaemonStatus.textContent   = `Restart request failed — ${err.message}`;
    restartDaemonStatus.style.display = '';
  } finally {
    restartDaemonBtn.disabled = false;
  }
});

// ── Remote access visibility (lan-remote-access) ─────────────────────────

/**
 * Show or hide the passphrase input, restart warning, and legal disclaimer
 * based on the current state of the enable toggle (task 5.3).
 */
function updateRemoteAccessVisibility() {
  const enabled = remoteAccessEnabled.checked;
  remoteAccessPassphraseGroup.style.display = enabled ? '' : 'none';
  remoteAccessDisclaimer.style.display      = enabled ? '' : 'none';
  updateRemoteAccessWarning();
}

/** What the page loaded, or last saved, for the remote-access section. */
let _loadedRemoteAccess = null;
/** status.remoteAccessRestartDue: the saved values differ from the ones the daemon started with. */
let _remoteAccessRestartDue = false;

function currentRemoteAccess() {
  return { enabled: remoteAccessEnabled.checked, passphrase: remoteAccessPassphrase.value.trim() };
}

/** FR-141: the restart warning only when a restart is due, or the form holds a change. */
function updateRemoteAccessWarning() {
  const needed = remoteAccessWarningNeeded(_remoteAccessRestartDue, _loadedRemoteAccess, currentRemoteAccess());
  remoteAccessRestartWarning.style.display = needed ? '' : 'none';
}

remoteAccessPassphrase.addEventListener('input', updateRemoteAccessWarning);

remoteAccessEnabled.addEventListener('change', updateRemoteAccessVisibility);

// ── Advanced Decoder Settings (decoder-settings-page) ────────────────────

/** Reset decoder inputs to the D-009 calibrated defaults. */
decoderReset.addEventListener('click', () => {
  decoderK.value     = '10';
  decoderCorr.value  = '0.10';
  decoderNhard.value = '24';
  decoderPartial.checked = true;
  decoderPartialAt.value = '13';
  decoderEffort.value  = 'normal';
  _decoderThreadsAuto = true;   // back to automatic, not to a number
  decoderThreads.value = String(decoderThreadsLoaded(0, _hostProcessorCount).value);
  syncDecoderThreadsAutoHint();
  syncDirtyUI();
});

// Typing or stepping the thread field is an explicit choice, even when the number equals the automatic one.
decoderThreads.addEventListener('input', () => {
  _decoderThreadsAuto = false;
  syncDecoderThreadsAutoHint();
});

// Passphrase show/hide toggle (task 5.4).
remoteAccessPassToggle.addEventListener('click', () => {
  const isPassword = remoteAccessPassphrase.type === 'password';
  remoteAccessPassphrase.type = isPassword ? 'text' : 'password';
});

// ── Caller partner-select visibility (qso-caller task 8.4) ───────────────

/**
 * Show the Partner Selection fieldset only when TX Mode is Caller.
 * Runs on page load and whenever the TX Mode select changes.
 */
function updateCallerPartnerSelectVisibility() {
  if (callerPartnerSelectGroup) {
    callerPartnerSelectGroup.hidden = generalTxRole?.value !== 'Caller';
  }
}

if (generalTxRole) {
  generalTxRole.addEventListener('change', updateCallerPartnerSelectVisibility);
}

// ── Visibility helpers (p9) ──────────────────────────────────────────────

function updateDecodeLogVisibility() {
  const enabled = decodeLogEnabled.checked;
  decodeLogDependent.querySelectorAll('input').forEach(el => {
    /** @type {HTMLInputElement} */ (el).disabled = !enabled;
  });
}

decodeLogEnabled.addEventListener('change', updateDecodeLogVisibility);

// ── Visibility helpers (p6) ───────────────────────────────────────────────

function updateLoggingVisibility() {
  const enabled  = loggingFileEnabled.checked;
  const schedule = loggingSchedule.value;

  // Grey out all dependent controls when file logging is disabled.
  loggingDependent.querySelectorAll('input, select').forEach(el => {
    /** @type {HTMLInputElement|HTMLSelectElement} */ (el).disabled = !enabled;
  });
  loggingFileLogLevel.disabled     = !enabled;
  loggingSchedule.disabled         = !enabled;
  loggingTime.disabled             = !enabled;
  loggingDay.disabled              = !enabled;
  loggingMaxFiles.disabled         = !enabled;

  // Show/hide time and day based on schedule.
  loggingTimeGroup.style.display = (enabled && (schedule === 'daily' || schedule === 'weekly'))
      ? '' : 'none';
  loggingDayGroup.style.display  = (enabled && schedule === 'weekly')
      ? '' : 'none';
}

loggingFileEnabled.addEventListener('change', updateLoggingVisibility);
loggingSchedule.addEventListener('change',    updateLoggingVisibility);

// ── Visibility helper: External Programs "restrict external Reply" checkbox ───────────────
// fix-external-reporting-clear-and-reply-filter, task 5.3 (optional): the restrict-to-filter
// checkbox has no effect unless "Honour inbound commands" is also checked — grey it out in that
// state to avoid a confusing "why doesn't this do anything" moment. Not a hard requirement, but
// cheap to add alongside the other dependent-field visibility helpers in this file.

function updateExtRepRestrictRepliesVisibility() {
  if (!extRepRestrictReplies) return;
  extRepRestrictReplies.disabled = !(extRepHonourInbound?.checked ?? false);
}

if (extRepHonourInbound) extRepHonourInbound.addEventListener('change', updateExtRepRestrictRepliesVisibility);

// ── Save ──────────────────────────────────────────────────────────────────

saveBtn.addEventListener('click', async () => {
  saveBtn.disabled = true;
  clearFeedback();

  // p7: capture both device ID (for WASAPI) and friendly name (for display).
  // D-LINUX-001: when the dropdown has no selection (e.g. Linux, where the
  // device list is never enumerated), fall back to the opaque carried-forward
  // value captured on load instead of submitting null and silently wiping the
  // manually configured device out from under the daemon.
  const deviceSelectValue       = deviceSelect.value.trim();
  const selectedOption          = deviceSelect.options[deviceSelect.selectedIndex];
  const audioDeviceId           = deviceSelectValue
      ? deviceSelectValue
      : (audioOpaqueFields.audioDeviceId ?? null);
  const audioDeviceFriendlyName = deviceSelectValue
      ? deviceFriendlyName(deviceSelectValue, selectedOption?.textContent, _unlistedCapture)
      : (audioOpaqueFields.audioDeviceFriendlyName ?? null);

  // Audio output device (TX pipeline routing).
  const audioOutputDeviceId       = outputDeviceSelect.value.trim() || null;
  const selectedOutputOption      = outputDeviceSelect.options[outputDeviceSelect.selectedIndex];
  const audioOutputFriendlyName   = deviceFriendlyName(
      audioOutputDeviceId ?? '', selectedOutputOption?.textContent, _unlistedOutput);

  const port               = parseInt(portInput.value, 10);
  const showCycleCountdown = cycleCountdownToggle.checked;
  const logLevel           = logLevelSelect.value;

  if (!Number.isInteger(port) || port < 1 || port > 65535) {
    showFeedback('Port must be a number between 1 and 65535.', 'error');
    saveBtn.disabled = false;
    return;
  }

  // D-LAN-006: passphrase is mandatory when remote access is enabled.
  if (remoteAccessEnabled.checked && !remoteAccessPassphrase.value.trim()) {
    showFeedback(
      'A passphrase is required when remote access is enabled.',
      'error'
    );
    saveBtn.disabled = false;
    return;
  }

  // gridtracker-udp-reporting: mirror the daemon's own port-range validation client-side so
  // the operator gets immediate feedback instead of a round-trip 400.
  const extRepTargetsForValidation = collectExtRepTargets();
  const badExtRepTarget = extRepTargetsForValidation.find(t => t.port < 1 || t.port > 65535);
  if (badExtRepTarget) {
    showFeedback(
      `External Programs target '${badExtRepTarget.name || badExtRepTarget.host}' has an invalid port ` +
      `(${badExtRepTarget.port}) — must be between 1 and 65535.`,
      'error'
    );
    saveBtn.disabled = false;
    return;
  }

  // PSK Reporter locator (FR-096): empty, or six Maidenhead characters. The daemon answers 400 for anything else; refusing here
  // gives the message beside the field and posts nothing.
  const pskLocatorTyped = (pskReporterLocator?.value ?? '').trim();
  if (!isValidPskLocator(pskLocatorTyped)) {
    const why = 'The PSK Reporter locator must be empty or six characters like JO33ed (two letters A-R, two digits, two letters A-X).';
    if (pskReporterLocatorError) { pskReporterLocatorError.textContent = why; pskReporterLocatorError.hidden = false; }
    showFeedback(why, 'error');
    saveBtn.disabled = false;
    return;
  }
  if (pskReporterLocatorError) { pskReporterLocatorError.textContent = ''; pskReporterLocatorError.hidden = true; }

  // Audio archive: same bounds as the daemon (design D5), so the operator gets immediate feedback
  // instead of a round-trip 400. A blank or non-integer field is refused rather than defaulted:
  // silently substituting a number here would change a setting the operator did not choose.
  const archiveMaxSizeMbValue   = Number(archiveMaxSizeMb.value);
  const archiveMaxAgeHoursValue = Number(archiveMaxAgeHours.value);
  if (archiveMaxSizeMb.value.trim() === '' || !Number.isInteger(archiveMaxSizeMbValue)
      || archiveMaxSizeMbValue < ARCHIVE_MIN_SIZE_MB) {
    showFeedback(
      `Audio archive: maximum size must be a whole number of MB, at least ${ARCHIVE_MIN_SIZE_MB}.`,
      'error');
    saveBtn.disabled = false;
    return;
  }
  if (archiveMaxAgeHours.value.trim() === '' || !Number.isInteger(archiveMaxAgeHoursValue)
      || archiveMaxAgeHoursValue < ARCHIVE_MIN_AGE_HOURS || archiveMaxAgeHoursValue > ARCHIVE_MAX_AGE_HOURS) {
    showFeedback(
      `Audio archive: maximum age must be a whole number of hours between ${ARCHIVE_MIN_AGE_HOURS} and ${ARCHIVE_MAX_AGE_HOURS}.`,
      'error');
    saveBtn.disabled = false;
    return;
  }

  // p16: collect CAT config — carry forward opaque server-managed fields (FR-039).
  const cat = {
    ...catOpaqueFields,          // ← carry forward server-managed fields
    enabled:             catEnabled.checked,
    rigModel:            catRigModel.value,
    serialPort:          catSerialPort.value.trim() || 'COM6',
    baudRate:            parseInt(catBaudRate.value, 10)    || 9600,
    rigctldHost:         catRigctldHost.value.trim()  || '127.0.0.1',
    rigctldPort:         parseInt(catRigctldPort.value, 10) || 4532,
    pollIntervalSeconds: Math.max(1, Math.min(60, parseInt(catPollInterval.value, 10) || 1)),
    maxRfPowerWatts:     catMaxPower.value.trim() === '' ? null : parseFloat(catMaxPower.value),
    rigctldLaunch: {
      enabled:        catLaunchEnabled.checked,
      executablePath: catLaunchPath.value.trim(),
      modelNumber:    Math.max(0, parseInt(catLaunchModel.value, 10) || 0),
      rigPort:        catLaunchRigPort.value.trim(),
      baudRate:       Math.max(0, parseInt(catLaunchBaud.value, 10) || 0),
      extraArguments: catLaunchExtra.value.split('\n').map(l => l.trim()).filter(l => l.length > 0),
    },
  };

  // cat-tx-ptt (FR-057): collect PTT Config. FR-137: posted only when the operator changed it.
  const ptt = collectPtt();

  // p9: collect decode log config.
  const decodeLog = {
    enabled:          decodeLogEnabled.checked,
    path:             decodeLogPath.value.trim() || 'ALL.TXT',
    dialFrequencyMHz: parseFloat(decodeLogDialFreq.value) || 0.0,
  };

  // p6: collect logging config.
  const logging = {
    fileEnabled:       loggingFileEnabled.checked,
    directory:         loggingDirectory.value.trim() || 'logs',
    fileLogLevel:      loggingFileLogLevel.value,
    rotationSchedule:  loggingSchedule.value,
    rotationTime:      loggingTime.value || '00:00',
    rotationDayOfWeek: loggingDay.value,
    maxFiles:          parseInt(loggingMaxFiles.value, 10) || 7,
  };

  // TX auto-answer config (ft8-qso-answerer-v1 + qso-caller).
  // callsign and grid are normalised to upper-case; fall back to placeholder
  // defaults so the server never receives null/empty strings.
  // A-02: watchdogMinutes and retryCount are pre-populated on load; fall back
  //       to defaults so the server never receives 0 and triggers a WRN clamp.
  const txRoleValue = generalTxRole?.value ?? 'Answerer';
  const tx = {
    callsign:            txCallsign.value.trim().toUpperCase()     || 'Q1OFZ',
    grid:                txGrid.value.trim().toUpperCase()          || 'JO33',
    watchdogMinutes:     Math.min(60,  Math.max(1,   parseInt(txWatchdogMinutes.value, 10) || 4)),
    retryCount:          Math.min(200, Math.max(0,   parseInt(txRetryCount.value,      10) || 3)),
    role:                txRoleValue,
    callerPartnerSelect: generalCallerPartnerSelect?.value ?? 'First',
    qsoConfirmation:    generalQsoConfirmation?.checked ?? true,
    rigInterlock: {
      enabled:      txInterlockEnabled.checked,
      requiredMode: txInterlockMode.value.trim(),
    },
  };

  // FR-134: posted only when changed, so a page opened before another one switched transmitting off
  // cannot switch it on again with an unrelated save.
  Object.assign(tx, changedSetting('transmitAllowed', _loadedTransmitAllowed, txTransmitAllowed.checked));
  // FR-162: posted only when changed, so a page that loaded before the setting changed elsewhere cannot undo it with an unrelated save.
  Object.assign(tx, changedSetting('showHoundSwitch', _loadedShowHoundSwitch, txShowHoundSwitch?.checked ?? false));

  // FR-043: collect current frequency table entries for parallel POST.
  const freqEntries = collectFrequencies();

  try {
    // Collect remote access config (task 5.5).
    // Post null for passphrase when the input is empty so the server receives a
    // clean null rather than an empty string.
    const remoteAccess = {
      enabled:    remoteAccessEnabled.checked,
      passphrase: remoteAccessPassphrase.value.trim() || null,
    };

    // Collect decoder config (decoder-settings-page).
    // Use Number.isFinite rather than || to correctly handle user-entered 0
    // (falsy-or-default would silently replace 0 with the calibrated default).
    const decoderKRaw     = parseInt(decoderK.value,     10);
    const decoderCorrRaw  = parseFloat(decoderCorr.value);
    const decoderNhardRaw = parseInt(decoderNhard.value, 10);
    const decoder = {
      kMinScorePass2:   Number.isFinite(decoderKRaw)     ? decoderKRaw     : 10,
      osdCorrThreshold: Number.isFinite(decoderCorrRaw)  ? decoderCorrRaw  : 0.10,
      osdNhardMax:      Number.isFinite(decoderNhardRaw) ? decoderNhardRaw : 24,
      // Effort: an unchanged select sends the stored word back as it was (an unknown word is kept), a changed one sends the new choice.
      effort:  decoderChoicePayload(decoderEffort.value, _decoderEffortShown, _decoderEffortLoadedRaw),
      threads: decoderThreadsPayload(decoderThreads.value, _decoderThreadsAuto),
      partialPassEnabled:   decoderPartial.checked,
      partialPassAtSeconds: Number.parseFloat(decoderPartialAt.value) || 13,
    };

    // Collect decode-noise-suppression config (decode-noise-suppression, design.md Decision 3).
    // suppressUnknownRegion sends the tri-state _suppressUnknownRegionRaw as-is — null while the
    // operator has never touched the control this session (preserving "auto" across an unrelated
    // save), or the explicit boolean the moment they have. suppressSynthetic is a plain boolean,
    // no tri-state (task 4.3).
    const decodeNoiseSuppression = {
      suppressUnknownRegion: _suppressUnknownRegionRaw,
      suppressSynthetic:     suppressSynthetic?.checked ?? true,
    };

    // Collect External Programs config (gridtracker-udp-reporting).
    const externalReporting = {
      enabled:                                extRepEnabled?.checked ?? false,
      targets:                                extRepTargetsForValidation,
      honourInboundCommands:                  extRepHonourInbound?.checked ?? false,
      restrictExternalRepliesToDecodeFilter:  extRepRestrictReplies?.checked ?? false,
    };

    // PSK Reporter upload (#262): only these three keys are posted; host and port stay as stored (the POST is an overlay that merges nested objects).
    const pskReporter = {
      enabled:            pskReporterEnabled?.checked ?? false,
      antennaInformation: pskReporterAntenna?.value.trim() ?? '',
      locator:            pskLocatorTyped,
    };

    // Audio archive (Part C). A blank directory is sent as null: "use the default location".
    const cycleAudioArchive = {
      mode:          archiveMode.value,
      directory:     archiveDirectory.value.trim() || null,
      maxSizeMb:     archiveMaxSizeMbValue,
      maxAgeHours:   archiveMaxAgeHoursValue,
      writeManifest: archiveWriteManifest.checked,
    };

    // POST config and frequencies in parallel (FR-043 / FR-007).
    await Promise.all([
      postConfig({
        audioDeviceId,
        audioDeviceFriendlyName,
        audioOutputDeviceId,
        audioOutputFriendlyName,
        port,
        showCycleCountdown,
        logLevel,
        decodeLog,
        logging,
        cat,
        ...changedSetting('ptt', _loadedPtt, ptt),
        tx,
        remoteAccess,
        decoder,
        decodeNoiseSuppression,
        externalReporting,
        pskReporter,
        cycleAudioArchive,
      }),
      postFrequencies(freqEntries),
    ]);
    // Task 8.7: show a restart notice when the TX mode changed.
    if (txRoleValue !== _loadedTxRole) {
      showFeedback(
        'TX mode change saved. Restart the application for the change to take effect.',
        'success');
      _loadedTxRole = txRoleValue;  // update so a second save doesn't re-show
    } else {
      showFeedback('Saved ✓', 'success');
      refreshPskReporterStatus();
    }
    _loadedTransmitAllowed = txTransmitAllowed.checked;
    _loadedShowHoundSwitch = txShowHoundSwitch?.checked ?? false;
    _loadedRemoteAccess    = currentRemoteAccess();
    updateRemoteAccessWarning();
    _loadedPtt = ptt;
    _savedPttMethod = ptt.method;
    showRunningPtt(ptt.method);
    _cleanSnapshot = snapshotForm();
    syncDirtyUI();          // clears the badge and removes the beforeunload guard
    setTimeout(() => { saveBtn.disabled = false; }, 2000);
  } catch (err) {
    showFeedback(`Save failed — ${err.message}`, 'error');
    saveBtn.disabled = false;
  }
});

// ── Log viewer (log-viewer) ───────────────────────────────────────────────

const logsTailOutputEl = /** @type {HTMLElement} */ (document.getElementById('logs-tail-output'));
const logsOpenFullBtn  = /** @type {HTMLButtonElement} */ (document.getElementById('logs-open-full-btn'));
const tabBtnLogs        = /** @type {HTMLButtonElement} */ (document.getElementById('tab-btn-logs'));

const LOGS_TAIL_LINES        = 150;
const LOGS_POLL_INTERVAL_MS  = 3000;

/**
 * Fetches the last LOGS_TAIL_LINES lines of the active log file and renders them
 * newest first — but only while the Logs tab is actually the visible tab, so this
 * doesn't poll uselessly in the background on every other tab.
 *
 * The API itself still returns the lines oldest first (unchanged); the reversal
 * here is purely a display-layer concern so the freshest content is always at the
 * top of the box, visible without scrolling after each poll (there is no
 * scrollTop/scrollIntoView handling on this element).
 */
async function refreshLogsTailIfActive() {
  const panel = document.getElementById('tab-logs');
  if (!panel || !panel.classList.contains('active') || !logsTailOutputEl) return;

  try {
    const { lines } = await getLogsTail(LOGS_TAIL_LINES);
    logsTailOutputEl.textContent = (Array.isArray(lines) && lines.length > 0)
      ? lines.slice().reverse().join('\n')
      : '(no log content — file logging may be disabled, or no log file exists yet)';
  } catch (err) {
    logsTailOutputEl.textContent = `Failed to load log tail: ${err.message}`;
  }
}

// ── PSK Reporter status line (FR-095) ────────────────────────────────────

/** True for an empty locator or six Maidenhead characters (the daemon enforces the same rule with a 400). */
function isValidPskLocator(value) {
  return value === '' || /^[A-Ra-r]{2}[0-9]{2}[A-Xa-x]{2}$/.test(value);
}

/** The words for a refusal reason code returned by GET /api/v1/psk-reporter/status. */
const PSK_REASON_TEXT = {
  'identity': 'the receiver call or grid is a placeholder',
  'no-dial':  'no dial frequency',
  'region':   'unknown region',
};

/** Turns the status body (counts and a reason code, no callsign) into the one line shown next to the checkbox. */
function formatPskStatus(status) {
  switch (status?.state) {
    case 'off':     return 'off';
    case 'waiting': return 'on, waiting for the first datagram';
    case 'sending': {
      const hms = new Date(status.lastDatagramUtc).toISOString().slice(11, 19);
      return `on, last datagram at ${hms}Z with ${status.lastDatagramRecords} records`;
    }
    case 'refused': return `on but nothing is being reported: ${PSK_REASON_TEXT[status.reason] ?? status.reason}`;
    default:        return 'unknown';
  }
}

const PSK_STATUS_POLL_INTERVAL_MS = 30000;

async function refreshPskReporterStatus() {
  if (!pskReporterStatusLine) return;
  try {
    const res = await fetch('/api/v1/psk-reporter/status');
    if (!res.ok) return;
    pskReporterStatusLine.textContent = `Status: ${formatPskStatus(await res.json())}`;
  } catch { /* the status line is informational; leave the last text */ }
}

refreshPskReporterStatus();
setInterval(refreshPskReporterStatus, PSK_STATUS_POLL_INTERVAL_MS);

// Poll on a fixed interval; refreshLogsTailIfActive no-ops whenever the Logs tab
// isn't the visible one.
setInterval(refreshLogsTailIfActive, LOGS_POLL_INTERVAL_MS);

// Refresh immediately when the Logs tab is opened, rather than waiting up to
// LOGS_POLL_INTERVAL_MS for the next scheduled poll. Registered in addition to the
// generic tab-switching listener above (which runs first and applies the 'active'
// class this function checks for).
if (tabBtnLogs) {
  tabBtnLogs.addEventListener('click', () => refreshLogsTailIfActive());
}

// Open the standalone full-log page in a new tab, carrying the API key forward
// (D-LAN-005 pattern) so a non-loopback session doesn't hit an auth redirect.
if (logsOpenFullBtn) {
  logsOpenFullBtn.addEventListener('click', () => {
    const key = getApiKey();
    const url = key ? `/logs.html?key=${encodeURIComponent(key)}` : '/logs.html';
    window.open(url, '_blank');
  });
}

// ── Region data tab (region-lookup-data-refresh, f-006 §6.5) ────────────────
//
// callsign-regions.json is an operator-maintained working document; this tab is the only GUI
// surface for it. Status summary + refresh button follow the same pattern as CAT retry above
// (disable/relabel while in flight, await the POST, feedback, re-enable in finally). Unlike the
// Logs tab, this is a diagnostic on-demand view — no auto-refresh/polling.

const tabBtnRegionData = /** @type {HTMLButtonElement} */ (document.getElementById('tab-btn-region-data'));

/**
 * Render the region-data status summary from a GET /api/v1/region-data/status response.
 * @param {{
 *   entryCount: number,
 *   hasRefreshedThisSession: boolean,
 *   lastRefreshUtc: string|null,
 *   lastRefreshSucceeded: boolean|null,
 *   lastReleaseVersion: string|null,
 *   lastErrorMessage: string|null,
 *   effectiveSuppressUnknownRegion: boolean
 * }} status
 */
function renderRegionDataStatus(status) {
  // decode-noise-suppression (task 3.4/4.2): reflect the live-resolved effective value while the
  // operator has never made an explicit choice this session or in the persisted config
  // (_suppressUnknownRegionRaw still null); once explicit — either from the persisted config on
  // load, or the instant the operator clicks the control (see the 'change' listener above) —
  // resolveUnknownCheckboxDisplay (decodeNoiseSuppression.js, DOM-free/unit-tested) returns that
  // explicit value unchanged instead. Safe to re-run on every status refresh (page load, after a
  // region-data refresh completes, and on every Region-data tab open) without ever clobbering an
  // unsaved explicit click.
  if (suppressUnknownRegion) {
    suppressUnknownRegion.checked =
      resolveUnknownCheckboxDisplay(_suppressUnknownRegionRaw, status.effectiveSuppressUnknownRegion);
  }

  if (!regionDataStatusSummary) return;

  const count = status.entryCount ?? 0;

  if (!status.hasRefreshedThisSession) {
    regionDataStatusSummary.textContent =
      `${count} entries active — not refreshed this session (using seed/existing data).`;
    return;
  }

  if (status.lastRefreshSucceeded) {
    const when    = status.lastRefreshUtc ? new Date(status.lastRefreshUtc).toLocaleString() : 'unknown time';
    const release = status.lastReleaseVersion ? `release ${status.lastReleaseVersion}` : 'release unknown';
    regionDataStatusSummary.textContent =
      `Last refreshed: ${when}, ${release}, ${count} entries active.`;
  } else {
    regionDataStatusSummary.textContent =
      `Last refresh attempt failed: ${status.lastErrorMessage ?? 'unknown error'}. ` +
      `${count} entries active (unchanged).`;
  }
}

/** Fetches and renders the current region-data status. Best-effort; a failure shows inline. */
async function refreshRegionDataStatus() {
  if (!regionDataStatusSummary) return;
  try {
    const status = await getRegionDataStatus();
    renderRegionDataStatus(status);
  } catch (err) {
    regionDataStatusSummary.textContent = `Failed to load region data status: ${err.message}`;
  }
}

if (regionDataRefreshBtn) {
  regionDataRefreshBtn.addEventListener('click', async () => {
    regionDataRefreshBtn.disabled    = true;
    regionDataRefreshBtn.textContent = '↻ Refreshing…';
    clearFeedback();

    try {
      await postRegionDataRefresh();
      showFeedback('Region data refreshed ✓', 'success');
    } catch (err) {
      showFeedback(`Region data refresh failed — ${err.message}`, 'error');
    } finally {
      // Re-fetch and re-render regardless of outcome, so the summary always reflects the
      // daemon's actual last-refresh state rather than a stale pre-click value.
      await refreshRegionDataStatus();
      regionDataRefreshBtn.textContent = '↺ Refresh region data';
      regionDataRefreshBtn.disabled    = false;
    }
  });
}

/**
 * @param {string} callsign
 * @param {{matched: boolean, entity: string|null, continent: string|null,
 *          cqZone: number|null, ituZone: number|null, synthetic: boolean}} result
 * @returns {string}
 */
function formatRegionDataLookupResult(callsign, result) {
  const upper = callsign.toUpperCase();

  if (!result.matched) {
    return `${upper} — No match — resolves to Unknown.`;
  }
  if (result.synthetic) {
    return `${upper} — ${result.entity} (synthetic — R&R study test traffic, no CQ/ITU zone).`;
  }

  const zones = [];
  if (result.cqZone  != null) zones.push(`CQ zone ${result.cqZone}`);
  if (result.ituZone != null) zones.push(`ITU zone ${result.ituZone}`);
  const zonePart = zones.length > 0 ? ` — ${zones.join(', ')}` : '';

  return `${upper} — ${result.continent ?? '?'} — ${result.entity}${zonePart}`;
}

if (regionDataLookupBtn) {
  regionDataLookupBtn.addEventListener('click', async () => {
    const callsign = regionDataLookupInput.value.trim();
    if (!callsign) {
      regionDataLookupResult.textContent = 'Enter a callsign to look up.';
      return;
    }

    regionDataLookupBtn.disabled       = true;
    regionDataLookupResult.textContent = 'Looking up…';

    try {
      const result = await getRegionDataLookup(callsign);
      regionDataLookupResult.textContent = formatRegionDataLookupResult(callsign, result);
    } catch (err) {
      regionDataLookupResult.textContent = `Lookup failed — ${err.message}`;
    } finally {
      regionDataLookupBtn.disabled = false;
    }
  });

  // Enter in the callsign field triggers a lookup without needing a form submit.
  regionDataLookupInput.addEventListener('keydown', event => {
    if (event.key === 'Enter') {
      event.preventDefault();
      regionDataLookupBtn.click();
    }
  });
}

// Populate the status summary on load, and again each time the tab is opened (cheap GET, no
// polling — covers the case where a refresh happened via a concurrent session/tab).
refreshRegionDataStatus();
if (tabBtnRegionData) {
  tabBtnRegionData.addEventListener('click', () => refreshRegionDataStatus());
}

// ── Helpers ───────────────────────────────────────────────────────────────

/**
 * Normalise a file log-level string to MEL terminology.
 * Config files written by older versions of the UI used Serilog names
 * (Verbose, Fatal); the current UI uses MEL names (Trace, Critical).
 * Unknown values are passed through and will fall back to the select's
 * default when assigned.
 *
 * @param {string|undefined} level
 * @returns {string}
 */
function normaliseMelLevel(level) {
  if (level === 'Verbose') return 'Trace';
  if (level === 'Fatal')   return 'Critical';
  return level ?? 'Information';
}

function showFeedback(message, type) {
  feedback.textContent = message;
  feedback.className   = type;
}

function clearFeedback() {
  feedback.textContent = '';
  feedback.className   = '';
}
