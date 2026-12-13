# QA review (HK-039): #328, Linux library rebuilt against an older glibc

Reviewed-commit: ef214bd5a8d83f6b6f9d768040e8d5c850f00c40
Verdict: APPROVED

## Why this commit exists

`f0d5f6bc` committed a `libft8.so` built in the default WSL distro, which is `gentoo-build`: it needs `GLIBC_2.43` and
does not load on WSL Debian (2.41) or Ubuntu 24.04. `pre_merge_check` on `6987b7be` failed its WSL gate on it
(`DllNotFoundException`). **QA's review of `f0d5f6bc` missed this**: it checked the library's hash, not what it needs.
A review of a committed `.so` now includes its highest `GLIBC_` symbol.

## Checked

- The commit changes only `src/OpenWSFZ.Ft8/Native/linux-x64/libft8.so` and `Native/win-x64/libft8.version.txt`.
  No source, test or Windows DLL change since `f0d5f6bc` (`git diff --stat -- src native tests`).
- Highest symbol version needed: `GLIBC_2.35`, as `main`'s `39b4fe99` library. Compiler string: Debian gcc 14.2.0.
- SHA-256 `.so` `379cd1f66419f424effa035826a724191df41b435bff02341f177396a6e1b85e`; DLL unchanged `9c7df0ba...`.
- Developer, WSL Debian: Ft8 614 passed, 1 skipped. QA's `pre_merge_check` on the final head is the independent run.

## Note

`native/ft8_lib_build/build_linux.sh` does not name a distro, so the same mistake can recur. A glibc ceiling check in
`pre_merge_check` or in that script is worth adding (CI tooling, not part of #328).
