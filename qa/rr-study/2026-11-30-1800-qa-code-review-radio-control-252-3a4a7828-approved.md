# QA code review (HK-039), delta re-review: #252 radio control step 1, Developer head `3a4a7828`

Reviewed-commit: 3a4a78286d84c9fcd1a62e603be4d88785cf3110
Verdict: APPROVED

**Base:** the first review (`qa/rr-study/2026-11-30-1700-qa-code-review-radio-control-252-f30989d7-returned.md`, `63e1de476457334e1de7c6447198110c55c92522`, RETURNED). The delta is 4 files, +75/-3.

- **RC1 fixed.** `RigctldConnection.RigControl.cs`: after an extra-command timeout (`ExchangeLineAsync` and `GetModeAsync`) `DiscardWireAsync` closes the transport and reconnects (500 ms bound), so a late reply is left on the dropped socket; a failed reconnect makes the next command fail and the existing link-loss path takes over. That is the behaviour the spec wants. Test `RigControlTests.Poll_LateReplyAfterTimeout_DoesNotCorruptNextRead` parks the fake's reply on a gate (no sleeps), releases it after the timeout, and asserts the next poll reads the frequency (14.074) and power (0.5), status Connected, no connection-lost line; the Developer showed it fails with the discard disabled.
- **SF1 fixed.** `RigctldSupervisor`: a port already known to be in use (same host:port) is probed every `PortProbeInterval` (5 s) on the supervisor's clock; a changed host or port probes at once. Test `Supervisor_PortInUse_ProbedEveryFiveSeconds`: 1 probe over 50 polls, 2 after advancing 5 s, on the fake clock.
- **Side effect noted, accepted:** on a slow rig every extra-command timeout now costs a reconnect to the local `rigctld`; that is cheap and local, and it is what a timeout means.
- **My own run** (clean detached worktree at `3a4a7828`, build 0 errors, `OPENWSFZ_RIGCTLD` set to Hamlib 4.7.2): Rig 55/55, Daemon 983 passed + 1 skipped (T4 Linux/macOS), Web 453/453, 0 failed.
- **Still open for QA, not Developer work:** `pre_merge_check` on the exact commit; the T4 Linux/macOS result from CI after the push; one real hard kill of a daemon with a live child and the walkthrough W1 to W4, on the Captain's go.
