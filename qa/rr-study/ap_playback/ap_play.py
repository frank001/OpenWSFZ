"""AP-PLAYBACK playback step (QA tooling; spec docs/decoder-rebuild/spec-ap-playback.md section 3.2).

    python ap_play.py --run-dir <dir> --wav-dir <owsfz\\wav> --first 261128_080645 --count 400 --device "AUX Input" \\
        --wsjt-a-all-txt <p> --wsjt-b-all-txt <p> --owsfz-all-txt <p> --ows-lib <libft8> --config <config.json> \\
        --wsjtx-exe <p> [--wsjtx-b-exe <p>] [--dry-run]

What it does, in order (a failure stops the run; the exit code says which check failed):
  V1  every WAV of the list exists, is 12 kHz mono 16-bit 180,000 samples, and the stamps are CONSECUTIVE 15 s slots (no gap in the source)
  V5  (start) SHA-256 of the native library, config, and both WSJT-X executables
  V3  warm-up: one synthetic Q-prefix cycle; EACH of the three ALL.TXT (A, B, daemon) must gain >= 1 line stamped with that slot (3 attempts)
  plays  ONE trial, the files IN THEIR ORIGINAL ORDER, one per 15 s slot, consecutive slots, sound started AT the slot boundary.
         Batches of BATCH_PLAYS slots, each ONE continuous buffer (the s6_play mechanism; a long buffer once made both appraisers hallucinate).
         Difference from s6_play: NO idle slot between batches. The next batch is started the moment the previous one ends (it is rendered
         while the previous plays), because the cross-cycle stage (OpenWSFZ) and a7 (WSJT-X) both use the cycle before, and an empty slot every
         20 cycles would switch them off unevenly. A start later than OFFSET_TOLERANCE_S counts as a slip, and the run reports it.
  V5  (end) the same hashes again
Writes <run-dir>/ap_playlog.jsonl, ap_wavlist.json, ap_pins.json, ap_window.json, ap_validity.json. Stdout carries counts only (NFR-021).
"""
from __future__ import annotations

import argparse
import json
import os
import sys
import time
from datetime import datetime, timedelta, timezone

HERE = os.path.dirname(os.path.abspath(__file__))
RR = os.path.dirname(HERE)
S6 = os.path.join(RR, "s6")
for p in (HERE, RR, S6):
    if p not in sys.path:
        sys.path.insert(0, p)

import s6_design as D  # noqa: E402
import s6_play as S  # noqa: E402

SLOT_S = S.SLOT_S
BATCH_PLAYS = S.BATCH_PLAYS
PREWARM_S = S.PREWARM_S
START_LEAD_S = S.START_LEAD_S
OFFSET_TOLERANCE_S = S.OFFSET_TOLERANCE_S
FINAL_WAIT_S = S.FINAL_WAIT_S
WARMUP_SETTLE_S = S.WARMUP_SETTLE_S
WARMUP_ATTEMPTS = S.WARMUP_ATTEMPTS
LEAD_S = S.LEAD_S
STAMP_FMT = "%y%m%d_%H%M%S"
EXIT_V1, EXIT_V3, EXIT_V5, EXIT_V2 = 2, 4, 5, 7
PILOT_COUNT = 12


def stamp_to_dt(stamp: str) -> datetime:
    return datetime.strptime(stamp, STAMP_FMT).replace(tzinfo=timezone.utc)


def select_stamps(all_stamps: list, first: str, count: int) -> list:
    """The `count` source stamps from `first` on, in the SOURCE order (sorted by time). Raises if `first` is absent or too few remain."""
    ordered = sorted(all_stamps)
    if first not in ordered:
        raise ValueError("first stamp %s is not in the WAV folder" % first)
    i = ordered.index(first)
    out = ordered[i:i + count]
    if len(out) != count:
        raise ValueError("only %d stamps from %s on, wanted %d" % (len(out), first, count))
    return out


def gaps(stamps: list) -> list:
    """Indexes i where stamps[i+1] is not exactly one slot after stamps[i] (a hole in the source: the run would not be consecutive)."""
    return [i for i in range(len(stamps) - 1)
            if stamp_to_dt(stamps[i + 1]) - stamp_to_dt(stamps[i]) != timedelta(seconds=SLOT_S)]


def make_schedule(stamps: list, batch_plays: int = BATCH_PLAYS) -> list:
    """[(play_index, batch, order_in_batch, stamp), ...]: every stamp once, IN THE GIVEN ORDER (no shuffle), batches back to back."""
    return [(n, n // batch_plays, n % batch_plays, s) for n, s in enumerate(stamps)]


def slot_boundaries(first_boundary: float, n_plays: int) -> list:
    """The ideal boundary of every play: consecutive 15 s slots, none left empty."""
    return [first_boundary + i * SLOT_S for i in range(n_plays)]


def batch_decision(ideal_start: float, now_ts: float, first_batch: bool) -> str:
    """How batch k is started. 'wait': start at the boundary. 'now': a continuation batch whose boundary has just passed by no more than
    the tolerance (sd.wait returns just after the audio's last sample): play at once, leaving no empty slot. 'slip': later than that."""
    if now_ts <= ideal_start:
        return "wait"
    if not first_batch and now_ts - ideal_start <= OFFSET_TOLERANCE_S:
        return "now"
    return "slip"


def sha_list(paths: list) -> dict:
    return {os.path.basename(p): D.sha256_file(p) for p in paths}


def pins(a) -> dict:
    d = S.pins(a)
    d["wsjtx_b_exe"] = a.wsjtx_b_exe
    d["wsjtx_b_exe_sha256"] = S.sha_or_none(a.wsjtx_b_exe)
    return d


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--run-dir", required=True)
    ap.add_argument("--wav-dir", required=True)
    ap.add_argument("--first", required=True, help="stamp of the first cycle, e.g. 261128_080645")
    ap.add_argument("--count", type=int, default=400)
    ap.add_argument("--device", default="AUX Input")
    ap.add_argument("--wsjt-a-all-txt", required=True)
    ap.add_argument("--wsjt-b-all-txt", required=True)
    ap.add_argument("--owsfz-all-txt", required=True)
    ap.add_argument("--ows-lib", default=None)
    ap.add_argument("--config", default=None)
    ap.add_argument("--wsjtx-exe", default=None)
    ap.add_argument("--wsjtx-b-exe", default=None)
    ap.add_argument("--dry-run", action="store_true", help="no sound, no waiting: a fake clock (tests and desk checks only)")
    a = ap.parse_args()

    os.makedirs(a.run_dir, exist_ok=True)
    validity: dict = {"count": a.count, "first": a.first}

    def save_validity(code: int, note: str = "") -> None:
        validity["exit_code"], validity["note"] = code, note
        with open(os.path.join(a.run_dir, "ap_validity.json"), "w", encoding="utf8", newline="\n") as fh:
            json.dump(validity, fh, indent=1)

    # --- V1
    names = [f[:-4] for f in os.listdir(a.wav_dir) if f.lower().endswith(".wav")]
    problems: list = []
    try:
        stamps = select_stamps(names, a.first, a.count)
    except ValueError as e:
        stamps, problems = [], [str(e)]
    if stamps:
        problems += ["hole in the source after %s" % stamps[i] for i in gaps(stamps)]
        paths = [os.path.join(a.wav_dir, s + ".wav") for s in stamps]
        if not a.dry_run:
            for p in paths:
                try:
                    if D.read_wav_int16(p).size != D.CYCLE_SAMPLES:
                        problems.append("length " + os.path.basename(p))
                except ValueError as e:
                    problems.append(str(e))
    validity["V1"] = {"result": "PASS" if not problems else "FAIL", "problems": problems[:10]}
    if problems:
        print("V1 FAIL: %d problems" % len(problems), flush=True)
        save_validity(EXIT_V1, "source list")
        sys.exit(EXIT_V1)
    with open(os.path.join(a.run_dir, "ap_wavlist.json"), "w", encoding="utf8", newline="\n") as fh:
        json.dump({"first": stamps[0], "last": stamps[-1], "count": len(stamps), "order": "original (time order)", "sha256": sha_list(paths)}, fh, indent=1)
    print("V1 PASS; %d WAVs, %s .. %s, consecutive" % (len(stamps), stamps[0], stamps[-1]), flush=True)

    pins_start = pins(a)
    sd = dev = None
    if not a.dry_run:
        from harness import run_scenario as rs
        assert rs._CYCLE_PREWARM_S == PREWARM_S and rs._MAX_BATCH_TRIALS >= BATCH_PLAYS
        import sounddevice as sd  # noqa: F811
        dev = rs._select_device(a.device)

    clock = {"t": time.time()}

    def now() -> float:
        return clock["t"] if a.dry_run else time.time()

    def sleep_until(t: float) -> None:
        if a.dry_run:
            clock["t"] = max(clock["t"], t)
        else:
            d = t - time.time()
            if d > 0:
                time.sleep(d)

    def play(buf) -> float:
        started = now()
        if not a.dry_run:
            sd.play(buf, samplerate=D.PLAY_FS, device=dev, blocking=False)
        return started

    def wait_end(end_ts: float = 0.0) -> None:
        if a.dry_run:
            clock["t"] = max(clock["t"], end_ts + 0.05)
        else:
            sd.wait()

    # --- V3 warm-up: each of the three logs must show the synthetic cycle
    from harness.warmup import _render_warmup_cycle  # noqa: E402
    warm = _render_warmup_cycle() if not a.dry_run else None
    logs = {"A": a.wsjt_a_all_txt, "B": a.wsjt_b_all_txt, "daemon": a.owsfz_all_txt}
    warm_rows, v3_ok, next_b = [], False, S.next_boundary(now() + LEAD_S)
    for attempt in range(1, WARMUP_ATTEMPTS + 1):
        pos = {k: S.file_size(v) for k, v in logs.items()}
        b = next_b
        sleep_until(b - PREWARM_S)
        sleep_until(b - START_LEAD_S)
        started = play(warm)
        wait_end(b + SLOT_S)
        stamp = S.slot_stamp(b)
        sleep_until(b + SLOT_S + WARMUP_SETTLE_S)
        got = {k: (1 if a.dry_run else S.lines_for_slot(logs[k], pos[k], stamp)) for k in logs}
        warm_rows.append({"kind": "warmup", "attempt": attempt, "boundary_utc": S.iso(b), "slot_stamp": stamp, "offset_s": round(started - b, 3), "lines": got})
        print("warm-up attempt %d slot %s: A %d, B %d, daemon %d line(s)" % (attempt, stamp, got["A"], got["B"], got["daemon"]), flush=True)
        next_b = S.next_boundary(now() + 1)
        if all(v >= 1 for v in got.values()):
            v3_ok = True
            break
    validity["V1_warmup"] = {"result": "PASS" if v3_ok else "FAIL", "attempts": warm_rows}
    if not v3_ok:
        print("V1 (warm-up) FAIL: a listener did not decode the warm-up cycle; the run stops", flush=True)
        save_validity(EXIT_V3, "warm-up")
        sys.exit(EXIT_V3)

    # --- plays
    sched = make_schedule(stamps)
    batches = [sched[i:i + BATCH_PLAYS] for i in range(0, len(sched), BATCH_PLAYS)]
    fh = open(os.path.join(a.run_dir, "ap_playlog.jsonl"), "w", encoding="utf8", newline="\n")
    for w in warm_rows:
        fh.write(json.dumps(w) + "\n")
    fh.flush()

    def render_batch(batch):
        if a.dry_run:
            return None
        import numpy as np
        return np.concatenate([D.render_48k(D.read_wav_int16(os.path.join(a.wav_dir, st + ".wav")))[0] for (_n, _b, _o, st) in batch])

    first_b = S.next_boundary(now() + 20)
    ideal = slot_boundaries(first_b, len(sched))
    buf = render_batch(batches[0])
    slips = 0
    last_start_ideal = first_b
    for bi, batch in enumerate(batches):
        want = ideal[batch[0][0]]
        mode = batch_decision(want, now(), bi == 0)
        if mode == "slip":
            # not recoverable without an empty slot; move to the next free boundary, count it, and the run is reported as not clean
            while want - PREWARM_S <= now():
                want += SLOT_S
            slips += 1
            ideal = [x + (want - ideal[batch[0][0]]) if i >= batch[0][0] else x for i, x in enumerate(ideal)]
            mode = "wait"
        if mode == "wait":
            sleep_until(want - PREWARM_S)
            sleep_until(want - START_LEAD_S)
        fh.write(json.dumps({"kind": "batch_plan", "batch": bi, "first_slot": S.slot_stamp(want), "slots": len(batch), "start_mode": mode}) + "\n")
        fh.flush()
        started = play(buf)
        nxt = render_batch(batches[bi + 1]) if bi + 1 < len(batches) else None
        end_ts = want + len(batch) * SLOT_S
        wait_end(end_ts)
        for j, (n, _b, o, st) in enumerate(batch):
            bj = want + j * SLOT_S
            fh.write(json.dumps({"kind": "play", "play_index": n, "batch": bi, "order": o, "wav": st, "boundary_utc": S.iso(bj),
                                 "slot_stamp": S.slot_stamp(bj), "offset_s": round(started - want, 3), "slips_so_far": slips}) + "\n")
        fh.flush()
        print("batch %d/%d done: plays %d-%d, first slot %s, start %s %+.3f s" % (bi + 1, len(batches), batch[0][0] + 1, batch[-1][0] + 1,
                                                                                S.slot_stamp(want), mode, started - want), flush=True)
        last_start_ideal = want + (len(batch) - 1) * SLOT_S
        buf = nxt
    fh.close()
    sleep_until(last_start_ideal + SLOT_S + FINAL_WAIT_S)

    pins_end = pins(a)
    same = S.pin_identity(pins_start) == S.pin_identity(pins_end) and pins_start["ows_lib_sha256"] is not None
    validity["V5"] = {"result": "PASS" if same else "FAIL", "start": pins_start, "end": pins_end}
    validity["slips"] = slips
    with open(os.path.join(a.run_dir, "ap_pins.json"), "w", encoding="utf8", newline="\n") as f2:
        json.dump({"start": pins_start, "end": pins_end}, f2, indent=1)
    with open(os.path.join(a.run_dir, "ap_window.json"), "w", encoding="utf8", newline="\n") as f3:
        json.dump({"first_warmup_slot": warm_rows[0]["slot_stamp"], "first_play_slot": S.slot_stamp(first_b), "last_play_slot": S.slot_stamp(last_start_ideal),
                   "plays": len(sched), "batches": len(batches), "slips": slips, "end_utc": S.iso(now())}, f3, indent=1)
    ok = same and slips == 0
    save_validity(0 if ok else (EXIT_V5 if not same else EXIT_V2))
    print("playback done: %d plays, %d slip(s); V5 %s" % (len(sched), slips, validity["V5"]["result"]), flush=True)
    sys.exit(0 if ok else (EXIT_V5 if not same else EXIT_V2))


if __name__ == "__main__":
    main()
