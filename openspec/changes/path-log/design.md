## Context

The spec (§2 to §6) fixes the file, the columns, the path names and the tests. These are the places where the code as it stands will mislead.

## Decisions

**D1. Withheld rows leave the decoder on their own route.** Gated and hidden OSD rows are dropped in `Ft8Decoder` and must stay out of every result list, batch and sink. Carry their path records separately. A cycle whose only OSD rows are withheld publishes no OSD batch (a batch of zero rows calls nothing in `DecodePump`), and its records must still be written. A withheld record has no `DecodeResult` that any consumer can see.

**D2. `shown` rows follow ALL.TXT's list, not the decoder's.** `DecodePump` drops full-window rows the partial pass already published (`Unpublished`, FR-131; `src/OpenWSFZ.Daemon/DecodePump.cs:285`, ALL.TXT calls at `:267`, `:310`, `:378`). The `shown` records come from exactly the list handed to `AppendAllTxt`, at the same three call sites, or from a single seam that serves both. ALL.TXT off, or ALL.TXT list empty, means no `shown` record. Withheld records still need D1 when the list is empty.

**D3. One formatter for the joined columns.** `utc` is the cycle date plus `result.Time`; `dial_mhz`, `dt` use the same formats as `AllTxtWriter`. Share the code so they cannot drift.

**D4. A settings save must not undo an explicit false.** `web/js/settings.js` posts `decodeLog` with `enabled`, `path` and `dialFrequencyMHz` only, and `ConfigOverlay` replaces the section whole (at `64462b6e`: `web/js/settings.js:453` and `:1667`, `src/OpenWSFZ.Web/ConfigOverlay.cs:76`), so an absent `pathLog` would read true again. Carry the loaded value through the page (or merge it server-side). **No control is added** (QA's reading of §5 against the approved "no UI change").

**D5. New `DecodeResult` members are not serialised**, as `OsdRescued` is not: the panel's JSON and every feed stay byte for byte.

**D6. Origin is a second buffer, not a tier.** `out_tiers` and every branch on a tier value stay as they are (spec §4). NULL origin buffer means today's behaviour. Check every path that fills results, including the round-0 callback and `ftz_xc_round`, for what it writes to the buffer.

**D7. Duplicate withheld rows are written as counted.** A withheld text is not added to `seen`, so two OSD rows of one text can both be refused and both counted. Write one record per counted row, so the file agrees with `osd_gated_out` and `osd_unconfirmed`.

**D8. Writer failures stay local.** One warning, nothing else changes; a path-file failure must not stop the ALL.TXT write of the same cycle. No message text in the warning.
