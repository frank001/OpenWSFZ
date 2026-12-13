# QA code review: PATH-LOG, `feat/path-log`

Reviewed-commit: 6cbcc4d69a2e85dc208e3682d9e8c296bf7dfc90
Verdict: APPROVED (first pass c39c2c8c RETURNED with the two items below; both fixed in 6cbcc4d6)

## Required

1. **`native/ftz_decoder/ftz_decoder.c`, `ftz_entry`: a version-8 caller loses QSO-AP.** `if ((size_t)params->struct_size < sizeof(p)) p.flags &= ~FTZ_FLAG_QSO_AP;` was right while `sizeof(p)` was 104. It is now 112, so a 104-byte caller, which does carry `ap_mycall` / `ap_hiscall`, has the flag cleared. Compare against `offsetof(ftz_params_t, out_origin)`. Add a test: `struct_size` 104 with the flag still runs QSO-AP. The managed caller passes 112, so the station is not affected.
2. **`native/ftz_decoder/ftz_decoder.h:33`: `FTZ_PARAMS_VERSION` is still 8.** Make it 9, as the field comment, the shim history and the hand-back say.

Then rebuild both binaries and update `libft8.version.txt`.

## Accepted

- XC-round rows: named by tier, round `4`. It is what the engine reports and it tells those rows from the residual rounds.
- **D4 was wrong (mine).** `ConfigOverlay.Merge` recurses into objects, so a stored `pathLog: false` survives a save. No `settings.js` change; `PathLogApiTests` proves it.
- `shown` rows written inside `AllTxtWriter`; withheld rows after the cycle's last batch; one warning per failed append; invariant formats shared with ALL.TXT.
- Test 3.1 through the pump with constructed rows.

Re-review of `6cbcc4d6`: both fixes as asked, the new test fails on the old binary (Developer's report), committed binary SHA-256 values match the report. `pre_merge_check` follows on the merged head.
