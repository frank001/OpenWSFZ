# QA review record: START-CUT replay tools, before the run (HK-039)

Reviewed-commit: bc68653765ff00dbd2742a3cbaa89421a9ed9dc2

Verdict: APPROVED for the replay.

QA's own tooling, re-read by its author; derived from the T1-ROUND0 harness and analysis. The only difference between the arms is `decoder.startCutRetry`. **One choice beyond the spec's words:** T1-ROUND0 is ON in both arms (today's default), although it did not exist on 12-05, so the result shows the effect on the decoder as it runs now. The build tree is a clean checkout of the reviewed product commit plus the 2-line scratch `StatsSink` patch, never committed.
