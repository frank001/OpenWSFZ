### Audio-setup sampler (#194)

- **Sampler output: OK** — coverage 100.0 % of 43680 s (heartbeats with no gap over 70 s; max gap 60.7 s; PARTIAL below 98 %).
- Worker crashes: **0**; restarts: **0**.
- First (cold) sample 757.0 ms; warm sample max 156.2 ms.
- Setup changes logged: **108**; `unverified_start_diff` (excluded from the join): 0.
- `VBVMR_IsParametersDirty`: 8677 calls, 12 returned non-zero, longest loop 3 calls.
- Scan join window: detected_utc in [S-30 s, S+40 s].
- Scan-flagged slots joined: not yet computed (run `summarize.py <jsonl> --flagged <flagged_slots.csv>` after the scan).
- Teardown: return code 0, force-killed False, pidfile removed True, orphans found [].
