## D1. The search (`ftz_osd.c`)

Order <= 3 = every flip of 0 to 3 of the 91 basis bits, screened by the CRC syndrome as today. Keep the consideration order **0, then 1 (i), then 2 (i < j), then 3 (i < j < k)**, each ascending, and `ftz_osd_consider`'s strict `<`. So the order-2 result is exactly today's when no order-3 word is strictly nearer, and ties keep the lower order. The desk reference is `qa/rr-study/bit-metrics/deep_osd.py`, class `Deep`.

The order is a parameter of the decode (2 or 3). Do not copy the function. The vendored `osd_decode` stays unused (#361).

## D2. First variant wins (do not "improve" it)

`ftz_osd_rescue_llr` returns at the first start variant that yields a word. With order 3 the first variant nearly always does, so later variants and their BP rarely run. That is what the desk measured. Leave the loop as it is.

## D3. Origin

`FTZ_ORIGIN_OSD_RESCUE3` only when the returned word came from the OSD and differs from the order-0 word in exactly 3 basis positions. A word found by BP inside the rescue, or by the OSD with 0 to 2 flips, keeps `FTZ_ORIGIN_OSD_RESCUE`. Every managed place that tests for the rescue origin or path (`Ft8Decoder.PathOf`, `DecodePathLogWriter`, anything counting OSD-RESCUE) must treat the new value as an OSD row: same tier (`FTZ_TIER_OSD`), same gate, same exclusions. **A row with origin 4 that escaped the gate or reached the QSO controller unconfirmed would be the serious failure here.**

## D4. The flag

8192 acts only with `FTZ_FLAG_OSD_RESCUE`. Alone it does nothing, byte for byte. OSD-WEAK ignores it. The cross-cycle request already switches `OsdRescue` off; the order-3 flag follows it.

## D5. Config

`decoder.osdRescueOrder3`, default true (Captain, 2026-12-14), absent reads true, an explicit value (false included) survives a Settings-page save (the overlay merges sections; test it). Read at startup and applied from the next cycle on a config change, as `osdRescue` is (`Program.cs`).

## D6. Test export

`int ftz_test_osd3(const float* llr174, uint8_t* plain174, int* flips)`: the order-<=3 decode alone, returns 1 or 0 as `ftz_test_osd` does; `flips` receives 0 to 3. QA's review check V-DESK calls it on 500 night positions against the desk decoder. `ftz_test_osd` keeps meaning order 2.
