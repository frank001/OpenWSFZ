# REMOVE-CLASSIC: take the classic decoder out of the build

**To:** QA (turn §2–§6 into one Developer task; QA owns §7–§8)
**From:** Architect, 2026-11-29
**Approved:** Product Owner, 2026-11-29: "let's get rid of the classic decoder", then "recommended on all three" for the three choices in §0.
**Why:** Lean has been the default engine since DR-3 (FR-109). Classic is reachable only by the word `classic` in `decoder.engine`. It costs about 830 lines in `Ft8Decoder.cs`, a dozen settings, a UI control, a share of the native shim, and the tests that keep it alive.
**This is cleanup, not decoder tuning.** Lean's output must not change (§7). The decoder pause stands for every other kind of decoder work.

**Process:**
- `src/` and `native/` change, so the work needs a separate Developer session (HK-011), and the Developer does NOT run ASan, UBSan or fuzz locally.
- QA reviews under HK-039 before the replay and runs `pre_merge_check.py` before the push (HK-006).
- QA starts `native-asan-weekly.yml` by hand on the branch before merge, because the work changes `native/`.
- Minimal test rule (2026-11-24): unit tests, review, one replay, and the Captain decides.
- One branch, one PR (sprint rule).

## 0. The three choices (PO, 2026-11-29)

| # | Choice | Ruling |
|---|---|---|
| 1 | Scope | **One branch, one PR, two Developer commits:** (A) managed code, config, UI and docs; (B) the classic-only native code. |
| 2 | A stored `engine: "classic"` | **Ignored.** One log line at load, the key is dropped on the next save, and the daemon starts normally. |
| 3 | Classic-only settings | **Removed** from the config record, the API and the UI. Stored values get the same treatment as choice 2. Only keys that §1 shows lean does not read are removed. |

**Consequence the PO accepted:** after this change, the only way back to classic is an older build.

## 1. What stays: settings that lean reads (Architect inventory at `main` `2241eb59`; the Developer re-verifies each row)

This table is an inventory, not a guess. **The rule for §2:** a setting is removed only if no code reachable from `DecodeLeanAsync`, `RunCrossCycleStageSharedAsync` or the native `ftz_decode_cycle` / XC-round entry points reads it.

| Setting | Why it stays (evidence) |
|---|---|
| `kMinScorePass2` | `s_k_min_score_pass2` is the residual search floor in `native/ftz_decoder/ftz_decoder.c:1046–1048`. |
| `osdCorrThreshold`, `osdNhardMax`, OSD sign fix | Tier A (`ftx_decode_candidate_tier_a`, called from `ftz_decoder.c`) lives in `native/ft8_lib_build/patched/ft8/decode.c`. That file reads `s_osd_corr_threshold`, `s_osd_nhard_max` and `s_osd_sign_fix` (`:63–77`, `:524`). **These look like classic settings but are lean's.** |
| `nhard40` / `nhard24` migration markers | They belong to the OSD key above. Keep them, unchanged. |
| `coherentFallbackAudio`, `coherentFallbackResidualUngated`, `coherentFallbackResidualCandidates` | Read in `DecodeLeanAsync` (`Ft8Decoder.cs` 1686–1830). |
| `cqApEnabled`, `crossCyclePrior`, `crossCyclePriorShadow`, and the XC thresholds and veto | Read in `DecodeLeanAsync` and the shared XC stage. |
| `threads`, `effort` | Lean only. |
| QSO-AP constraints (`SetApConstraints`) | Read once per cycle in the lean path. |
| Vendored `subfeas/` and `refine/` | Lean uses the data-aided fit and tier B (9 and 16 references in `ftz_decoder.c`). |
| Encoder (`Ft8Encoder`, `EncodeMessage`, `EncodedToneCount`) | Transmit. |
| Hash state save and restore, H12 counters, hash-reject count | Keep them unless the Developer shows that lean never touches them. If in doubt, keep. |

## 2. What goes: commit A (managed code, config, UI, docs)

**(a) `Ft8Decoder.cs`:**
- The classic path in `DecodeCoreInnerAsync`, everything after the `_engine == Lean` branch (from about line 852 to the start of `DecodeLeanAsync`).
- The `_engine` field and `SetEngine` / `Engine`.
- The classic-only setters, fields and counters:
  - `SetSubtractionEnabled`, `SetSubtractionMaxThreads`, `SetDecodingDepth`, `SetCoherentFallbackEnabled`, `SetCoherentFallbackMultiSet`, `SetLateSubtractionRound`;
  - `GetLateRoundCounters`, `GetThirdPassStatus`, `GetLastPassCounts`, and similar, as far as only classic writes them;
  - `RunCoherentFallback` and the state-image pool, if only classic uses them;
  - `CohFallbackParallelRunner` and `CoherentFallbackSelector`, if only classic uses them.
- After this, `DecodeCoreInnerAsync` goes straight to lean, and the branch is gone.

**(b) Early decode.** Lean has no early decode: `DecodeLeanAsync` returns `[]` when `early` is set (`:1692–1696`). So `DecodeEarlyAsync`, `EarlyDecodeService`, the early channel and coordinator, the `earlyDecodeEnabled` and `earlyDecodeCutSeconds` keys, and the early-row styling in `web/js` (`decodeRowClasses.js`, `main.js`, `settings.js`) are all dead today. Remove them. **Nothing visible changes:** no early rows have appeared since DR-3.

**(c) `DecodePump`:** remove the single-batch and two-stage classic branches, the `SubtractionEnabled`, `DecodingDeep` and `CoherentFallbackOn` switches, and the `LeanEngine` switch. Every cycle goes through the staged entry, which is what lean does today.

**(d) `Program.cs`:**
- Remove the setter calls for the removed settings (`:850–864`), and the same calls on config change (around `:982`).
- **R14, QSO queue capacity:** `fallbackOn` follows `CoherentFallbackEnabled` today. Under lean with the default config that is `true`. Set it to a constant `true` and remove the variable's dependency on the setting. This preserves today's behaviour. QA checks that `LateBatch4Tests` still pass against the constant.

**(e) `DecoderConfig` and `DecoderEngine.cs`:**
- Remove `Engine`, `LeanEngineMigrationApplied`, `SubtractionEnabled`, `SubtractionOnMigrationApplied`, `SubtractionMaxThreads`, `DecodingDepth`, `CoherentFallbackEnabled`, `CoherentFallbackMultiSet`, `LateSubtractionRound`, `EarlyDecodeEnabled` and `EarlyDecodeCutSeconds`, each subject to the §1 rule.
- Remove the `DecoderEngine` enum and `DecoderEngineNames`. Keep `DecoderEffort`.
- If any of these keys turns out to be read by lean, it moves to §1 and the Developer says so in the commit message.

**(f) Stored values (choices 2 and 3):**
- At load, if the file contains any removed key, the daemon logs **one** line naming the keys found, for example: `[OpenWSFZ] decoder: ignoring removed settings engine, decodingDepth (the classic decoder was removed in v<new>); they are dropped on the next save.`
- The daemon starts normally. The next save writes no removed key.
- The config POST stays an overlay: a removed key in a POST is ignored and not stored (HK-035: verify this on the branch).
- The DR-3 migration code in `JsonConfigStore.cs:359–375` goes, and so does the `WebApp.cs:550` marker rule.

**(g) UI:**
- Remove the engine select (`web/settings.html:~421`), its helpers in `web/js/decoderThreads.js` and `settings.js`, and any control for a removed key. One such control exists: the `subtractionEnabled` control in `settings.html`.
- Update the matching JS tests.
- Rename `decoderThreads.js` only if it would otherwise be misnamed. It still carries threads and effort, so leave the name.

**(h) `tools/SnrAnalyser`** builds an `Ft8Decoder` without `SetEngine`, so today it runs **classic**. After this change it runs lean. The Developer notes this in the commit message. No other change is needed.

**(i) Docs:**
- `REQUIREMENTS.md`: amend FR-108 and FR-109 (no engine choice; lean is the decoder). Mark the FRs whose subject was classic-only as **retired by REMOVE-CLASSIC**, keeping them in place and not deleting them: at least FR-077, FR-082, FR-083 and FR-102, plus any the Developer finds by the §1 rule. Add a version-history row.
- `TECHNICAL_SPEC.md`: the same in the decoder section.
- `config.example.json`: drop the removed keys.
- Version: bump the minor version as `check_version_bump.py` requires. A removed setting is a user-visible change.

## 3. What goes: commit B (native)

- **Classify** every one of the 67 imports in `Ft8LibInterop.cs`, and every function exported from `ft8_shim.c`, into one of four groups: **lean-reachable**, **encoder**, **shared state** (hash, H12, settings in §1), or **classic-only**.
  - The rule is reachability from the kept entry points: `ftz_decode_cycle`, the XC round, the encoder, and the setters for the §1 settings.
  - Put the table in the commit message, or in `src/OpenWSFZ.Ft8/Native/BUILD.md` if it is too long.
- **Delete only classic-only code:** the multi-pass decode-all entry, its pass and candidate counters, the classic fallback snapshot, run and unpack API (if tier B in lean does not use it), the subfeas pool used only by classic, and their `DllImport`s and adapter members.
  - Anything in doubt stays.
  - `ftz_decoder.c` stays `#include`d at the end of `ft8_shim.c`. Do NOT split the translation unit in this change.
- Bump the shim version (`libft8.version.txt`) and rebuild the three binaries as `BUILD.md` describes, as for every shim change.

## 4. Tests

- **Delete** the tests whose subject is the classic path. At least:
  - `ClassicEngineGoldenTests`;
  - the subtraction and third-pass tests: `SubtractionFlagTests`, `SubtractionDeadlineTests`, `SubtractionLogLineTests`, `ThirdPassDeep*`, `LateSubtractionRoundTests`;
  - `EarlyDecodeStateTests`;
  - the classic-only parts of `LeanEngineConfigTests` and `DecoderConfigApiTests`.
- **Tests that call `DecodeAsync` and check decoder behaviour shared with lean** (plausibility filters, hash resolution, region lookup, fixtures): keep them, now running lean.
  - A test that fails because lean decodes a fixture differently from classic is **reported to QA with the old and new expectation**. It is not edited silently.
  - QA decides whether the expectation was classic-specific or whether lean is wrong.
- **Lean's own tests** (`LeanEngine*`, `CqAp*`, `CrossCyclePrior*`, `CohResCand*`, the QSO-AP tests) **must pass with their expected values unchanged** (check R2 in §7).
- **New tests:**
  - (i) a config holding every removed key loads, logs one line naming them, and saves without them;
  - (ii) a POST holding `engine: "classic"` is ignored and not stored;
  - (iii) `DecodeCoreInnerAsync` with no engine set runs lean. This replaces the "Classic at construction" default.

## 5. What this change does not do

- It does not change lean, its defaults, or its native code paths.
- It does not split `ft8_shim.c`.
- It does not edit historical QA scripts or reports that mention classic (`qa/decoder-rebuild/lc_base_*`, `qa/rr-study/**` and others). They stay as history. A script that needs classic now needs an older build.
- It does not touch WSJT-X comparison tooling.

## 6. Era

If R1–R4 pass and the replay shows no change beyond the repeat churn, this is **not a new era**: lean's output is unchanged, so live figures pool across it. If the replay shows a real change, the Captain decides, and the era question is part of that decision.

## 7. Checks (mechanical; QA runs them; each states its source)

| # | Check | Pass | Where the bar comes from |
|---|---|---|---|
| R1 | `git grep -n -i -E "DecoderEngine\b\|engine.*classic\|SetEngine" -- src web tests` after commit A | No hits apart from the log line in §2(f) and its test | The definition of the change |
| R2 | `git diff origin/main...HEAD -- tests/**/LeanEngine*.cs tests/**/CqAp*.cs tests/**/CrossCyclePrior*.cs tests/**/CohResCand*.cs tests/**/*QsoAp*.cs` | No changed expected value: only lines that delete classic references or `SetEngine` calls. QA reads the diff and lists any other line. | Lean's output must not change (PO intent, §0) |
| R3 | Full `dotnet test` and the web JS tests, on all three OSes in CI | Green | Standing rule |
| R4 | `pre_merge_check.py` from a clean checkout of the branch tip | PASS | HK-006 |
| R5 | `native-asan-weekly.yml` started by hand on the branch | Green | Standing rule (2026-11-28) |
| R6 | §4 new tests (i)–(iii) present and passing | Yes | §2(f), §4 |
| R7 | §3 classification table present, with every deleted export marked classic-only | Yes | §3 |

**Replay (one; numbers reported; the Captain decides):**
- **Corpus and runner:** the same night and the same replay runner QA used for the FINE-GRID default (#304).
- **Arms:** A = `origin/main` at the branch point; B = the branch tip.
- **Comparison:** decode rows per cycle, keyed on cycle and message text, by code only (HK-037; aggregates in the report).
- **Report:** lost, gained and changed (frequency, DT, SNR, tier) per band, and CPU-s per cycle for A and B.
- **Reference for "no change":** two runs of the same lean build are **not** bit-identical. FG-LOSS's `xn` and `xr` pair, with identical config, lost 0/0/0 and gained 4/9/20 across its three bands. QA confirms that the pair used the same corpus before using it as the reference (HK-038). If it did not, QA reports A against B without a reference, and the Captain judges. No second replay.
- **Expectation (Architect, for the ledger):** A against B falls within that churn, and CPU per cycle is equal within noise.

## 8. Hand-off

- Architect → QA (this spec), QA → Developer (the task).
- The Developer commits A and B on a `feat/remove-classic` branch and tells QA it is ready.
- QA reviews (HK-039), runs R1–R7 and the replay, and opens one PR.
- The Captain merges.
