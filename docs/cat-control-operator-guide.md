# CAT Rig Control — Operator Guide

**Applies to:** OpenWSFZ v0.16+  
**Feature:** FR-031 – FR-034 (CAT frequency polling), FR-045 (CAT frequency set), FR-056 (PTT-over-CAT and serial RTS/DTR keying)

---

## What CAT Control Does

CAT (Computer-Aided Transceiver) control lets OpenWSFZ query your rig's
current VFO-A frequency once per second (configurable) and use that live
value in:

- The status bar at the top of the main page
- Every ALL.TXT decode log line

Without CAT you must set `decodeLog.dialFrequencyMHz` manually.  
With CAT that field becomes a fallback — only used when the rig is
disconnected or the daemon first starts.

CAT can also **tune** the rig (selecting a frequency from the main page's
frequency dropdown sends a frequency-set command, FR-045) and, if you choose
`ptt.method = "CatCommand"` in PTT configuration below, **key the
transmitter** (FR-056). Frequency-set and PTT-set are the only two
rig-altering commands OpenWSFZ ever sends — no mode-set or any other
command is defined. See **PTT (Transmit Keying) Configuration** below for
how to enable transmit keying; it is off by default (`ptt.method` defaults
to `"AudioVox"`, today's VOX-only behaviour) and nothing changes for an
operator who never touches those settings.

---

## Two Transport Modes

### SerialCat — Direct Serial Port

OpenWSFZ opens the serial port directly and sends `FA;` to query VFO-A.

| Advantage | Limitation |
|---|---|
| No external software required | Holds the port exclusively — WSJT-X cannot share it simultaneously |
| Works on any OS with a serial port | Will fail with a permission error if another application already holds the port |

### RigCtld — TCP to rigctld Daemon

OpenWSFZ connects to a running `rigctld` process (part of Hamlib) over TCP
and sends `\get_freq` to query VFO-A.

| Advantage | Limitation |
|---|---|
| `rigctld` holds the serial port and serves multiple clients simultaneously — run WSJT-X and OpenWSFZ side by side | You must start `rigctld` yourself before enabling this mode |
| Covers 850+ rigs via Hamlib's driver library | Requires Hamlib to be installed |

---

## Configuration

Open **Settings → CAT rig connection**.

| Field | Description | Default |
|---|---|---|
| Enable CAT frequency polling | Master on/off switch | Off |
| Rig transport | `SerialCat` or `RigCtld` | SerialCat |
| Serial port | OS port name (`COM6`, `/dev/ttyUSB0`, `/dev/cu.usbserial`) | Platform default |
| Baud rate | Must match rig firmware setting | 9600 |
| rigctld host | Hostname or IP of running `rigctld` | 127.0.0.1 |
| rigctld port | TCP port of running `rigctld` | 4532 |
| Poll interval (seconds) | How often to query the rig (1–60 s) | 1 |

Click **Save** after any change. The daemon applies changes within two poll
intervals without requiring a restart.

---

## Quick-Start: SerialCat Mode

1. Connect your rig to the computer via USB or serial cable.
2. In Settings, set **Rig transport** → `SerialCat`.
3. Set **Serial port** to the correct port name (e.g. `COM6` on Windows).
4. Set **Baud rate** to match the rig's CAT baud rate (check the rig menu;
   common values are `9600` and `4800`).
5. Check **Enable CAT frequency polling**.
6. Click **Save**.
7. Watch the status bar — the frequency should update within two seconds.

> **If WSJT-X is running:** Close its CAT connection (or close WSJT-X)
> before enabling SerialCat mode. Both applications cannot share a serial
> port at the same time. Use RigCtld mode if you need both running
> simultaneously.

---

## Quick-Start: RigCtld Mode

### Step 1 — Install Hamlib (if not already installed)

- **Windows:** Download the Hamlib release from
  <https://github.com/Hamlib/Hamlib/releases> and extract it. Add the `bin`
  folder to your `PATH`.
- **Linux:** `sudo apt install libhamlib-utils` (Debian/Ubuntu) or your
  distro's equivalent.
- **macOS:** `brew install hamlib`

### Step 2 — Find your rig's Hamlib model number

```
rigctl --list
```

Look for your rig in the list. Note the numeric model ID.

Example output (excerpt; the first column is the model ID you need):
```
     1  Dummy
  <id>  <maker> <model>
```

### Step 3 — Start rigctld

```
rigctld -m <model-id> -r <serial-port> -s <baud-rate>
```

Example for a rig whose Hamlib model ID is 1234, on COM6 at 19200 baud:
```
rigctld -m 1234 -r COM6 -s 19200
```

Leave this terminal window open — `rigctld` must stay running while
OpenWSFZ (or WSJT-X) is connected to it.

### Step 4 — Configure OpenWSFZ

1. In Settings, set **Rig transport** → `RigCtld`.
2. Leave **rigctld host** as `127.0.0.1` (unless rigctld is on another machine).
3. Leave **rigctld port** as `4532` (unless you started rigctld on a different port).
4. Check **Enable CAT frequency polling**.
5. Click **Save**.

---

## PTT (Transmit Keying) Configuration

OpenWSFZ can key your transmitter three different ways, selected via the
`ptt` block in configuration (`ptt.method`):

| Method | How it works | Requires CAT? |
|---|---|---|
| `AudioVox` (default) | TX audio is played out the configured audio output device; your rig's own VOX circuit detects the audio and keys itself. Unchanged from every earlier release. | No |
| `CatCommand` | OpenWSFZ sends a CAT command (see below for SerialCat; `\set_ptt` for RigCtld) to key/unkey the rig directly, then plays the TX audio. | Yes — CAT must be enabled and connected |
| `SerialRtsDtr` | OpenWSFZ raises/lowers a raw RTS or DTR line on its own configured serial port to key the rig (e.g. via a soundcard interface's PTT input), then plays the TX audio. | No — works independently of CAT, even with CAT disabled entirely |

**Which one should I use?**
- If your rig only supports VOX, or you're not sure, leave the default (`AudioVox`) — nothing to configure.
- If your rig has reliable CAT keying and you already have CAT configured above, `CatCommand` is the simplest option — no extra wiring.
- If your interface (e.g. a USB-soundcard-with-PTT dongle) keys via RTS or DTR, or you want PTT to work without a CAT link at all, use `SerialRtsDtr`.

### CatCommand over a serial CAT link

CAT and PTT are separate settings, and only one program at a time can use the radio's CAT. Which commands
are sent depends on the width of the radio's reply to the frequency query:

| Frequency reply | Key / unkey | Confirmed? |
|---|---|---|
| 9 digits | `TX1;` / `TX0;` | Yes: the state is read back; with no confirmation nothing is transmitted |
| 11 digits | `TX;` / `RX;` | No: the page shows "PTT sent, not confirmed" |
| 8 or 10 digits | none | CAT PTT is refused: use `SerialRtsDtr` |

**Allow transmitting** (Settings, Radio hardware) switches every transmit path off, the Test button included.

### Configuration fields

| Field | Description | Default |
|---|---|---|
| `ptt.method` | `AudioVox`, `CatCommand`, or `SerialRtsDtr` (see table above) | `AudioVox` |
| `ptt.serialPort` | Serial port for `SerialRtsDtr` mode. **Independent of `cat.serialPort`** — in practice these are frequently different physical interfaces (e.g. CAT on a USB-CI-V cable, PTT on a separate USB-serial-to-soundcard adapter). Not used by the other two methods. | Platform default (e.g. `COM7`) |
| `ptt.serialLine` | Which control line asserts PTT in `SerialRtsDtr` mode: `Rts` or `Dtr` | `Rts` |
| `ptt.leadTimeMs` | Milliseconds to wait after keying before TX audio starts, giving the rig's PA time to come up cleanly. `CatCommand`/`SerialRtsDtr` only. | `50` |
| `ptt.tailTimeMs` | Milliseconds to wait after TX audio ends before unkeying, avoiding a clipped last symbol. `CatCommand`/`SerialRtsDtr` only. | `50` |
| `ptt.watchdogTimeoutMs` | Failsafe ceiling: if PTT has been asserted this long without a normal release, OpenWSFZ forces it off and logs an Error. `CatCommand`/`SerialRtsDtr` only. | `20000` (20 s — comfortably above one 12.64 s FT8 transmission) |

The Settings page → Radio hardware tab has a **PTT Config** box (next to
"CAT rig connection") exposing every field in the table above, so you no
longer need to hand-edit the config file to see or change `ptt.method` and
its related fields. `ptt.method` is only ever read once, at daemon startup,
so a **full daemon restart is required** for a `ptt` change to take
effect — unlike `cat`, this section is not hot-reloaded on a Settings-page
save; the PTT Config box says so directly under the method selector. A
Settings-page save no longer discards a manually-edited `ptt` section (it
is preserved as-is on disk and in memory); it simply doesn't apply until
the next restart. A missing `ptt` key, or an unrecognised
`method`/`serialLine` value, always falls back safely to today's
`AudioVox`/`Rts` behaviour with a Warning logged — it never fails to start.

**The Test button.** The PTT Config box includes a **Test** button and a
result badge (Pass / Error / not-tested). Clicking it fires a brief
(~250 ms), completely **silent** software PTT pulse — assert → tiny
silence buffer → release — against whichever `IPttController` the daemon
is *actually running* (not necessarily the method currently selected in the
form, if you haven't saved and restarted yet). **Pass means only that the
assert/release commands were accepted** — a real CAT acknowledgement, or a
real RTS/DTR line toggle — **it does not mean the rig visibly keyed.**
`IRadioConnection.SetPttAsync` has no read-back capability, so no software
component can ever confirm physical keying; you must watch your rig's own
TX indicator to verify. The button is disabled (with an explanatory
tooltip) whenever the live, running method is `AudioVox`, since there is
nothing for OpenWSFZ itself to assert in that mode. The endpoint also
refuses to fire (HTTP 409, with a clear message) while a real QSO is
mid-transmission, and both `CatPttController` and `SerialRtsDtrPttController`
serialise their entire key-down-to-key-up cycle behind an internal lock, so
a Test click can never interleave with — or prematurely unkey — a real,
in-progress over-the-air transmission.

**Example — CAT-command keying:**
```json
{
  "ptt": {
    "method": "CatCommand",
    "leadTimeMs": 50,
    "tailTimeMs": 50,
    "watchdogTimeoutMs": 20000
  }
}
```

**Example — serial RTS keying, independent of CAT:**
```json
{
  "ptt": {
    "method": "SerialRtsDtr",
    "serialPort": "COM7",
    "serialLine": "Rts",
    "leadTimeMs": 50,
    "tailTimeMs": 50,
    "watchdogTimeoutMs": 20000
  }
}
```

### Safety: the failsafe watchdog

`CatCommand` and `SerialRtsDtr` are the first OpenWSFZ features that can key
a real transmitter under software control. Both run a hard watchdog timer
the instant PTT is asserted: if it is not released normally within
`ptt.watchdogTimeoutMs`, OpenWSFZ forces it off immediately and logs an
Error naming the controller and the elapsed hold time. This should never
fire during normal operation — only in the event of a genuine bug — but it
exists specifically so a stuck key-down can never leave your rig
transmitting indefinitely. `AudioVox` is unaffected (it asserts no
independent PTT signal — VOX keying is entirely your rig's own
responsibility).

---

## Optional: let OpenWSFZ start rigctld, read power and mode (issue #252)

Everything in this section is **off by default**. With the defaults the daemon behaves exactly as
described above.

**You install Hamlib yourself.** OpenWSFZ does not ship, bundle or download any Hamlib file; it
only starts the `rigctld` program you installed, as a separate process, when you ask it to.

### Starting rigctld from OpenWSFZ

In Settings → Radio Hardware (transport `RigCtld`), tick **Let the daemon start rigctld** and fill
in the path of the `rigctld` program, the Hamlib model number, and, if needed, the rig port, the
baud rate and extra arguments (one per line). The daemon then:

- starts `rigctld` itself, listening on `127.0.0.1` and the **rigctld port** of the transport;
- restarts it after a crash, waiting 2 s, then 4 s, 8 s and so on up to 60 s (the wait starts over
  after 10 minutes without a crash);
- never starts a second one: if something already listens on that port it logs an error and shows
  the state `PortInUse`, and it **never** stops a program it did not start;
- stops it when you untick the box, change a launch field, or stop the daemon, and when the daemon
  dies for any reason the child goes with it. A change made while the transmitter is keyed waits
  until it is unkeyed.

The state (`Disabled`, `Invalid`, `Starting`, `Running`, `Restarting`, `PortInUse`) and the restart
count are shown under the checkbox and in `GET /api/v1/status`.

### RF power and mode

With `rigctld`, each poll also reads the rig's RF power (in watts when Hamlib can convert it) and
mode, and the main page shows them next to the dial. They are read-only; a failed read leaves the
value blank for that poll and never drops the connection. Every change, whether you set it through
OpenWSFZ or on the radio, is written to the log once, with a UTC time.

The API can set them: `POST /api/v1/rig/power` with `{"watts": 30}` and `POST /api/v1/rig/mode`
with `{"mode": "PKTUSB"}`. Both read the value back and answer with it. A **power cap**
(`cat.maxRfPowerWatts`, empty = no cap) rejects a higher request before any command is sent. A mode
cannot be set while the transmitter is keyed; a power set can, up to the cap. `rigctld` itself
validates nothing, so the daemon checks the range and the mode token before it sends.

### Transmit interlock (optional)

`tx.rigInterlock` (Settings → Radio Hardware) makes the daemon refuse to key when the rig is not as
required: the reading is older than 5 s or unknown, the power is above the cap, or the mode differs
from the one you require. The refusal, its reason (`rig-state-unknown`, `power-over-cap`,
`power-unknown`, `mode-mismatch`) and a return to idle appear in the log and on the page; the PTT
test button is refused the same way. With a transport that cannot report (SerialCat) an enabled
interlock refuses every transmission, so leave it off there.

### PTT safety recommendations

- With PTT method `CatCommand`, the first command after every (re)connect is the unkey, and a
  transmission that was running when the link dropped is aborted, not resumed.
- Prefer the serial RTS/DTR method on a port other than the rig's own CAT port: the line is owned by
  the daemon and drops when the daemon dies.
- Set the transceiver's own transmit time-out timer: it is the hardware backstop that works even if
  the computer hangs.

### ADIF TX_PWR

When the power field of the QSO log dialog is left empty, the daemon writes the rig's power, in whole
watts, if the reading is at most 5 s old. A value you typed always wins.

### The Radio window (issue #252, step 2)

With `rigctld` as the transport and CAT enabled, the main page's **Radio** link (beside Settings)
opens the radio controls in a window like Settings. With CAT disabled, or with the direct serial
transport, the link is greyed out and its tooltip says why: only `rigctld` can report the radio's
state back.

The window polls about once a second **while it is open**; closing it ends the extra reads within
5 seconds. With the window closed the daemon asks the radio exactly what it asked before.

- **Transmit:** RF power (a slider and a number box, from the radio's lowest to its highest power and
  never above the power cap; they stay disabled until the daemon has converted that range to watts,
  about a second after opening) and the mode. A mode cannot be changed while transmitting. Output
  power, SWR and ALC are read only while transmitting and are greyed out otherwise.
- **Receiver:** the S-meter (S0 to S9, then S9 plus dB; greyed out while transmitting), preamp and
  attenuator (a list with Off), noise blanker, noise reduction, AF gain and RF gain. Receiver
  settings can be changed while transmitting.

A control the radio does not offer is hidden, and a tab with nothing to show is hidden. The window
never shows a value it sent unless the radio read it back: each change shows the value the radio
reported or the reason it was refused (for example "not a step this radio offers"), and the control
returns to what the radio last reported. Only a fixed set of controls is offered; other settings of
the radio are never read or changed from here.

---

## Understanding the Status Bar

| Display | Meaning |
|---|---|
| `14.074 MHz` (no badge) | CAT disabled; showing configured `decodeLog.dialFrequencyMHz` value |
| `14.074 MHz` + green **Connected** badge | CAT active and polling successfully |
| `14.074 MHz` + red/amber **Error** badge | CAT enabled but connection failed; daemon is retrying automatically |
| `0.000 MHz` (no badge) | CAT disabled and `decodeLog.dialFrequencyMHz` is not configured |

---

## Troubleshooting

### "CAT: failed to connect via RigCtld — No connection could be made"

**Cause:** `rigctld` is not running, or it is listening on a different host/port
than configured.

**Fix:**
1. Start `rigctld` as described in the Quick-Start above.
2. Confirm it is listening: on Windows run `netstat -an | findstr 4532`;
   on Linux/macOS run `ss -tnlp | grep 4532` or `lsof -i :4532`.
3. If you started `rigctld` on a non-standard port, update **rigctld port** in Settings.

The daemon retries every 2 seconds automatically. Once `rigctld` is
reachable the **Error** badge will clear and the badge will turn green.

> **Note:** If you do not intend to use CAT right now, uncheck
> **Enable CAT frequency polling** and click Save. This stops all retry
> attempts immediately.

### "CAT: failed to connect via RigCtld — Connection refused" (but rigctld IS running)

**Cause:** Firewall, wrong port, or rigctld started on a different interface.

**Fix:**
- Confirm the port matches: `rigctld` defaults to `4532`. If you passed
  `-t <port>`, update the **rigctld port** field in Settings.
- On Linux, check that no firewall rule is blocking loopback traffic on
  that port.

### "CAT: failed to connect via SerialCat — Access to the port is denied" (Windows)

**Cause:** Another application (WSJT-X, a terminal emulator, a previous
daemon instance) has the serial port open.

**Fix:**
- Close the other application, or switch to RigCtld mode so both can
  share `rigctld` simultaneously.
- Ensure no stale daemon process is running in the background.

### "CAT: failed to connect via SerialCat — The port does not exist"

**Cause:** The configured serial port name is wrong, or the USB cable is
unplugged.

**Fix:**
- Reconnect the USB cable; check Device Manager (Windows) or
  `ls /dev/tty*` (Linux/macOS) to confirm the port name.
- Update the **Serial port** field in Settings to match.

### Serial CAT connects but frequency reads as `0.000` or a wrong value

**Cause:** Baud rate mismatch. The rig returned a garbled or empty response.

**Fix:**
- Check the rig's CAT baud rate in its menu system and set the same value
  in **Baud rate** in Settings.
- Common values: 9600, 19200, 38400. Check the rig's operating manual.

### rigctld connects but returns the wrong frequency

**Cause:** Wrong Hamlib model ID — `rigctld` connected to the port but is
using the wrong driver protocol.

**Fix:**
- Run `rigctl --list` again and double-check the model number for your
  exact rig variant (a variant or a newer firmware may have a different
  ID).
- Re-start `rigctld` with the correct `-m` value.

---

## Disabling CAT

If you do not have a compatible rig, or you simply want to stop the retry
messages in the log:

1. Open Settings → CAT rig connection.
2. Uncheck **Enable CAT frequency polling**.
3. Click **Save**.

The daemon will stop all connection attempts immediately and the status
bar will revert to the manually configured `decodeLog.dialFrequencyMHz`
value.

---

## Running rigctld as a Background Service (optional)

If you want `rigctld` to start automatically with Windows:

```bat
sc create rigctld binPath= "C:\hamlib\bin\rigctld.exe -m <id> -r COM6 -s 9600" start= auto
sc start rigctld
```

On Linux with systemd, create `/etc/systemd/system/rigctld.service`:
```ini
[Unit]
Description=Hamlib rigctld daemon
After=network.target

[Service]
ExecStart=/usr/bin/rigctld -m <id> -r /dev/ttyUSB0 -s 9600
Restart=always

[Install]
WantedBy=multi-user.target
```
Then `sudo systemctl enable --now rigctld`.

---

## Restarting the daemon remotely

Two settings on this page only take effect after a full daemon restart: `ptt.method` (above)
and the Remote Access bind address. Historically the only way to apply either was physical or
console access to the machine running the daemon — inconvenient at best, and impossible if
you're managing the box from another device on your local network via Remote Access.

**Settings → Advanced → Restart Daemon** removes that requirement. Clicking it:

1. Shows a confirmation dialog — unlike every other button on this page, a restart is
   disruptive enough to warrant one. It drops the WebSocket connection, interrupts the current
   decode cycle, and briefly disconnects **every** connected browser, including other operators
   on the LAN — confirm only when that's acceptable right now.
2. Refuses with a clear message, and does nothing else, if a QSO is currently transmitting.
   The daemon never interrupts an in-progress over-the-air transmission to satisfy a restart
   request — let the QSO finish (or abort it yourself) and try again.
3. Otherwise, spawns a fresh copy of the daemon process with the current configuration, then
   gracefully shuts the old one down. This works identically whether the daemon was started via
   `dotnet run` (the default development workflow) or a published, self-contained executable —
   no separate Windows Service, systemd unit, or other process supervisor is required.
4. The browser shows a "reconnecting…" state and automatically resumes normal operation once
   the new instance is up — no manual page reload needed.

A restart is a real, if brief (typically well under a second, up to a 20-second worst case),
outage for every connected client — there is no seamless handoff. Reserve it for when you've
actually changed something that needs it.

### Running the daemon detached from a console (`--background`)

By default, the daemon (however started — `dotnet run` or a published executable) stays attached
to whatever console/terminal launched it: closing that window kills the process, including a
replacement spawned by **Restart Daemon** above (a restart hands the shell back but the new
instance still inherits the same console).

Pass `--background` at startup — `dotnet run -- --background`, or `./OpenWSFZ.Daemon --background`
for a published build — to run detached instead:

1. The daemon spawns a detached copy of itself, waits up to 5 seconds confirming it's answering
   `GET /api/v1/status`, then prints that copy's process ID and log file path and exits, handing
   the shell straight back.
2. The detached copy survives its originating console/terminal closing — on Windows it calls
   `FreeConsole()` on itself; on Linux/macOS it ignores `SIGHUP`, the same mechanism `nohup` uses.
3. Because a background instance has no console for you to read output from, file logging is
   guaranteed on for that process (forced on in memory only — your saved `logging.fileEnabled`
   setting in `config.json` is never overwritten) and no console sink is configured at all.
4. **Restarting a background instance keeps it background**: triggering **Restart Daemon** (or
   `POST /api/v1/system/restart`) on an instance that is running detached spawns its replacement
   detached too, automatically — you never need to pass `--background` again after the first
   cold start.

`--background` is purely a launch-time choice with no persisted state of its own; an ordinary
cold start or restart without it is completely unaffected.

---

## Known Limitations

| Limitation | Workaround |
|---|---|
| SerialCat mode holds the serial port exclusively | Use RigCtld mode if WSJT-X must run simultaneously |
| Only VFO-A frequency is read; VFO-B is not polled. RF power and mode are read, read-only, only through `rigctld` (not in SerialCat mode) | None — a control window is planned for a later step |
| `ptt.method` changes require a Save + full daemon restart — not hot-reloaded, and the Settings-page Test button reflects the live (running), not the just-saved, method until you restart | Save, then use Settings → Advanced → Restart Daemon (no physical/console access required — see [Restarting the daemon remotely](#restarting-the-daemon-remotely) below), then reload the Settings page before using Test |
| No mode-set or split support — PTT-over-CAT (FR-056) does not read back rig state to confirm it actually keyed, and neither does the Settings-page Test button (FR-057) | The hardware-acceptance gate for `cat-tx-ptt` requires a human to visually confirm real rig behaviour before this is considered safe to rely on |
| When the daemon first starts, the status bar briefly shows `0.000 MHz` until the first successful poll | This clears within one poll interval (default 1 second) |
