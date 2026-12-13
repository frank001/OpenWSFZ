### Audio-setup sampler (#194)

- **Sampler output: OK** — coverage 100.0 % of 36590 s (heartbeats with no gap over 70 s; max gap 60.7 s; PARTIAL below 98 %).
- Worker crashes: **0**; restarts: **0**.
- First (cold) sample 697.7 ms; warm sample max 131.7 ms.
- Setup changes logged: **33**; `unverified_start_diff` (excluded from the join): 1.
- `VBVMR_IsParametersDirty`: 7262 calls, 1 returned non-zero, longest loop 2 calls.
- Scan join window: detected_utc in [S-30 s, S+40 s].
- Scan-flagged slots joined: not yet computed (run `summarize.py <jsonl> --flagged <flagged_slots.csv>` after the scan).
- Teardown: return code 0, force-killed False, pidfile removed True, orphans found [].
