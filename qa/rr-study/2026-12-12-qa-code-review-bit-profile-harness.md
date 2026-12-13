# QA review record: BIT-PROFILE Part 1 harness (before the run, HK-039)

Reviewed-commit: e96e2b2bcb6b2b2de943e7bb4175f4e41d351eed

Verdict: APPROVED for the run.

**What this is, plainly:** `qa/decoder-rebuild/bit_profile.py` is QA's own code, re-read by its author against spec `2026-12-12-1031` (with section 3a). It is not an independent review. No `src/` or `native/` change.

**Pins and asserted inherited counts (in the code):** DLL `9c7df0ba…` (identical bytes at `b9ac3af1` and `370129c8`); 2,314 targets; TRIED-FAILED by group G1 4, G2 144, G3 435, G4 392, G5 737 (1,712). The Python CRC/LDPC encoder is asserted equal to the DLL encoder on every codeword used.

**Choices the spec leaves open, fixed before the run:**

| item | choice |
|---|---|
| TW position | the nearest failed probe CAND row of the lowest round that has one (round 0 where it exists) |
| CW draw | 500 of the strong matched rows with a round-0 tier-A published candidate (k1), seed 20261212; rows the encoder cannot pack are excluded after the draw and counted |
| NW box | uniform over the lattice, 200 to 2950 Hz, and the 1st to 99th percentile of TW probe times |
| Best point | fewest magnitude errors over the 25 points; ties keep the probe point, then the nearest |
| E_coh | its own best of the 25 points (so both measures get the same selection) |
| Rescue counts | both vectors at the magnitude best point; "rescue" = CRC-valid AND equal to WSJT-X's message; CRC-valid alone also reported |
| V0 | the magnitude vector at the published position (not the best point), BP 50 iterations, no OSD |
| Percentiles | nearest rank, index `int(p * (n - 1))` (as classic follow-up B) |

**NFR-021 / HK-037:** message text is read only in `load_population()`; codewords and LLR vectors are never written; outputs are numbers, under `_qa-scratch\bit-profile\`.
