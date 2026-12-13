# QA review (HK-039): `build_linux.sh` refuses a library above the glibc floor

Reviewed-commit: 09706370fa4f68b9507dbccede989e651fa7ba3f
Verdict: APPROVED

Task `dev-tasks/2026-12-05-build-linux-glibc-ceiling.md`; base `a25cdf97` (`main` `39b4fe99` + QA's `pre_merge_check` gate).

- Changes `native/ft8_lib_build/build_linux.sh` and `Native/BUILD.md` only; no binary.
- The check reads the new library's needed symbols, after linking and before the copy into `src/`; every failure to read
  (floor, `objdump`, symbol list) exits non-zero.
- `sort -V` comparison: at or below the floor passes, above it is refused.
- The floor is read from `tools/check_glibc_floor.py` (2.39), so it is named once.
- Developer's outcomes: `gentoo-build` refused (needs 2.43), committed `.so` byte-identical; `Debian` passes (needs 2.35).
  The three unreadable-input paths were not exercised. QA's own run of the refusal is owed before the push.
