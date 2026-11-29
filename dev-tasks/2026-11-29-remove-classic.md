# Developer task: REMOVE-CLASSIC, take the classic decoder out of the build

**Date:** 2026-11-29
**Prepared by:** QA, from the Architect's spec `docs/decoder-rebuild/spec-remove-classic.md` (branch `arch/remove-classic`, `c99d1bc3`; read the spec first, §0 to §6 are this task's source)
**Audience:** Developer (to execute)
**Authorised by:** the Captain, 2026-11-29 ("let's get rid of the classic decoder", then "recommended on all three": the three choices in the spec's §0).
**Status:** Proposed. HK-011: `src/` and `native/` changes for a separate Developer session. Hand back the commits; QA reviews them (HK-039). **Do not push, open a PR or merge**; QA pushes, once per sprint.
**Branch:** `feat/remove-classic` from `qa/sprint-remove-classic` (it carries the spec and this task; based on `main` `2241eb59`, which has QSO-AP, FINE-GRID and the weekly ASan workflow).
**Test requirement (the Captain's rule, 2026-11-24):** unit tests and QA's review. QA runs ONE replay afterwards (spec §7); you run none. Read the per-assembly "Passed: N" lines (HK-022). **Do NOT run ASan, UBSan or the fuzz locally** (QA starts `native-asan-weekly.yml` by hand on the branch).
**Calls in tests are `Q`-prefix only (NFR-021).**

---

## 0. Why, and the one rule that matters

Lean has been the default engine since DR-3 (FR-109). Classic is reachable only through `decoder.engine = "classic"`. This change deletes it. **It is cleanup: lean's output must not change.** Lean's own tests keep their expected values; if one needs a different value, stop and tell QA.

**The rule for every removal:** a setting, field, method, import or export is removed only if nothing reachable from `DecodeLeanAsync`, `RunCrossCycleStageSharedAsync`, the native `ftz_decode_cycle` / `ftz_xc_round`, the encoder, or the setters for the spec's §1 KEEP list reads it. **In doubt, it stays**, and you say so. The spec's §1 table is an inventory, not a proof: re-verify each row yourself. If a "classic" setting turns out to be read by lean, it moves to KEEP and the commit message says so.

**KEEP (spec §1):** `kMinScorePass2`; `osdCorrThreshold`, `osdNhardMax`, the OSD sign fix and the `nhard40` / `nhard24` markers (tier A reads them, `native/ft8_lib_build/patched/ft8/decode.c:63-77`); `coherentFallbackAudio`, `coherentFallbackResidualUngated`, `coherentFallbackResidualCandidates`; `cqApEnabled`, `crossCyclePrior*` and the XC thresholds; `threads`, `effort` (`DecoderEffort` enum stays); `SetApConstraints`; vendored `subfeas/` and `refine/`; the encoder; hash state, H12 counters, hash-reject count.

## 1. Two commits on `feat/remove-classic`

- **Commit A: managed code, config, UI, docs, tests.** Spec §2.
- **Commit B: classic-only native code.** Spec §3.

Each commit must build and pass its own tests (commit A on the existing binaries, B with rebuilt ones).

## 2. Commit A: what to do (spec §2)

**(a) `Ft8Decoder.cs`.** Remove the classic path in `DecodeCoreInnerAsync` (everything after the `_engine == Lean` branch) so it goes straight to lean; the `_engine` field and `SetEngine` / `Engine`; `SetSubtractionEnabled`, `SetSubtractionMaxThreads`, `SetDecodingDepth`, `SetCoherentFallbackEnabled`, `SetCoherentFallbackMultiSet`, `SetLateSubtractionRound`; `GetLateRoundCounters`, `GetThirdPassStatus`, `GetLastPassCounts` and similar, where only classic writes them; `RunCoherentFallback`, the state-image pool, `CohFallbackParallelRunner` and `CoherentFallbackSelector`, each only if classic alone uses it (check `DecodeLeanAsync`'s own coherent-fallback path first).

**(b) Early decode.** Lean returns `[]` when `early` is set (`DecodeLeanAsync`, ~`:1692-1696`). Remove `DecodeEarlyAsync`, `EarlyDecodeService`, the early channel and coordinator, `earlyDecodeEnabled`, `earlyDecodeCutSeconds`, and the early-row styling in `web/js` (`decodeRowClasses.js`, `main.js`, `settings.js`). Nothing visible changes: no early rows have appeared since DR-3.

**(c) `DecodePump`.** Remove the single-batch and two-stage classic branches and the `SubtractionEnabled`, `DecodingDeep`, `CoherentFallbackOn` and `LeanEngine` switches. Every cycle takes the staged entry, as lean does today.

**(d) `Program.cs`.** Remove the setter calls for the removed settings (~`:850-864`) and the same calls on config change (~`:982`). **R14 (QSO queue capacity):** `fallbackOn` follows `CoherentFallbackEnabled` today and is `true` under lean with the default config. Make it a constant `true`, no dependency on the setting. `LateBatch4Tests` must still pass against the constant.

**(e) `DecoderConfig` and `DecoderEngine.cs`.** Remove `Engine`, `LeanEngineMigrationApplied`, `SubtractionEnabled`, `SubtractionOnMigrationApplied`, `SubtractionMaxThreads`, `DecodingDepth`, `CoherentFallbackEnabled`, `CoherentFallbackMultiSet`, `LateSubtractionRound`, `EarlyDecodeEnabled`, `EarlyDecodeCutSeconds` (each subject to the rule in §0), the `DecoderEngine` enum and `DecoderEngineNames`. Keep `DecoderEffort`.

**(f) Stored values.**
- At load, if the file holds any removed key, log **one** line naming the keys found, e.g. `[OpenWSFZ] decoder: ignoring removed settings engine, decodingDepth (the classic decoder was removed in v<new>); they are dropped on the next save.` **Key names only, never values.** The daemon starts normally; the next save writes no removed key.
- The config POST stays an overlay: a removed key in a POST is ignored and not stored. **Verify this on the branch** (HK-035) and say how.
- Delete the DR-3 migration code (`JsonConfigStore.cs:359-375`) and the `WebApp.cs:550` marker rule.

**(g) UI.** Remove the engine select (`web/settings.html` ~`:421`), its helpers in `web/js/decoderThreads.js` and `settings.js`, and the `subtractionEnabled` control. Update the JS tests. Keep the file name `decoderThreads.js`.

**(h) `tools/SnrAnalyser`** builds an `Ft8Decoder` without `SetEngine`, so it ran classic and will now run lean. Note that in the commit message; no other change.

**(i) Docs.**
- `REQUIREMENTS.md`: amend FR-108 and FR-109 (no engine choice; lean is the decoder). Mark the classic-only FRs **"retired by REMOVE-CLASSIC"** in place, not deleted: at least FR-077, FR-082, FR-083, FR-102, plus any you find by the §0 rule (**list every FR you retire in your report**). Add a version-history row. FR-103 to FR-105 and FR-108 text that says "classic" or "QSO-context a-priori attempt" must stay accurate: reword only where the sentence is about classic, and tell QA which sentences you touched.
- `TECHNICAL_SPEC.md`: the same, decoder section.
- `config.example.json`: drop the removed keys.
- `VERSION`: bump the minor version as `tools/check_version_bump.py` requires. Run G9a/G9b **after committing** (the checker reads the proposal from git).

## 3. Commit B: native (spec §3)

1. **Classify** every `DllImport` in the managed interop (`Ft8LibInterop.cs`, 67 imports per the Architect) and every function exported from `native/ft8_shim.c` into one of: **lean-reachable**, **encoder**, **shared state** (hash, H12, the §1 settings), **classic-only**. Reachability is from `ftz_decode_cycle`, the XC round, the encoder and the §1 setters. Put the table in `src/OpenWSFZ.Ft8/Native/BUILD.md` if it is long, otherwise in the commit message.
2. **Delete only classic-only code:** the multi-pass decode-all entry (`ft8_decode_all`), its pass and candidate counters, `ftx_decode_candidate_ap` and `SubtractionPass` if only classic calls them, the classic fallback snapshot, run and unpack API (only if lean's tier B does not use it), the subfeas pool used only by classic, and their `DllImport`s and adapter members. Anything in doubt stays.
3. `ftz_decoder.c` stays `#include`d at the end of `ft8_shim.c`. **Do NOT split the translation unit.**
4. Bump the shim version (`FT8_SHIM_VERSION` 20260085 unless taken; add a CURRENT block at the top of `libft8.version.txt`, as for every shim change) and rebuild **all three binaries** as `BUILD.md` describes. The CI native recipes overlay `monitor.c` only, **not `monitor.h`**: say so if you touch `monitor.h`.
5. The native test runner must still pass; delete native tests whose subject is classic-only code, listing them.

## 4. Tests (spec §4)

- **Delete** tests whose subject is the classic path. At least `ClassicEngineGoldenTests`; `SubtractionFlagTests`, `SubtractionDeadlineTests`, `SubtractionLogLineTests`, `ThirdPassDeep*`, `LateSubtractionRoundTests`; `EarlyDecodeStateTests`; the classic-only parts of `LeanEngineConfigTests` and `DecoderConfigApiTests`. List every deleted test class or method with its count.
- **Keep** tests that call `DecodeAsync` and check behaviour shared with lean (plausibility filters, hash resolution, region lookup, fixtures); they now run lean. **A test that fails because lean decodes a fixture differently from classic: do not edit its expectation.** Report it to QA with the old and new expectation; QA decides whether the expectation was classic-specific or lean is wrong.
- **Lean's own tests** (`LeanEngine*`, `CqAp*`, `CrossCyclePrior*`, `CohResCand*`, the QSO-AP tests) pass with **expected values unchanged**. The only permitted edits there are lines that delete classic references or `SetEngine` calls. QA diffs them (spec check R2).
- **New tests (required):**
  - (i) a config holding **every** removed key loads, logs exactly one line naming them, the daemon constructs normally, and the saved file holds none of them;
  - (ii) a config POST holding `engine: "classic"` (and one other removed key) is ignored and not stored;
  - (iii) `DecodeCoreInnerAsync` with no engine set runs lean (replaces the "Classic at construction" default).
- No sleeps, no fixed-delay waits (TESTING_STRATEGY §11). **Run each project separately** and quote each "Passed: N": Config, Web, Daemon, Ft8 (also at `DOTNET_PROCESSOR_COUNT=4`), the native test runner, and the JS runner, on **both** commits. Quote the exact command lines (HK-022).

## 5. Out of scope (spec §5)

Any change to lean, its defaults or its native code paths; splitting `ft8_shim.c`; editing historical QA scripts or reports that mention classic (`qa/decoder-rebuild/lc_base_*`, `qa/rr-study/**`; **do not edit `qa/`**, list what no longer compiles); WSJT-X comparison tooling.

## 6. Self-check before you hand back (QA will run the same, spec §7)

- `git grep -n -i -E "DecoderEngine\b|engine.*classic|SetEngine" -- src web tests` after commit A: no hits apart from the §2(f) log line and its test.
- `git diff origin/main...HEAD -- 'tests/**/LeanEngine*.cs' 'tests/**/CqAp*.cs' 'tests/**/CrossCyclePrior*.cs' 'tests/**/CohResCand*.cs' 'tests/**/*QsoAp*.cs'`: only classic-reference or `SetEngine` deletions.
- `NFR-021`: no callsign other than `Q`-prefix in anything you add; the removed-key log line carries key names only.

## 7. Report back

The two commit SHAs; per-project "Passed: N" lines with exact commands for each commit (Ft8 also at 4 processors); native runner and JS results; the §3 classification table (or where it lives) with every deleted export marked classic-only; every setting you moved to KEEP against the spec's list, with the reader's FILE:LINE; every FR retired or reworded; every test deleted (counts); any test whose expectation differed under lean (old against new); how you verified the POST overlay (HK-035); the shim version and the three binaries' SHA-256; `qa/` files that no longer compile; anything that differs from the neighbouring tests' pattern.
