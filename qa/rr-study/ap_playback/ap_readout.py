"""AP-PLAYBACK read-out R0..R7 (spec section 5). Counts only on stdout / JSON (NFR-021, HK-037): message text exists only inside this process as set keys.

    python ap_readout.py --run-dir <main run dir> --a <ALL.TXT A> --b <ALL.TXT B> --d <daemon ALL.TXT> --live <live WSJT-X ALL.TXT of the night>
                         --nc <nc.tsv of the harness replay of NB on the daemon's build> --out <json>

Keys: (original cycle stamp, normalize_hash_tokens(text)), one-to-one by multiset; the AP mark (a1..a7, '?') of a WSJT-X line is stripped for the key and kept separately.
A play slot's lines are mapped to the ORIGINAL cycle by the play log. Types by first token: CQ / MyCall / other (the station call read from the untracked station config).
"""
from __future__ import annotations

import argparse
import collections
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
sys.path.insert(0, os.path.dirname(os.path.dirname(HERE)))
sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(HERE)), "endurance"))
import anova_common as ac  # noqa: E402
from ap_check import load_playlog  # noqa: E402
from ap_step0a import stage  # noqa: E402
from ap_step0b import mtype, mycall  # noqa: E402

AP_TOKEN = re.compile(r"^a[1-7]$")
TYPES = ("CQ", "MyCall", "other")


def rows(path: str, slot_to_orig: dict) -> list:
    """[(orig_stamp, key_text, mark)] for the lines stamped with a played slot."""
    out = []
    for r in ac.parse_all_txt(path):
        o = slot_to_orig.get(r["ts"])
        if o is None:
            continue
        toks = r["message"].split()
        mark = ""
        if toks and (AP_TOKEN.match(toks[-1]) or toks[-1] == "?"):
            mark = toks[-1]
            toks = toks[:-1]
        out.append((o, ac.normalize_hash_tokens(" ".join(toks)), mark))
    return out


def ms(rs: list) -> collections.Counter:
    return collections.Counter((o, t) for o, t, _m in rs)


def by_type(c: collections.Counter, my: str) -> dict:
    d = collections.Counter()
    for (_o, t), n in c.items():
        d[mtype(t, my)] += n
    return {"total": sum(d.values()), **{x: d.get(x, 0) for x in TYPES}}


def main() -> None:
    ap = argparse.ArgumentParser()
    for k in ("run-dir", "a", "b", "d", "live", "nc", "out"):
        ap.add_argument("--" + k, required=True)
    a = ap.parse_args()
    my = mycall()
    warm, plays = load_playlog(a.run_dir)
    slot_to_orig = {p["slot_stamp"]: p["wav"] for p in plays}
    orig = set(slot_to_orig.values())
    RA, RB, RD = rows(a.a, slot_to_orig), rows(a.b, slot_to_orig), rows(a.d, slot_to_orig)
    A, B, D = ms(RA), ms(RB), ms(RD)
    live = collections.Counter((r["ts"], ac.normalize_hash_tokens(r["message"])) for r in ac.parse_all_txt(a.live) if r["ts"] in orig)
    res: dict = {"plays": len(plays), "decodes": {"A": sum(A.values()), "B": sum(B.values()), "daemon": sum(D.values()), "live": sum(live.values())}}
    # R0 instrument floor
    a_only_vs_b = A - B
    res["R0"] = {"A_only_vs_B": sum(a_only_vs_b.values()), "share_of_A": round(sum(a_only_vs_b.values()) / max(1, sum(A.values())), 5), "by_type": by_type(a_only_vs_b, my)}
    # R1 G
    G = B - A
    res["R1"] = {"G": sum(G.values()), "G_share_of_A": round(sum(G.values()) / max(1, sum(A.values())), 5), "by_type": by_type(G, my)}
    marks_of_g = collections.Counter(m or "none" for o, t, m in RB if G[(o, t)] > 0)
    res["R1"]["marks_of_B_lines_whose_key_is_B_only"] = dict(sorted(marks_of_g.items()))
    # R3 / R4 marks
    mb, ma = collections.Counter(m or "none" for _o, _t, m in RB), collections.Counter(m or "none" for _o, _t, m in RA)
    res["R4"] = {"B_marks": dict(sorted(mb.items())), "A_marks": dict(sorted(ma.items())), "a7_in_A": ma.get("a7", 0), "a7_in_B": mb.get("a7", 0)}
    q = [(o, t) for o, t, m in RB if m == "?"]
    qd = sum(1 for k in q if D[k] > 0)
    res["R3"] = {"B_question_marked": len(q), "of_which_daemon_also_decodes": qd,
                 "B_ap_marked_total": sum(v for k, v in mb.items() if k not in ("none",)), "B_ap_marked_in_daemon": sum(1 for o, t, m in RB if m and D[(o, t)] > 0)}
    # R2 C: daemon decodes not in A but in B; by type and stage
    harness: dict = {}
    nrow = 0
    for line in open(a.nc, encoding="utf8"):
        t = line.rstrip("\n").split("\t")
        key = (t[0], ac.normalize_hash_tokens(t[10].strip()))
        harness.setdefault(key, stage(int(t[1]), int(t[9]), int(t[11]) if len(t) > 11 and t[11].strip() else 0))
        nrow += 1
    D_not_A = D - A
    C = D_not_A & B
    res["R2"] = {"ows_only_vs_A": sum(D_not_A.values()), "of_which_in_B (C)": sum(C.values()), "by_type": {x: {"ows_only_vs_A": by_type(D_not_A, my)[x], "in_B": by_type(C, my)[x]} for x in TYPES}}
    st_o, st_c = collections.Counter(), collections.Counter()
    nojoin = 0
    for k, n in D_not_A.items():
        s = harness.get(k)
        if s is None:
            nojoin += n
            s = "no harness row"
        st_o[s] += n
        st_c[s] += C.get(k, 0)
    res["R2"]["by_stage"] = {s: {"ows_only_vs_A": st_o[s], "in_B": st_c[s]} for s in sorted(st_o)}
    # join report (4.3)
    dkeys = set(D)
    hkeys = {k for k in harness if k[0] in orig}
    res["join"] = {"daemon_decodes_without_harness_row": sum(n for k, n in D.items() if k not in harness), "daemon_decodes": sum(D.values()),
                   "harness_rows_without_daemon_decode": sum(1 for k in hkeys if k not in dkeys), "harness_rows": len(hkeys),
                   "share_daemon_joined": round(1 - sum(n for k, n in D.items() if k not in harness) / max(1, sum(D.values())), 4),
                   "share_harness_joined": round(1 - sum(1 for k in hkeys if k not in dkeys) / max(1, len(hkeys)), 4)}
    # R5 chain check
    both = sum((A & live).values())
    res["R5"] = {"A": sum(A.values()), "live": sum(live.values()), "matched": both, "live_only": sum(live.values()) - both, "A_only": sum(A.values()) - both,
                 "live_only_share_of_live": round((sum(live.values()) - both) / max(1, sum(live.values())), 4), "flag_over_5pct": (sum(live.values()) - both) / max(1, sum(live.values())) > 0.05}
    # R6 shares
    M, W = sum((D & A).values()), sum(A.values())
    Mb, Wb = sum((D & B).values()), sum(B.values())
    Cn, Gn = sum(C.values()), sum(G.values())
    res["R6"] = {"M": M, "W_A": W, "M_over_W": round(M / max(1, W), 4), "daemon_in_B": Mb, "W_B": Wb, "share_vs_B": round(Mb / max(1, Wb), 4),
                 "M_plus_C_over_W_plus_G": round((M + Cn) / max(1, W + Gn), 4), "C": Cn, "G": Gn, "C_over_G": round(Cn / max(1, Gn), 4), "C_over_G_ge_M_over_W": (Cn / max(1, Gn)) >= (M / max(1, W))}
    # R7 validity
    val = json.load(open(os.path.join(a.run_dir, "ap_validity.json"), encoding="utf8"))
    res["R7"] = {"exit_code": val.get("exit_code"), "slips": val.get("slips"), "V5": val.get("V5", {}).get("result"), "warmup_attempts": len(warm), "plays": len(plays)}
    print(json.dumps(res, indent=1))
    json.dump(res, open(a.out, "w", encoding="utf8", newline="\n"), indent=1)


if __name__ == "__main__":
    main()
