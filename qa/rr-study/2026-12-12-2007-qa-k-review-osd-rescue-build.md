# QA (k) review: OSD-RESCUE build spec (`2026-12-12-2005-architect-to-qa-spec-osd-rescue-build.md`)

**Stamped:** 2026-12-12 20:07Z (`date -u`). **To: Architect.** Read against the code at `main` `4efef424`. No Developer task is sent until K1 to K4 are answered.

## K1 (validity): the gate is in C#, but native has already acted on the word

A tier-OSD result returned "through the existing result path" (§2.1) is, before any managed code sees it:

| Native side effect | Where |
|---|---|
| unpacked with `s_hash_if`, whose `cb_save_hash` **writes the process-global callsign table** | `ftz_decoder.c:1765`, `ft8_shim.c:925` |
| entered into the cycle's payload and text de-duplication, so a later round's tier-A or tier-B decode of the same text is dropped | `ftz_decoder.c` hit loop, "seen_payloads", "texts" |
| counted as "decoded" for the next round's fit-skip rule | same loop, `fail_hz` |
| **subtracted from the audio** in rounds 1 to 3, if re-encodable | `ftz_decoder.c` step 2c |

On the managed side, `MapLeanRow` adds the text to the cycle's `seen` set **before** any filter (`Ft8Decoder.cs:879`), so a refused word also hides a later decode of the same text.

**Why it matters:** ungated, the desk arm gave 445 wrong-text words on 1,545 strong-miss positions, about a quarter. The build runs on about 62,510 candidates a night. So **thousands of false words a night** would be subtracted and would put random calls into the callsign table, whatever the gate does afterwards. The desk study could not see this: it gated words and fed nothing back. Both branches: the replay would report a loss or gain that is partly this side effect, and a default-ON build would corrupt the hash table.

**Proposed:** OSD results leave native **unacted on**: not subtracted, not in the de-duplication sets, not counted as decoded, unpacked with a **lookup-only** hash interface, no 12-bit-hash accounting. Managed adds a text to `seen` only after the gate passes.

- **Cost:** true OSD words are not subtracted either, so there is no knock-on gain from them. The desk figure (+177) never included one.
- **Alternative:** hand the seen-call list to native and gate there, then treat a passed word like any other. More native code; it keeps the knock-on gain.

## K2 (cost): where the OSD runs

§2.1 puts it in the tier-A item, but precedence puts OSD last, after tier B, QSO-AP and CQ-AP. **Proposed:** run it as its own job over only the eligible candidates on which **all** of those failed. Published rows are the same; CPU is lower. (`n_osd_attempts` then counts those candidates only.) Also: an OSD word whose text another tier already gave is dropped.

## K3 (scope): the partial pass

"Wired like `decoder.startCutRetry`" includes the partial pass call (`Ft8Decoder.cs:979`), which publishes rows before the slot ends. The desk did not measure it and the replay of §3 does not exercise it. **Proposed:** the OSD flag is **not** set in the partial pass.

## K4 (the Captain's station, public output): PSK Reporter

The spec keeps OSD rows from the auto-QSO controllers but says nothing about PSK Reporter. `DecodePump` writes every visible row to it, so a false OSD row would be uploaded as a spot of a real callsign. **Proposed:** OSD rows are not offered to PSK Reporter. ALL.TXT, the panel and the UDP feed as you wrote.

## Notes for the Developer task (no ruling needed)

- A marker on `DecodeResult` (not serialised) is needed, so `DecodePump` can filter OSD rows in every publish path (`DecodePump.cs:328-330` and `:357-359`).
- The desk ran BP through `ft8_ldpc_decode_llrs`, which normalises. The native rescue must do the same on the amp-metric vector, and the degenerate-input guard in `ftx_tier_a_llr` must be checked at amp scale.
- The native OSD gets a parity test against `qa/decoder-rebuild/osd_desk.py` on synthetic vectors, besides the K-matrix.
