# Developer task: `build_linux.sh` refuses a library that needs too new a glibc

**From:** QA, 2026-12-05. **Authorised by:** the Captain ("do all three").

## Context

`libft8.so` built in the default WSL distro (then `gentoo-build`, glibc 2.43) does not load on WSL Debian or
Ubuntu 24.04. It happened on 2026-11-29 (`6ea8537b`) and again today (`f0d5f6bc`, #328). The floor is 2.39, named once
in `tools/check_glibc_floor.py` (`GLIBC_FLOOR`). The WSL default is now Debian and `pre_merge_check` gets a gate; this
task protects the build step itself.

## Branch

`fix/build-linux-glibc-ceiling`, from `qa/glibc-guard` (local; `main` `39b4fe99` + QA's gate + this file). Commit locally.
Do not push. **Not on the #328 branch.**

## Actions

1. In `native/ft8_lib_build/build_linux.sh`, after linking and **before** the `cp` into
   `src/OpenWSFZ.Ft8/Native/linux-x64/` (`build_linux.sh:80` at `39b4fe99`), read the highest `GLIBC_x.y` the new
   library needs and stop with a non-zero exit if it is above the floor. The message names the version found, the floor,
   and says to build with `wsl -d Debian`. The committed file stays untouched when it refuses.
   - Check the **output's** needed symbols, not the host's glibc: Debian's host glibc is 2.41 and its output needs 2.35.
   - `python3` may be absent in a distro; `objdump -T` comes with the toolchain. Do not name the floor a second time if
     you can read it from `check_glibc_floor.py`; if you cannot, say why.
2. Check that the CI step which runs this script (if any) still passes under this rule.
3. `native/ft8_lib_build` build notes (`src/OpenWSFZ.Ft8/Native/BUILD.md`): one line saying which distro to use.

## Acceptance criteria

- Show both outcomes: a Debian build succeeds; a `wsl -d gentoo-build` build is refused and leaves the committed `.so`
  byte-identical.
- **Do not commit a rebuilt `libft8.so`** or any other binary. `git diff --stat` shows only the script and the note.
- No version bump (build tooling); say so if a gate disagrees.

## Hand-back

Report to the QA session: commit SHA and the two outcomes.
