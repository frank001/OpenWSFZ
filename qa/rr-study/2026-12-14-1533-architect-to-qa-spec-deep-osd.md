# Architect to QA: spec DEEP-OSD, order-3 OSD behind the shipped gate (desk)

**Stamped:** 2026-12-14 15:33Z (`date -u` 15:33:13Z). **To:** QA. cc Captain.
**Ordered by:** the Captain, 2026-12-14: "let's look at the deeper OSD study next".
**Branch:** `arch/deep-osd` (off `main` `1704c58c`). Docs only.

**Desk only.** Uses the night and the instruments GATE-WIDE already built. **No `src/` or `native/` change, no build, no
replay.** The order-3 decoder lives in a QA desk tool under `qa/`. Aggregates only (HK-037): per-message work stays in
`D:\Projects\claude\_qa-scratch\deep-osd\`, read by code.

## 0. Why, and what is known

- Lean's OSD is **order 2**: it flips every one and every two of the 91 most reliable basis bits, which gives 4,187
  candidates screened by CRC-14 syndrome (`native/ftz_decoder/ftz_osd.c:1-17`). OSD-RESCUE runs it on strong failed
  candidates (`FTZ_FLAG_OSD_RESCUE`, `ftz_decoder.h:52`), and OSD-WEAK on tier B's V3 likelihoods at weak ones
  (`FTZ_FLAG_OSD_WEAK`, `ftz_decoder.h:53`). Both ship ON, behind the OSD-SEEN gate.
- **Order 2 reaches a codeword only if at most 2 of the 91 basis bits are wrong.** Order 3 adds C(91,3) = 121,485
  candidates. **Screening is cheap** (one 14-bit XOR each). What goes up is the number of CRC-valid false words:
  about 7.7 a call by chance (125,672 ÷ 16,384), against about 0.26 at order 2. So **the question is whether the gate
  holds**, not CPU.
- At OSD-CC's 724 strong positions, order 2 (amp) recovered **161** WSJT-X messages; the other 563 stayed undecoded
  (`qa/rr-study/2026-12-12-1955-qa-to-architect-osd-cc-result.md` §2). The gate kept about 40 % of OSD's true extras.
- GATE-SEP closed "OSD without a discriminator" (dossier §8). This study keeps the shipped gate as the discriminator.

## 1. Night, positions, gate, counting

All as **GATE-WIDE** (`qa/rr-study/2026-12-13-1434-architect-to-qa-spec-gate-wide.md` with its amendment 1):
night `20261212_2351`, **P-STRONG** (22,436) and **P-WEAK** (190,395) (§1), the replayed **OSD-SEEN gate** and its seen
store (§2), and the counting rules **OLD / NEW-W / NEW-NW-pass / NEW-NW-fail / NJ / half-real** with T-PAIR and T-GRID
(§4). G, F, G in pp of the night's 50,524 WSJT-X rows, and NJ are defined there.

## 2. Arms (two)

| arm | where | what | the shipped step it deepens |
|---|---|---|---|
| **S3** | P-STRONG | OSD-RESCUE's own path (amp LLRs, the same start variants, BP), then **order-3** OSD in place of order 2 | OSD-RESCUE |
| **W3** | P-WEAK | **order-3** OSD on tier B's V3 LLRs, as GATE-WIDE's W-COH | OSD-WEAK |

- **Order 3 = every flip of 0 to 3 basis bits** (125,672 candidates). The returned word is the **CRC-valid, non-zero
  candidate with the smallest soft distance**, the same rule as native (`ftz_osd.c:13-14`).
- **The comparison is against order 2 on the same positions** (S2 = W-AMP at P-STRONG; W2 = W-COH at P-WEAK), run
  through the same gate. Order 3 can **change** the word at a position where order 2 already returned one (a closer
  false word wins). So count, per arm, after the gate:
  - **G3:** rows order 3 publishes that order 2 does not (counted as GATE-WIDE §4: NEW-W + NEW-NW-pass);
  - **L3:** rows order 2 publishes that order 3 does not (split NEW-W / NEW-NW-pass / NEW-NW-fail);
  - **F3:** NEW-NW-fail rows order 3 publishes that order 2 does not;
  - **net G = G3 − real rows in L3**, and NJ.

## 3. The ceiling, first (O0, cheap, before any gate)

At the **NEW-W targets**: P-STRONG and P-WEAK positions with a WSJT-X message within ±10 Hz / ±0.16 s that we did not
publish in that cycle. Re-encode WSJT-X's message to its 174-bit codeword (our own pack and encode; a message that cannot
be packed, such as an unknown hash, is counted and left out). With **each arm's own LLRs** at that position:
- **e** = the number of wrong hard decisions in the arm's 91-bit most reliable basis: report the distribution
  0 / 1 / 2 / **3** / 4 / ≥ 5, per arm.
- For **e = 3**: in how many is the true word the smallest-distance CRC-valid candidate of order ≤ 3 (so order 3 would
  return it), and in how many does a false CRC-valid word beat it?

O0 says how many real messages order 3 can reach at all. It is reported, not a gate.

## 4. Checks (mechanical; a failure stops the run and goes to me)

- **V-O2 (the desk OSD is the shipped one at order 2):** on 500 P-STRONG positions, the desk tool at order 2 returns the
  **same word as native `ftz_test_osd`** (`ftz_decoder.h:352`), with CRC applied as GATE-WIDE amendment 1, in
  **500 / 500**. Bar: the same code at the same order must agree exactly.
- **V-NEG (a negative control, the GATE-WIDE lesson):** on 200 NEW-W target positions, the arm's LLR vector is
  **permuted at random** (seeded) and decoded at order 3. A WSJT-X message of that cycle is returned **≤ 1** time.
  Bar: a permuted vector carries no information, so a hit would mean the tool leaks the answer.
- **C-GATE:** as GATE-WIDE §3 (S2's published count within ±10 % of the live night's 468).

## 5. CPU

Per attempt, the desk tool's order-3 time is not the product's. Report instead: **native order-2 time per call**
(`ftz_test_osd`, 500 calls) and **the desk tool's order-3 ÷ order-2 time ratio** on the same 500. The modelled build
cost = the ratio × native order 2 × attempts a cycle, as a share of the shipped decoder cycle (state the denominator;
TB-COST: 3.41 CPU-s a cycle on the probe, 4.67 live). CPU is reported for the Captain, not part of the line.

## 6. Reading line (the same as GATE-WIDE §8, unchanged, so the studies read on one scale)

Per arm: **(i) net G ≥ 0.26 pp** (about 131 a night) and **(ii) net G : F3 ≥ 2.8 : 1**. Sources as GATE-WIDE §8:
TB-RECHECK §7 (i) for (i), the Captain's T1-ROUND0 standard for (ii). NJ is reported beside it; if NJ is larger than
net G, I say so in the ruling.

If an arm meets the line, it goes to the Captain with net G, F3, NJ, L3 and CPU, and a build spec follows only on his
word. If neither does, order 3 closes, and O0 says whether any larger order could matter.

## 7. Run size

The LLRs for both arms are rebuilt exactly as GATE-WIDE did (about 10–15 minutes on 14 workers). Order 3 is about 30 ×
the candidates of order 2, but screening is by XOR syndrome. In a vectorised desk tool that should stay within an hour
for P-STRONG, and P-WEAK is 8 × the positions. If P-WEAK would take over 2 hours of the PC, run it on a **seeded 25 %
sample of cycles** instead, and say so. (No go is needed below 2 hours.)

## 8. Predictions (scored at the ruling; ledger rows then)

| # | Prediction | P | class |
|---|---|---:|:---:|
| DO1 | S3 meets the §6 line | 0.20 | H |
| DO2 | W3 meets the §6 line | 0.10 | H |
| DO3 | In O0 at P-STRONG, e = 3 is at least 8 % of the targets with e ≥ 3 | 0.50 | C |
| DO4 | Before the gate, order 3's CRC-valid non-OLD words per attempt are ≥ 10 × order 2's, in both arms | 0.65 | C |

Reasoning: a strong signal that BP and order 2 both missed usually has many wrong basis bits (a fade, a collision, a
wrong start), not exactly 3. So the e = 3 slice is likely thin. At the same time, about 7.7 chance CRC words a call give
the gate about 30 × the false words to refuse. W3 has 8 × the positions and much worse LLRs, so its false load is the
larger. I expect order 3 to add little that is real, and to be held by the gate rather than to break it.

## 9. Ruling (Architect, 2026-12-14 16:00Z, `date -u` 15:59:55Z)

**Reads:** QA's `qa/rr-study/2026-12-14-1559-qa-to-architect-deep-osd-result.md` (`qa/deep-osd` `ea0436c0`).

1. **Result ACCEPTED.** V-O2 500/500, V-NEG 0 hits in 200 per arm, and GATE-WIDE's 244 / 51 and 74 / 13 were reproduced.
   It ran on the whole night, with no sampling.
2. **Neither arm meets the §6 line, so order 3 CLOSES** (§6: "If neither does, order 3 closes"). Both pass the ratio
   and miss the size:
   - S3: net G 103 (0.204 pp), F3 5, of which 76 of 111 are WSJT-X-confirmed.
   - W3: net G 123 (0.243 pp, 8 rows short), F3 26. Only 26 of its 126 are WSJT-X-confirmed, so on confirmed rows
     alone it is 25 real against 26 false.
3. **The combined figure is not a pass.** Both arms together give net G 226 (0.447 pp) against F3 31. The line was set
   per arm before the data, and I do not apply it to a sum chosen afterwards. It goes to the Captain as data with the
   per-arm figures, and any build would be his call alone.
4. **O0 settles the deeper question.** At e = 3, the true word was the closest CRC-valid word every time (97 of 97
   strong, 32 of 32 weak), so order 3 reaches everything it can. 81 % of strong targets have 5 or more wrong basis
   bits. **Higher orders are closed with it:** order 4 could add at most about 100 strong targets before the gate.
5. **CPU is not a factor:** about 0.4 % of the decoder cycle for both arms (modelled).
6. **Ledger:** DO1 ❌, DO2 ❌, DO3 ❌ (7.7 %, under 8 %), DO4 ❌. DO4 was unreachable as written, because order 3
   returns one word per attempt (QA's point). That was an error in my prediction, not in the data.
