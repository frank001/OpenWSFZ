# QA review record: STRONG-RESCUE with the desk OSD, before the run (HK-039)

Reviewed-commit: 9d225f43d645f0d4cdf09b82e1e625eb83370a4b

Verdict: APPROVED for the run.

QA's own code, re-read by its author; not an independent review. No `src/` or `native/` change. `osd_desk.py` is written from the published method (spec 1155 §5b); no WSJT-X source was read. Checks on this commit: V-OSD 500 of 500 (K = 20, order 2), V0 460 of 463, V-SIGN 415 of 427 OSD-path rows true (97 %), V-AMP 448 of 463; the desk generator is asserted equal to the DLL encoder's code. Choices: OSD returns the smallest-soft-distance CRC-valid candidate (not the first found); it runs whenever BP gives no CRC-valid word; the gate is decode.c's arithmetic.
