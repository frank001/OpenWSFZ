# Developer task: flaky waits (#332, #333, #330, #331, #326, #287)

**From:** QA, 2026-12-05. **To:** Developer. The Captain asked for the flakes to be worked through.

## Context

The post-merge `main` run 47443160202 (`537320c3`) failed on Windows only: two timeouts (#332, #333). Four older flakes
are open (#330, #331, #326, #287). All six are Windows CI timeouts. QA does not know why the runner stalls.

Five of the six wait through `Poll.UntilAsync` (`tests/OpenWSFZ.TestSupport/Poll.cs:63-79` at `537320c3`; line 77 is
the frame in the failing run's stack). Its loop is
`while (DateTime.UtcNow < deadline) { check; await Task.Delay(interval); }` followed by the throw. If the delay resumes
after the deadline, it throws **without checking again**, even if the condition is true by then.

- **Shown** for #332: the message reads "Expected value to be WaitReport but was WaitReport after 5.0s".
- **Likely, not shown,** for #333, #330, #331 and #326.
- **Does not apply** to #287, which uses its own `WaitAsync`.
- From reading the code, not run: `Poll.UntilAsync(() => true, timeout: TimeSpan.Zero)` throws today.

## Branch

`fix/flaky-waits`, from `qa/flaky-waits-1205` (local; `main` `537320c3` plus this file). Commit locally. Do not push.

## Actions

1. **Write the failing test first** in `tests/OpenWSFZ.TestSupport.Tests/PollTests.cs`: zero timeout, condition true,
   `UntilAsync` must return. Run it and confirm it fails before the fix. Add a second case that does not rest on the zero
   timeout: the condition is false while the deadline is open and true at the check made after it. It must be
   deterministic (no wall-clock luck, no new delay literal; Gate G10).
2. **Fix `Poll.UntilAsync`:** after the loop ends, evaluate the condition once more before throwing, and return if true.
   - The same `IOException` tolerance applies to that last evaluation (keep it as the inner exception if it throws).
   - Any other exception still propagates.
   - A condition that stays false still throws `TimeoutException` with the caller's message.
   - The typed wrappers need no change if they all go through `UntilAsync`; confirm that.
   - Update the XML doc comment to state the behaviour.
3. **#326** (`tests/OpenWSFZ.Daemon.Tests/CatPollingServiceTests.cs`, `SetPttAsync_ConcurrentWithPoll_NeverInterleaves`):
   remove the `timeout: TimeSpan.FromSeconds(2)` override so the wait uses the default. Do not add a poll-delay seam.
4. **#287** (`tests/OpenWSFZ.Audio.Tests/CaptureManagerTests.cs`, B19, `StartAsync_WhenSourceEndsNaturally_RaisesCaptureFailed`):
   raise `failureTcs.Task.WaitAsync` from 5 s to 15 s, as a named constant with a one-line comment naming #287.

## Not in scope

- No change under `src/` or `native/`. If you find a product cause for any of these, **stop and report it**. For #330,
  QA has not ruled out a link to the #327 change in `QsoAnswererService`.
- No retry, skip or quarantine (TESTING_STRATEGY §11 rule 2). Do not raise `Poll.DefaultTimeout`.
- The hand-written deadline loops in `Web.Tests` and `ExternalReportingServiceTests`: leave them.
- No local ASan, UBSan or fuzz runs.
- No version bump unless a gate requires one; say so if it does.

## Acceptance criteria (what QA checks)

1. The new tests fail on the unfixed helper and pass on the fixed one; give both results.
2. `git diff main -- src/ native/` is empty.
3. `OpenWSFZ.TestSupport.Tests`, `OpenWSFZ.Daemon.Tests` and `OpenWSFZ.Audio.Tests` pass in Release; quote the counts
   and any `--filter` used.
4. `python tools/check_test_delay_sync.py` passes.

## Hand-back

Report to the QA session: commit SHA, the results above, and anything you found that contradicts this file.

## References

Issues #287, #326, #330, #331, #332, #333. `TESTING_STRATEGY.md` §11. Commits end with the usual attribution line.
