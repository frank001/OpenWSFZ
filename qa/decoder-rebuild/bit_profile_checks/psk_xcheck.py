import json, glob, collections, datetime as D, sys
sys.path.insert(0, r"D:\Projects\claude\OpenWSFZ\worktrees\qa\qa\endurance")
import anova_common as AC
C = r"D:\Projects\claude\OpenWSFZ\artefacts\20261211_2352_endurance_run"
rows = [json.loads(l) for l in open(C + r"\psk_reports.jsonl", encoding="utf-8")]
lo = D.datetime(2026,12,11,23,52,16,tzinfo=D.timezone.utc).timestamp()
hi = D.datetime(2026,12,12,9,59,57,tzinfo=D.timezone.utc).timestamp()
print("record keys:", sorted(rows[0].keys()))
t = lambda r: float(r["flowStartSeconds"])
win = [r for r in rows if lo <= t(r) <= hi]
print("reports held", len(rows), "in window", len(win), "before", sum(t(r) < lo for r in rows), "after", sum(t(r) > hi for r in rows))
g = glob.glob(C + r"-gathered\owsfz\ALL.TXT") or glob.glob(C + r"\ALL.TXT")
dec = AC.parse_all_txt(g[0])
ep = lambda ts: D.datetime.strptime(ts, "%y%m%d_%H%M%S").replace(tzinfo=D.timezone.utc).timestamp()
by = collections.defaultdict(list)
calls = set()
for r in dec:
    e = ep(r["ts"])
    for tok in r["message"].split():
        k = tok.strip("<>").upper()
        by[k].append(e); calls.add(k)
have = [r for r in win if str(r.get("senderCallsign", "")).upper() in by]
near = [r for r in have if min(abs(t(r) - e) for e in by[str(r["senderCallsign"]).upper()]) <= 30]
print("decode rows in the run ALL.TXT", len(dec))
print("window reports whose sender is in our log", len(have), "of", len(win), "; within 30 s of a decode", len(near))
print("distinct senders reported", len({str(r.get("senderCallsign","")).upper() for r in win}))
