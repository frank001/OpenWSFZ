# QA P0-station for #252 step 2: the receive reads on the Captain's transceiver

**Stamped:** 2026-11-30 (`date -u`, evening; the Captain's go: "let's do 1"). Read-only: Hamlib 4.7.2 `rigctld` on a scratch TCP port (4533), the transceiver on in receive, the daemon stopped (no other process held the serial port; checked), **no set command and no PTT command was sent**. Script `D:\Projects\claude\_qa-scratch\hamlib\p0station.py` (NFR-019: the model is not named here; its Hamlib model number is an operator value kept out of the repository).

| read | reply | note |
|---|---|---|
| `\get_freq` | 7074000 | the daemon's last polled dial, 7.074 MHz |
| `\get_mode` | `USB` / 2400 | |
| `RFPOWER` | 0.05 | 5 W, where the Captain left it |
| `STRENGTH` | -54 (four reads, all -54) | S0: **no antenna connected**, so the S-meter cannot move on this station today |
| `PREAMP` | 10 | dB |
| `ATT` | 0 | off |
| `AF` | 0.113725 | |
| `RF` | 0.996078 | |
| func `NB` | 0 | |
| func `NR` | 0 | |
| `RFPOWER_METER` / `RFPOWER_METER_WATTS` | 0 / 0 | in receive |
| `SWR` | 1 | in receive (a ratio; matched) |
| `ALC` | 0 | in receive |

**Result:** all seven receive reads (`STRENGTH`, `PREAMP`, `ATT`, `AF`, `RF`, `NB`, `NR`) answered without an `RPRT` error, and the three transmit meters answered harmless values in receive (0, 1, 0). **PS2 holds.** So every control of the allow-list is supported on this radio by the live backend, not only by Hamlib's static table.

**Consequences for the walkthrough:** V2's "the S-meter moves with band noise" cannot be seen without an antenna (it will read S0); preamp, attenuator, noise blanker, noise reduction and the two gains can be toggled and read back as planned. V4 (transmit meters) needs an antenna and the Captain's go, as before.

**Not done, by design:** no set of any control, no PTT, no transmit-meter value under load (calibration is out of scope).
