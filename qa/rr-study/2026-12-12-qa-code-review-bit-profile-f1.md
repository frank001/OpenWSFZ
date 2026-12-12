# QA review record: F1 harness (fade or noise burst), before the run (HK-039)

Reviewed-commit: 20cf2cc04a02242384d678c86c4d98089f348723

Verdict: APPROVED for the run.

QA's own code, re-read by its author; not an independent review. No `src/` or `native/` change. The definitions, thresholds (from decodable controls) and classes are in the script's header and were committed before the run. One choice differs from the ruling's wording: it compares the worst 15-symbol window with the rest of the signal, not single damaged symbols, because a symbol picked for being wrong looks weak by construction; non-bunched rows are run alongside to show what the window choice produces by itself.
