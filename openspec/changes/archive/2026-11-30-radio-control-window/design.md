## Hamlib facts (P0, QA, 2026-11-30; Hamlib 4.7.2 at `D:\Projects\claude\_qa-scratch\hamlib\x\hamlib-w64-4.7.2\bin`, `rigctld -m 1` on 127.0.0.1, script `_qa-scratch\hamlib\p0s2.py`)

| spec §1 claim | result |
|---|---|
| `\get_level NAME` one line, a number; `\set_level NAME v` → `RPRT 0` | holds for `PREAMP`, `ATT`, `AF`, `RF` (the dummy answers a bare `0`, as in step 1: parse invariant, accept an integer text) |
| `\get_func NAME` → `0`/`1`; `\set_func NAME 0\|1` → `RPRT 0` | holds for `NB` and `NR` |
| units | `STRENGTH` answered `-32` (an integer, dB relative to S9, as the spec says); `RFPOWER_METER` `0.703125` and `RFPOWER_METER_WATTS` `70.3125` (the dummy simulates a transmitting reading even in receive; a real radio is P0-station) |
| `\dump_caps` formats | holds: `Get level:` / `Set level:` list `NAME(min..max/step)`, `Get functions:` / `Set functions:` list bare names, `Preamp: 10dB 20dB`, `Attenuator: 12dB` (as Hamlib's static table for the Captain's radio) |
| `rigctld` does not validate a set | **holds again, wider than in step 1:** `PREAMP 15` (not a step), `AF 1.5` (out of range), `NB 7` and `MICGAIN 0.5` all answered `RPRT 0`; the daemon validates everything |
| an unknown name | `\get_level BOGUSLEVEL` and `\get_func BOGUSFUNC` answer `RPRT -1` |

The dummy's own lists differ from a real radio's (`Attenuator: 10dB 20dB 30dB` while `ATT(0..0/0)`), so the options come from the `Preamp:` and `Attenuator:` lines and the level ranges from the `NAME(min..max/step)` token, never from each other. The Captain's radio per Hamlib's static table: `PREAMP(0..20/10)`, `ATT(0..18/0)`, `AF`, `RF` (0..1), `STRENGTH(0..60/0)` (a nominal range; real values go negative, so a read is never range-checked), `SWR(0..5)`, `ALC(0..1)`, `RFPOWER_METER(0..1)`, `RFPOWER_METER_WATTS(0..100)`; `NB` and `NR` are get and set functions.

## Decisions

- **Amendments to the Architect's spec (QA's (k) review, accepted as part of this change; the Architect is told):**
  - **B1 (the watts range of the power slider must not break "no lease = step 1").** S4 asked for `power.minWatts` and `maxWatts` "once per connect and on a mode or band change" by `power2mW` of the capability range. Done in the poll without a lease, that adds commands and breaks T-S3. **The conversion runs only under a lease:** on the first poll of a lease, and again when the mode or the dial frequency's band differs from the one it was converted for. With no lease nothing is sent. The first `GET /rig/controls` of a window therefore returns `minWatts`/`maxWatts` null and the next one, about a second later, has them; the window keeps the slider disabled until it has them.
  - **B2 (the log source cannot be "window").** S4 says every set is logged with the source `window`, but step 1's `POST /rig/power` and `/rig/mode` log `api` and the window calls the same endpoints, so the daemon cannot tell the caller. **Every set is logged with the source `api`**, the new `level` and `func` sets included; the log line carries the control name, the requested value, the read-back and the outcome.
  - **B3 (the model number is not in a committed record).** The spec says it is "in QA's P0-station record"; by NFR-019 it is not in the repository at all (it is in the Captain's WSJT-X screenshot and `_qa-scratch/hamlib/x/p0-station-caps.txt`). No consequence for the design.
- **One lease, global.** The lease is one timestamp in the daemon (`GET /rig/controls` sets it to now plus 5 s on a monotonic clock); a second window renews the same one. No per-window bookkeeping.
- **`GET /rig/controls` sends no CAT command.** It is built from `RigState` and a new per-control store written by the poll; the lease is the only side effect. A reader that calls it faster than once a second gets the same values.
- **Reads share step 1's machinery.** Every extra read goes through `ReadExtraAsync` (its own lock acquisition, the 500 ms timeout, the late-reply discard); a failed read nulls only its own field. The meter reads are gated by `IPttKeyState` (no extra command to learn the keyed state).
- **The allow-list is data in one place** (name, tab, kind level or func, reading rule, set validation) and everything else is derived from it: the capability filter, the poll plan, `GET /rig/controls`, the POST validation. A name outside it is never sent (T-S2).
- **Validation of a set.** Preamp and attenuator: 0 or one of the capability's dB list (`not-a-step` otherwise, no command). AF and RF: within the set-level range (`out-of-range`). NB and NR: a JSON boolean. The read-back is the proof and its value is what the response carries.
- **The window never shows a value it sent unless the radio read it back** (S5); a failed set shows the reason beside the control and the control returns to the last read value.
- **Modal like Settings.** The window reuses the Settings dialog code path (four close paths, the API key carried on the link, `refreshConfigDerivedState()` on close); the iframe is removed on close, which ends the polling and so the lease within 5 s.
