# QA review (HK-039): serial CAT sends no carriage return (spec section 10)

Reviewed-commit: a313f6fc005c7ba3e11b3980c56c9dbb94ada808
Verdict: APPROVED

Range `d45bb0e8..a313f6fc`. Cause: the live failure of `31f10b78` and QA's read-only byte probe (spec section 10).
The earlier approval of `a3714a31` missed both defects fixed here: the carriage return (QA's (k) review endorsed it)
and the missing logger on the production connection.

## Result

- No command carries a carriage return. The key path (K1) is unchanged.
- A lone `?` or empty reply is skipped within one 500 ms deadline and confirms nothing.
- The release retries the unkey once on anything unusable, then reports "may still be transmitting"; reads never throw.
- `CreateConnection` passes the logger factory.
- The scripted radio now reproduces the probe's behaviour (a carriage return loses the next command).
- Accepted differences: a radio that only answers `?` now reads as no reply; `PttOutcome.Unverified` removed.

## Not covered

- Not yet run against the radio. The serial set commands `TX1;` and `TX0;` have never been sent to it.
- The live read-and-unkey check of spec section 10 follows on the updated station build.
