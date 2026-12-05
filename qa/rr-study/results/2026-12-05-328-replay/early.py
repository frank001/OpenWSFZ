"""#328: the repeated early row. Numbers only (HK-037): times, DT, frequency, parity; never the text."""
import csv, sys
from collections import defaultdict
from datetime import datetime

base = sys.argv[1]


def load(arm):
    return list(csv.DictReader(open(f"{base}/{arm}-rows.csv")))


new, old = load("new"), load("old")
had = {(r["stamp"], r["textSha"]) for r in old}
target = {r["textSha"] for r in new if float(r["dt"]) < -1.44 and (r["stamp"], r["textSha"]) not in had}
print(f"all new-build rows earlier than -1.6 s: {sum(float(r['dt']) < -1.44 for r in new)}; distinct texts among the new-only ones: {len(target)}")
assert len(target) == 1
t = target.pop()
rows = [r for r in new if r["textSha"] == t]
times = [datetime.strptime(r["stamp"], "%y%m%d_%H%M%S") for r in rows]
phase = defaultdict(int)
for x in times:
    phase[x.second % 30] += 1
print(f"new build: {len(rows)} rows of this text, {times[0]:%H:%M:%S} to {times[-1]:%H:%M:%S}; slot phase (second mod 30): {dict(phase)}")
print(f"  gaps between them, seconds: {[int((b - a).total_seconds()) for a, b in zip(times, times[1:])]}")
print(f"  DT values {sorted({r['dt'] for r in rows})}; freq Hz {sorted({int(r['freqHz']) for r in rows})}; batches {sorted({r['batch'] for r in rows})}")
print(f"old build: {sum(r['textSha'] == t for r in old)} rows of this text")
f = int(rows[0]["freqHz"])
near = [r for r in new if abs(int(r["freqHz"]) - f) <= 10 and r["textSha"] != t]
print(f"other texts within 10 Hz in the new build: {len(near)} rows, {len({r['textSha'] for r in near})} distinct")
