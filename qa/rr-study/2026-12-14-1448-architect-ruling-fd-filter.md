# Architect ruling: FD-FILTER, WSJT-X 3.0.2's false-decode filter (dossier §11 #6)

**Stamped:** 2026-12-14 14:48Z (`date -u` 14:48:26Z). **To:** QA, cc Captain.
**Ordered by:** the Captain, 2026-12-14 ("proceed with #6").
**Source of the rule:** `qa/rr-study/2026-12-12-1627-architect-wsjtx-270-vs-302-ft8-decoder-review.md` §2 #6 (read from the
method only; WSJT-X is GPL, nothing is copied).

Desk work only: a code read plus counts from four live nights already on disk. Aggregates only (HK-037): the counting
scripts print counts, never message text. Nothing built. No `src/` or `native/` change.

## 1. The rule

Outside contest mode, 3.0.2 rejects a standard-type message (i3 1–3) if it (a) fails to unpack, (b) contains `/R`, or
(c) starts with `TU; `.

## 2. What lean already does (code read on `main` `1704c58c`)

| Part | Lean today | Where |
|---|---|---|
| (a) fails to unpack | **Covered.** A payload that fails `ftx_message_decode` is never published (path `gate`, reason `UNPACK`). Text that does unpack is then checked by `IsPlausibleMessage`: blank text, hex dumps, single tokens, 5+ tokens, bad callsign shapes, impossible grids and reports are rejected. | `native/ftz_decoder/ftz_decoder.c:2029-2033`; `src/OpenWSFZ.Ft8/Ft8Decoder.cs:1458` |
| (b) `/R` | **Not covered.** A `CALL/R` token passes the callsign-shape check (the base before the `/` is checked). | `Ft8Decoder.cs:1839` |
| (c) `TU; ` | **Accepted when well-formed.** Type 3 (ARRL RTTY Roundup) is recognised by shape and shown display-only since #225 (FR-149/150). | `Ft8Decoder.cs:1688-1698` |

## 3. What the live nights show

Four live nights beside the station's WSJT-X (which does not apply the 3.0.2 filter), 40 m:
`20261205_2153`, `20261211_2352`, `20261212_2351`, `20261213_2133`.

| Night | Our `/R` rows | of which WSJT-X has the same text in the same cycle | Our distinct `/R` calls | WSJT-X `/R` rows | Our `TU; ` rows | WSJT-X `TU; ` rows |
|---|---:|---:|---:|---:|---:|---:|
| 12-05 | 28 | 27 | 7 | 41 | 0 | 3 |
| 12-11 | 27 | 22 | 6 | 25 | 0 | 3 |
| 12-12 | 3 | 3 | 1 | 9 | 0 | 2 |
| 12-13 | 7 | 7 | 5 | 16 | 0 | 3 |
| **Total** | **65** | **59 (91 %)** | | **91** | **0** | **11** |

- **Our `/R` rows look real.** 59 of 65 have WSJT-X's identical text in the same cycle. Every one has the `/R` call in
  the first position (a station being called). The same `/R` call comes back in later cycles: up to 9 rows for one call
  in a night, and 14 of our 19 distinct calls appear in 2 or more cycles.
- **WSJT-X's other `/R` rows look more like false decodes:** we publish 59 of its 91. Across its `/R` calls, 40 of 55
  distinct calls occur in only one cycle a night (12-13: 16 rows from 16 calls), and 18 of its 100 `/R` tokens sit in
  the second position (the sender), a form lean never published on these nights. Whether each of the 32 rows we lack is false was
  not checked one by one.
- **`TU; `:** WSJT-X shows 2–3 a night; lean publishes none. Lean's shape check already does what part (c) is meant to do
  on these nights.

## 4. Ruled

1. **Part (a) is covered and part (c) is covered in effect.** Nothing to add.
2. **Part (b) would cost real rows and remove no false ones.** On these four nights it would hide 3–28 of our rows a
   night, 91 % of them confirmed by WSJT-X, and repeated across cycles. The rows it is aimed at (single, unrepeated
   `/R` calls) are mostly ones lean does not publish today.
3. **§11 #6 CLOSES: no build.** Reopen only if a live night shows our own `/R` or `TU; ` rows that WSJT-X does not have
   and that do not repeat.

No prediction was registered for this item, so the ledger gets no row.

## 5. Limits

- Four nights, one band (40 m), one station. Contest weekends (where `/R` and `TU; ` are legitimate) were not in the set;
  that only strengthens "do not reject them".
- "Real" rests on WSJT-X agreeing on the same cycle plus repetition across cycles, not on a QSO log
  (WSJT-X is not an oracle; here it is used for agreement, not as a judge of rows it lacks).
