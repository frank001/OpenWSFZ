### Audio-setup sampler (#194)

- **Sampler output: OK** — coverage 100.0 % of 34069 s (heartbeats with no gap over 70 s; max gap 60.6 s; PARTIAL below 98 %).
- Worker crashes: **0**; restarts: **0**.
- First (cold) sample 705.2 ms; warm sample max 129.8 ms.
- Setup changes logged: **97**; `unverified_start_diff` (excluded from the join): 1.
- `VBVMR_IsParametersDirty`: 6764 calls, 7 returned non-zero, longest loop 3 calls.
- Scan join window: detected_utc in [S-30 s, S+40 s].
- Scan-flagged slots joined: not yet computed (run `summarize.py <jsonl> --flagged <flagged_slots.csv>` after the scan).
- Teardown: return code 0, force-killed False, pidfile removed True, orphans found [].
