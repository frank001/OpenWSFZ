# Multi-mode plan — FT4 first, the other README modes after

**Status:** PLAN AGREED IN OUTLINE (Captain, 2026-12-04, see §8). **Not scheduled: it starts when the Captain decides.** No spec written yet.
**Why this exists:** the README names FT4, JS8, JT9, JT65, WSPR "and related" as goals for later
versions. The Captain asked how hard FT4 is and for a plan that takes the other modes into account.
**Not in conflict with:** Priority #1, the decoder rebuild. This plan does not take Developer time
from it unless the Captain says so (see §7).

---

## 1. The short version

1. **Most of the cost is the same for every mode:** the program assumes FT8's 15-second cycle
   in roughly 15 source files. Removing that assumption once (Phase 0) is what makes every later
   mode affordable.
2. **FT4 is the cheapest mode to add next**, because the library we already ship (ft8_lib, MIT)
   already decodes and encodes it. That makes it the right mode to *prove* Phase 0, even though the
   Captain does not operate FT4.
3. **After FT4, the licence rule is the real limit, not the code.** For every other mode the only
   complete implementations we know of are GPL (WSJT-X, wsprd, JS8Call). Our rule is permissive
   code only and no algorithms taken from those trees. Each of those modes is a clean-room build from
   published protocol descriptions, and each needs a licence check before anyone writes a spec.
4. Agreed order (Captain, 2026-12-04): **Phase 0 → FT4 receive → WSPR receive (the next milestone) →
   everything else parked** until the Captain wants a specific mode. **JS8 is dropped.**

---

## 2. Where the code stands today (checked on `main` `37897ef3`)

| Item | State | Where |
|---|---|---|
| Decoder plugin interface | Exists but is FT8-shaped: "exactly 180 000 samples (15 s × 12 000 Hz)" | `src/OpenWSFZ.Abstractions/IModeDecoder.cs` |
| Mode registry | **Empty stub** (no members) | `src/OpenWSFZ.Abstractions/IModeRegistry.cs` |
| 15-second timing | Hard-coded in about 15 files | `CycleFramer`, `Ft8TimeHelper`, `LateBatch`, `QsoAnswererService`, `QsoCallerService`, `ResendScheduler`, `ExternalReportingService`, `AudioWatchdog`, `Ft8AudioSynthesiser`, cross-cycle stages, `LeanCycle`, interop |
| Mode name `"FT8"` | Hard-coded in logging and reporting | `AdifLogWriter.cs:154`, `ExternalReportingService.cs:630/633/677`, `RecentQsoRegister.cs:23` |
| Frequency list | Already mode-neutral (any mode string; tests include FT4) | `FrequencyStore`, `FrequencyDefaults.cs` |
| FT4 decode + encode | Present in the vendored ft8_lib (MIT); our patched `decode.c` already handles `FTX_PROTOCOL_FT4` | `native/ft8_lib_vendor/`, `native/ft8_lib_build/patched/ft8/decode.c` |
| FT4 exposed to C# | **No.** The shim exports only FT8 entry points (`ft8_encode_message`, FT8 decode) | `src/OpenWSFZ.Ft8/Native/ft8_shim.c` |
| Lean decoder (rebuild) | FT8 only | `native/ftz_decoder/` |

---

## 3. The modes, side by side

Protocol figures are from the published protocol descriptions (K1JT et al.), not from any source code.

| Mode | Slot | What it is used for | Shares with FT8 | Permissive implementation? | Effort | Value to this station |
|---|---|---|---|---|---|---|
| **FT4** | 7.5 s | Contests | Message packing (77 bit), CRC-14, LDPC (174,91); only modulation (4-GFSK, 105 symbols) and timing differ | **Yes: ft8_lib (MIT), already vendored** | **Low–medium** | Low (Captain doesn't operate FT4) |
| **WSPR** | 120 s (even minutes) | Propagation beacons, reports to WSPRnet; no QSOs | Little: 50-bit message, convolutional code + sequential (Fano) decoding, 4-FSK at 1.46 baud | **No C decoder confirmed.** MIT *encoders* and a C# port exist (WsprSharp, WSPRLite); the reference decoder `wsprd` is GPL; licence of the Fano routine unresolved | Medium–high (clean-room decoder) | Possible, if he wants a propagation view |
| **FST4 / FST4W** | 15 s – 30 min | LF/MF weak signal; FST4W is WSPR's successor | Message layer partly; its own LDPC code | None known | High | Low |
| **JT65 / JT9** | 60 s | Legacy HF; little activity now | Little (Reed–Solomon / convolutional codes, 72-bit messages) | None known | High | Very low |
| **Q65** | 15 – 300 s | EME, VHF/UHF scatter | 77-bit messages; different code (QRA over GF(64)), 65-FSK | None confirmed (`mfsk-core` Rust crate is a WSJT-X derivation, licence unverified) | High | Very low unless he does EME |
| **MSK144** | Continuous (ping) | Meteor scatter | 77-bit messages; everything else differs, **needs a streaming decoder**, not a per-slot one | None known | Very high | Very low |
| ~~**JS8**~~ **DROPPED** | 6 / 10 / 15 / 30 s | Keyboard chat and messaging network | FT8-like 8-FSK, own sync and message layer, **plus a whole chat/relay application layer** | **None. The only full description is JS8Call's GPL source**, which our README says we take nothing from | Very high, and the licence route may not exist | Low |

**What the table shows:** after FT4 there is a step change. FT4 is "wire up a library we already
have". Every other mode is "write a decoder from a paper", and JS8 might not be legally reachable at all.

---

## 4. Design decisions this plan proposes (for the Captain to confirm)

| # | Decision | Recommendation | Why |
|---|---|---|---|
| D1 | One mode active at a time, or several at once? | ✅ **One at a time** (like WSJT-X). **CONFIRMED by the Captain 2026-12-04.** | Running two decoders doubles CPU, and the decode panel and QSO automation would need to show and track two clocks. No current need. |
| D2 | Where mode-specific numbers live | One **mode profile** per mode: slot length, slot alignment, transmit length, samples per slot, tone count, ADIF mode/submode, PSK Reporter/WSPRnet name, "supports QSO automation" flag, default frequencies | Replaces the 15-second constant everywhere with one lookup; a new mode becomes one profile + one decoder + (optionally) one encoder. |
| D3 | QSO automation for non-FT8 modes | **Off** for every new mode until asked for | It is the riskiest code (per-cycle checks; the #327 C1 lesson). Receive-only gives most of the value at a fraction of the risk. |
| D4 | Decoder quality for new modes | **Stock library sensitivity** is accepted; no rebuild-style work | The rebuild is FT8 work and stays Priority #1. |
| D5 | Licence gate | Before any spec for a mode without a permissive implementation: a written licence route (clean-room from which published documents) | The README promise and the standing licence policy. |

---

## 5. Phases

### Phase 0 — make the program mode-neutral (no new mode)

**Goal:** FT8 behaves exactly as today, but nothing outside the FT8 project assumes 15 seconds or the name "FT8".

- Mode profile (D2) and a real `IModeRegistry`; FT8 is the only registered mode.
- `IModeDecoder` takes the slot length from the profile instead of fixed 180 000 samples.
- `CycleFramer`, `Ft8TimeHelper`, `LateBatch`, `AudioWatchdog`, reporting and QSO services read slot
  and transmit lengths from the active profile.
- ADIF, PSK Reporter and the recent-QSO register take the mode name from the profile.
- Decode results carry their mode.

**Success:** unit tests green; one replay shows FT8 decodes **identical** to the current build
(the #327 identity check is the pattern). **Size:** 1–2 Developer sprints.
**Wait for:** #327 and #309 to land first. Both touch the same timing and QSO code.

### Phase 1 — FT4 receive

- Shim: FT4 decode entry point (ft8_lib with `FTX_PROTOCOL_FT4`).
- FT4 profile: 7.5 s slots, FT4 default frequencies.
- UI: a mode selector (only FT8 and FT4 offered); waterfall and decode panel follow the slot length.
- PSK Reporter spots tagged FT4.

**Success:** FT4 decodes on the air on a contest weekend (or from a recording), spots on PSK Reporter.
**Size:** about 1 sprint after Phase 0. **Risk:** low.

### Phase 2 — WSPR receive (**the next milestone**, Captain 2026-12-04)

- First mode from a different family, so it also tests that Phase 0 really was mode-neutral
  (2-minute slots aligned to even minutes, no QSOs).
- Needs the licence route first (D5): a clean-room convolutional decoder written from the published
  protocol description, or a permissively licensed one we have verified.
- WSPRnet spot upload.

**Size:** medium–high; the decoder is the bulk. **Risk:** medium (licence, decoder quality).

### Phase 3 — FT4 transmit and QSO automation (only on request)

- Shim: FT4 encode entry point; FT4 tone synthesis (4-GFSK, 105 symbols).
- Answerer, caller and resend logic checked for 7.5-second slots, every per-cycle check traced.

**Size:** about 2 sprints. **Risk:** medium–high (timing).

### Parked — each needs a request from the Captain and a licence route (D5) before a spec

FST4/FST4W, Q65, JT65/JT9, MSK144. (**JS8 dropped**, Captain 2026-12-04: no licence route, and it is a chat application rather than a mode.)

---

## 6. Dependencies

```
#327, #309 land
      │
   Phase 0 (mode-neutral)
      │
      ├── Phase 1 FT4 RX ── Phase 3 FT4 TX/QSO (on request)
      │
      └── Phase 2 WSPR RX, the next milestone (licence route first)
                │
             Parked modes (each: request + licence route)
```

---

## 7. Risks

| Risk | Likelihood | Effect | Mitigation |
|---|---|---|---|
| Phase 0 changes FT8 behaviour | Medium (touches timing code) | Lost decodes or mistimed TX on the station | Identity replay before merge; no new mode in the same PR |
| Competes with the decoder rebuild for Developer time | High if run in parallel | Priority #1 slows | Schedule Phase 0 in a gap, or after the rebuild; the Captain decides |
| Licence route for WSPR and later modes does not exist | Medium (WSPR) to high (JS8) | Mode can't be built under our rules | D5 gate before any spec; README wording can be changed instead |
| Building modes nobody on this station uses | High (FT4) | Effort with no operating value | Phase 0 has value on its own (cleaner code); stop after Phase 1 if wanted |
| FT4 merges into a contest weekend with automation bugs | — | — | D3: automation off for FT4 until Phase 3 |

---

## 8. Decisions (Captain, 2026-12-04)

1. **Start:** "It starts when I decide to do so." Not scheduled; no spec until he says go.
2. **D1:** one mode at a time: **confirmed**.
3. **After FT4 receive:** **WSPR is the next milestone** (Phase 2 is no longer optional).
4. **README:** **drop JS8**; keep the other modes as potential goals.

Still open (not needed until the go): D2–D5 are proposals until the Phase 0 spec, which will restate them.
The WSPR licence route (D5) must be written before the Phase 2 spec.

---

## Sources (web, read 2026-12-04)

- WSPR implementations and licences: [wsprd manpage (GPL)](https://manpages.debian.org/testing/wsjtx/wsprd.1), [WsprSharp (MIT, C#)](https://github.com/swharden/WsprSharp/blob/main/README.md), [WSPRLite (MIT, encoder)](https://github.com/AliBarber/WSPRLite), [k9an/wsprcan](https://github.com/k9an/wsprcan)
- JT65/JT9/Q65: [mfsk-core crate](https://docs.rs/crate/mfsk-core/0.8.0) (derived from WSJT-X; licence not verified), [WSJT home](https://wsjt.sourceforge.io/)
- JS8: [JS8Call User Guide](https://js8call-improved.github.io/downloads/JS8Call_User_Guide.pdf), [SCARCS JS8 speeds](https://scarcs.ca/blog/2019-12-08/js8call_now_faster)
