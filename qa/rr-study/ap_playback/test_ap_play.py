"""Unit tests for ap_play.py: the schedule keeps the input order and leaves no empty slot (spec section 3.2)."""
import os
import sys
from datetime import datetime, timedelta, timezone

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import ap_play as P  # noqa: E402

FIRST = "261128_080645"


def _stamps(n, first=FIRST):
    t0 = P.stamp_to_dt(first)
    return [(t0 + timedelta(seconds=15 * i)).strftime(P.STAMP_FMT) for i in range(n)]


def test_constants_are_the_s6_ones():
    assert P.SLOT_S == 15 and P.BATCH_PLAYS == 20 and P.START_LEAD_S == 0.0
    assert P.OFFSET_TOLERANCE_S == 0.25 and P.FINAL_WAIT_S == 30.0


def test_schedule_keeps_input_order_not_shuffled():
    st = _stamps(400)
    sched = P.make_schedule(st)
    assert [s for (_n, _b, _o, s) in sched] == st                    # original order; s6_play would shuffle
    assert [n for (n, _b, _o, _s) in sched] == list(range(400))
    assert max(b for (_n, b, _o, _s) in sched) == 19                 # 400 / 20 batches
    assert all(o == n % 20 for (n, _b, o, _s) in sched)


def test_pilot_is_the_first_twelve_of_the_main_run():
    st = _stamps(400)
    assert P.select_stamps(st, FIRST, P.PILOT_COUNT) == st[:12]


def test_slot_boundaries_leave_no_empty_slot_across_batches():
    n = 400
    sched = P.make_schedule(_stamps(n))
    ideal = P.slot_boundaries(1_000_000.0, n)
    assert all(ideal[i + 1] - ideal[i] == 15 for i in range(n - 1))   # includes the 19 batch joins
    for bi in range(1, 20):                                           # the batch's first slot is exactly the previous batch's end
        first_of_batch = next(i for (i, b, _o, _s) in sched if b == bi)
        assert ideal[first_of_batch] == ideal[first_of_batch - 1] + 15


def test_source_gaps_are_found():
    st = _stamps(10)
    assert P.gaps(st) == []
    del st[5]
    assert P.gaps(st) == [4]


def test_select_stamps_errors():
    st = _stamps(5)
    for bad in (lambda: P.select_stamps(st, "261128_000000", 3), lambda: P.select_stamps(st, FIRST, 6)):
        try:
            bad()
        except ValueError:
            continue
        raise AssertionError("expected ValueError")


def test_batch_decision():
    assert P.batch_decision(100.0, 99.0, True) == "wait"
    assert P.batch_decision(100.0, 100.05, False) == "now"            # continuation, just after the audio ended: no idle slot
    assert P.batch_decision(100.0, 100.05, True) == "slip"            # the first batch must not be late
    assert P.batch_decision(100.0, 100.30, False) == "slip"           # beyond OFFSET_TOLERANCE_S


def test_dry_run_end_to_end_plays_every_slot_back_to_back(tmp_path):
    import json
    import subprocess
    wavdir = tmp_path / "wav"
    wavdir.mkdir()
    for s in _stamps(45):
        (wavdir / (s + ".wav")).write_bytes(b"x")
    logs = []
    for n in ("a", "b", "d"):
        p = tmp_path / (n + ".txt")
        p.write_text("")
        logs.append(str(p))
    out = tmp_path / "run"
    r = subprocess.run([sys.executable, os.path.join(HERE, "ap_play.py"), "--run-dir", str(out), "--wav-dir", str(wavdir), "--first", FIRST, "--count", "45",
                        "--wsjt-a-all-txt", logs[0], "--wsjt-b-all-txt", logs[1], "--owsfz-all-txt", logs[2], "--dry-run"],
                       capture_output=True, text=True)
    assert r.returncode in (0, 5), r.stdout + r.stderr                # 5 = V5 fail only because no ows_lib is pinned in the dry run
    rows = [json.loads(x) for x in open(out / "ap_playlog.jsonl", encoding="utf8")]
    plays = [x for x in rows if x["kind"] == "play"]
    assert [x["wav"] for x in plays] == _stamps(45)
    ts = [datetime.strptime(x["slot_stamp"], P.STAMP_FMT).replace(tzinfo=timezone.utc) for x in plays]
    assert all((ts[i + 1] - ts[i]).total_seconds() == 15 for i in range(44))
    assert json.load(open(out / "ap_validity.json"))["slips"] == 0
    assert [x["start_mode"] for x in rows if x["kind"] == "batch_plan"] == ["wait", "now", "now"]
