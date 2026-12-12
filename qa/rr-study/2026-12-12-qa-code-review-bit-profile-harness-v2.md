# QA review record: BIT-PROFILE Part 1 harness, lean-grid instrument (before the rerun, HK-039)

Reviewed-commit: e30ce89161c79193c16e12cbe7bbe4c6eb2079f5

Verdict: APPROVED for the rerun.

QA's own code, diff re-read by its author; not an independent review. No `src/` or `native/` change.

**Why it changed:** V0 fired on the first run (260 of 463). `ft8_extract_llrs_at` reads the 2x2 grid; lean decodes on 4x4 (`Ft8Decoder.LeanTimeOsr` / `LeanFreqOsr`, lines 232 and 235 at `b9ac3af1`). No class was read. The replacement instrument was tested on CW only (460 of 463, median E 0 at the probe point) and the Architect ruled it in (spec §3b, `arch/bit-profile` `d4499929`).

**The diff:** `waterfall()` and `extract()` (ported from `decode.c` `ft8_extract_likelihood` / `ft8_extract_symbol`); the 25 points moved to lean's lattice (1.5625 Hz, 0.04 s); NW positions therefore fall on that lattice too (same seed); E_coh keeps its own best of 25 on the 2x2 lattice around the probe position, descriptive only; the coherent rescue vector is taken at the magnitude best point, where the export snaps it to the 2x2 lattice (stated limit). Populations, seeds, class predicates, thresholds and readings are unchanged. Ledger BP6 is voided by the ruling.
