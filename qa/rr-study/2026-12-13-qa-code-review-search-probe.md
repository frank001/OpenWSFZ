# QA code review: SEARCH-PROBE script

Reviewed-commit: c4653b6697f3fe88294ef980a1c3547403bbc29d

Verdict: APPROVED

A self-review. File: `qa/rr-study/bit-metrics/bm_search.py`. Python only; calls the shipped library (pinned); no `src/` or `native/` change, no build.

Checked against ruling 2026-12-13-1143 §2:
- Arms base 140/10, CAP 256/10, THR 140/7, BOTH 256/7. Base and THR pass `max_candidates` 0, because an explicit 140 would also cut the residual rounds' cap from 200; with 256 that cap stays 200.
- Live flags plus the daemon's time budget (12,750 ms). Arms are interleaved cycle by cycle, one at a time.
- New = not published by the base arm and not in live ALL.TXT. Lost messages are counted too. Published = text filter passed, OSD-tier rows excluded and counted apart.
- Stage 2 runs only if an arm reaches about 30 new matched in Stage 1. THR stays at 7 unless the counts show it floods the cap.
- Output is counts only.
