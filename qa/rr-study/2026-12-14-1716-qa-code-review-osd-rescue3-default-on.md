# QA code review: OSD-RESCUE3 default ON

**Date:** 2026-12-14 17:16Z (`date -u`). **Reviewer:** QA.

Reviewed-commit: 1f10a6d7861e3099cf39f34a0984a8aa9b9e8eb5

Verdict: APPROVED

Read the whole diff `234a5331..1f10a6d7`. `decoder.osdRescueOrder3` defaults `true` in the constructor parameter and the
property; the decoder's own field stays `false` until the daemon sets the configured value. Tests cover the default, an
absent key and a missing `decoder` section (both `true`), and an explicit `false` through load, save and a
Settings-shaped POST. Documents and the OpenSpec change say default on. No native change: the only native-folder edit is
a header line in `libft8.version.txt`; shim 20260096 and `VERSION` 1.23 unchanged. The full suite is the Developer's
report; `pre_merge_check` follows.
