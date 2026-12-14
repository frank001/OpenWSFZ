#!/usr/bin/env python3
"""DEEP-OSD (Architect spec 2026-12-14-1533): order-3 OSD behind the shipped OSD-SEEN gate, on GATE-WIDE's night 20261212_2351. Desk only.

  python deep_osd.py checks              # V-O2 (desk order 2 = native), rescue-path equality, V-NEG; a failure stops
  python deep_osd.py run   [--workers W] # O0 + order 2 and 3 at every P-STRONG and P-WEAK position
  python deep_osd.py report              # reproduces GATE-WIDE's figures first, then the gate, the arms and the line

Arms: S3 = OSD-RESCUE's path (amp LLRs, start variants 0/4/.../20, BP, then OSD, first word) with order 3, at P-STRONG; W3 = order-3 OSD on tier B's V3 LLRs at
P-WEAK. Baselines S2 / W2 = GATE-WIDE's own order-2 words (words.jsonl). The desk OSD also runs order 2 everywhere and is compared with them.
The shipped library is the v1.19 one GATE-WIDE pinned (75c07885), recovered from git into _qa-scratch/deep-osd. No build, no replay, no src/ or native/ change.
HK-037 / NFR-021: texts only under _qa-scratch; stdout and the committed JSON carry counts.
"""
from __future__ import annotations

import argparse
import collections
import ctypes as C
import json
import os
import random
import sys
import time
from concurrent.futures import ProcessPoolExecutor

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import gate_wide as G  # noqa: E402
import osd_desk  # noqa: E402

R, S, CC, BP, BPR, GR = G.R, G.S, G.CC, G.BP, G.BPR, G.GR
OUT = r"D:\Projects\claude\_qa-scratch\deep-osd"
S.SHIPPED = os.path.join(OUT, "libft8-v119.dll")        # the same bytes as GATE-WIDE's pin (S.SHIPPED_PIN asserts it); _run-main has moved on to v1.22
assert S.SHIPPED_PIN.startswith("75c07885")
STARTS = (0, 4, 8, 12, 16, 20)                          # FTZ_OSD_START_STEP / _MAX
SEED = 20261214
N_CHECK, N_NEG = 500, 200
BAR_PP, BAR_RATIO = G.BAR_PP, G.BAR_RATIO
TRIPLES = np.array([(i, j, k) for i in range(91) for j in range(i + 1, 91) for k in range(j + 1, 91)], dtype=np.int16).T
assert TRIPLES.shape == (3, 121485)


# ------------------------------------------------------------------------------------------------------------------ the desk OSD, orders <= 2 and <= 3
class Deep(osd_desk.Code):
    def search(self, llr, max_order):
        """-> {2: best codeword of order <= 2 or None, 3: of order <= 3 (only if max_order == 3)}, pivots. The rule of ftz_osd.c."""
        llr = np.asarray(llr, dtype=np.float32)
        mag = np.abs(llr)
        rows, syn, piv = self.reduce(np.argsort(-mag, kind="stable").tolist())
        hard = llr > 0
        mag64 = mag.astype(np.float64)
        c0, s0 = 0, 0
        for i, col in enumerate(piv):
            if hard[col]:
                c0 ^= rows[i]
                s0 ^= syn[i]
        s = np.array(syn, dtype=np.uint16)
        s0 = np.uint16(s0)

        def pick(words, best):
            for w in words:
                if w == 0:
                    continue
                c = np.unpackbits(np.frombuffer(w.to_bytes(22, "little"), dtype=np.uint8), bitorder="little")[:174]
                d = float(mag64[c.astype(bool) != hard].sum())
                if best is None or d < best[0]:
                    best = (d, c)
            return best

        first = ([c0] if s0 == 0 else []) + [c0 ^ rows[i] for i in np.flatnonzero(s == s0)]
        best = pick(first, None)
        hit = np.flatnonzero((s[self.a] ^ s[self.b]) == s0)
        best = pick([c0 ^ rows[self.a[h]] ^ rows[self.b[h]] for h in hit], best)
        out = {2: None if best is None else best[1]}
        if max_order == 3:
            a, b, c = TRIPLES
            hit = np.flatnonzero((s.take(a) ^ s.take(b) ^ s.take(c)) == s0)
            best3 = pick([c0 ^ rows[a[h]] ^ rows[b[h]] ^ rows[c[h]] for h in hit], best)
            out[3] = None if best3 is None else best3[1]
        return out, piv


_DEEP = _GEN = None


def deep():
    global _DEEP, _GEN
    if _DEEP is None:
        _GEN = BP.load_generator()
        _DEEP = Deep(_GEN, BP.crc14)
    return _DEEP


def a91_of(word):
    """codeword bits -> the 12-byte a91 form GATE-WIDE stores (77 payload bits, CRC bits kept for unpack)."""
    return bytes(np.packbits(word[:91]).tolist())


def payload_of(a91):
    return a91[:9] + bytes([a91[9] & 0xF8]) + b"\0\0"


def bp_word(llr):
    """The rescue's tier-A step on one vector: guard, normalise to variance 24, BP + CRC. -> a91 payload form or None. (Checked against native in `checks`.)"""
    x = np.asarray(llr, dtype=np.float32)
    var = float(np.var(x.astype(np.float64)))
    if not np.isfinite(var) or var <= 0:
        return None
    a91 = S.bp(x * np.float32(np.sqrt(24.0 / var)))
    return None if a91 is None or not any(a91[:10]) else payload_of(a91)


def rescue(llr, max_order):
    """OSD-RESCUE's loop for order 2 and (if asked) order 3 in one pass. -> {order: (payload, start) or None}."""
    orders = (2, 3) if max_order == 3 else (2,)
    out = {o: None for o in orders}
    open_ = set(orders)
    for n in STARTS:
        cut = np.array(llr, dtype=np.float32)
        cut[:3 * n] = 0.0
        if not np.any(cut != cut[0]):
            continue
        p = bp_word(cut)
        if p is not None:
            for o in open_:
                out[o] = (p, n)
            break
        words, _piv = deep().search(cut, max(open_))
        for o in list(open_):
            if words.get(o) is not None:
                out[o] = (payload_of(a91_of(words[o])), n)
                open_.discard(o)
        if not open_:
            break
    return out


def native_osd_bits(llr):
    llr, p = G.fptr(llr)
    plain = (C.c_uint8 * 174)()
    return np.frombuffer(plain, dtype=np.uint8).copy() if G.shipped().ftz_test_osd(p, plain) == 1 else None


def native_rescue(llr):
    llr, p = G.fptr(llr)
    pay = (C.c_uint8 * 10)()
    n = G.shipped().ftz_test_osd_rescue(p, BP.BP_ITERS, pay)
    return None if n < 0 else (bytes(pay[:9]) + bytes([pay[9] & 0xF8]) + b"\0\0", n)


# ------------------------------------------------------------------------------------------------------------------ targets (O0, V-NEG)
def night_and_ours(probe):
    night = S.read_night()
    ours = {st: {S.norm(r["message"]) for r in night["ow"].get(st, [])} | {S.norm(r["m"]) for r in p["results"] if r["tier"] != G.TIER_OSD} for st, p in probe.items()}
    delta = json.load(open(os.path.join(G.BM_OUT, "run_info.json")))["delta_s"]
    return night, ours, delta


def target_of(ws_rows, ours_st, f, t, delta):
    """The nearest WSJT-X message within +-10 Hz / +-0.16 s that we did not publish this cycle, or None. The text stays with the caller."""
    near = [w for w in ws_rows if abs(w["freq_hz"] - f) <= G.HALF_HZ and abs(w["dt"] + delta - t) <= G.HALF_S and S.norm(w["message"]) not in ours_st]
    return min(near, key=lambda w: abs(w["freq_hz"] - f) / G.HALF_HZ + abs(w["dt"] + delta - t) / G.HALF_S)["message"] if near else None


def amp_llr(wf, f, t):
    return BPR.extract(wf, True, f, t)


def all_targets(probe):
    night, ours, delta = night_and_ours(probe)
    out = {"S": [], "W": []}
    for st in sorted(probe):
        weak, strong, _b6 = G.positions(probe[st])
        for pos, cands in (("W", weak), ("S", strong)):
            for f, t, _score in cands:
                m = target_of(night["ws"].get(st, []), ours[st], f, t, delta)
                if m is not None:
                    out[pos].append((st, f, t, m))
    return out, night


# ------------------------------------------------------------------------------------------------------------------ checks
def checks(a):
    os.makedirs(OUT, exist_ok=True)
    probe = G.load_probe()
    rnd = random.Random(SEED)
    strong = [(st, f, t) for st in sorted(probe) for f, t, _s in G.positions(probe[st])[1]]
    pick = sorted(rnd.sample(strong, N_CHECK + 100))
    same_osd = same_path = done = 0
    nat_t, t2, t3 = [], [], []
    last = None
    for st, f, t in pick:
        if done == N_CHECK:
            break
        if st != last:
            last, wf = st, G.waterfall(S.load_pcm(os.path.join(S.WAV, st + ".wav")))
        llr = amp_llr(wf, f, t)
        if llr is None:
            continue
        done += 1
        t0 = time.perf_counter()
        nat = native_osd_bits(llr)
        nat_t.append(time.perf_counter() - t0)
        t0 = time.perf_counter()
        words, _p = deep().search(llr, 2)
        t2.append(time.perf_counter() - t0)
        t0 = time.perf_counter()
        deep().search(llr, 3)
        t3.append(time.perf_counter() - t0)
        same_osd += (nat is None and words[2] is None) or (nat is not None and words[2] is not None and np.array_equal(nat, words[2]))
        want = native_rescue(llr)
        got = rescue(llr, 2)[2]
        same_path += want == got

    targets, night = all_targets(probe)
    neg = {}
    nrng = np.random.default_rng(SEED)
    for arm, pos in (("S3", "S"), ("W3", "W")):
        sample = sorted(rnd.sample(targets[pos], N_NEG))
        hits = words_n = 0
        for st, f, t, _m in sample:
            pcm = S.load_pcm(os.path.join(S.WAV, st + ".wav"))
            llr = amp_llr(G.waterfall(pcm), f, t) if pos == "S" else G.sets_at(pcm, f, t)[1]
            perm = np.asarray(llr, dtype=np.float32)[nrng.permutation(174)]
            if pos == "S":
                got = rescue(perm, 3)[3]
                pay = None if got is None else got[0]
            else:
                w = deep().search(perm, 3)[0][3]
                pay = None if w is None else a91_of(w)
            if pay is None:
                continue
            words_n += 1
            text = S.unpack(pay)
            hits += text is not None and S.norm(text) in {S.norm(w["message"]) for w in night["ws"].get(st, [])}
        neg[arm] = {"positions": len(sample), "words": words_n, "wsjtx_hits": hits}
    mean = lambda v: round(float(np.mean(v)) * 1e3, 3)
    out = {"V_O2_same": int(same_osd), "V_O2_n": done, "rescue_path_same": int(same_path), "V_NEG": neg,
           "cpu_ms_mean": {"native_order2": mean(nat_t), "desk_order2": mean(t2), "desk_order3": mean(t3)}, "desk_ratio_3_over_2": round(float(np.mean(t3) / np.mean(t2)), 2),
           "targets": {k: len(v) for k, v in targets.items()}, "shipped_sha256": S.sha(S.SHIPPED)}
    out["pass"] = same_osd == done == N_CHECK and same_path == done and all(v["wsjtx_hits"] <= 1 for v in neg.values())
    json.dump(out, open(os.path.join(OUT, "checks.json"), "w"), indent=1)
    print(json.dumps(out, indent=1))
    if not out["pass"]:
        sys.exit(2)


# ------------------------------------------------------------------------------------------------------------------ run
_NIGHT = None


def night_cached():
    global _NIGHT
    if _NIGHT is None:
        _NIGHT = night_and_ours(G.load_probe())
    return _NIGHT


def mrb_errors(llr, cws):
    """(e, codeword) with the fewest wrong hard decisions in the most reliable basis of this vector."""
    llr = np.asarray(llr, dtype=np.float32)
    _r, _s, piv = deep().reduce(np.argsort(-np.abs(llr), kind="stable").tolist())
    hard = llr > 0
    return min(((int(sum(int(hard[p]) != cw[p] for p in piv)), cw) for cw in cws), key=lambda x: x[0])


def o0(llr, cws, word3):
    """e on this vector; for e == 3, whether order <= 3 returns the true word."""
    e, cw = mrb_errors(llr, cws)
    res = {"e": min(e, 5)}
    if e == 3:
        res["true_wins"] = word3 is not None and any(np.array_equal(word3, np.array(c, dtype=np.uint8)) for c in cws)
    return res


def work(task):
    stamp, weak, strong = task
    night, ours, delta = night_cached()
    deep()
    pcm = S.load_pcm(os.path.join(S.WAV, stamp + ".wav"))
    wf = G.waterfall(pcm)
    lib = G.shipped()
    lib.ft8_encode_message.argtypes = [C.c_char_p, C.POINTER(C.c_uint8), C.c_int]
    recs, o0s, n = [], [], collections.Counter()

    def codewords(f, t, pos):
        m = target_of(night["ws"].get(stamp, []), ours[stamp], f, t, delta)
        if m is None:
            return None
        n[f"targets {pos}"] += 1
        cws, _why = BP.codewords(lib, _GEN, m)
        if not cws:
            n[f"targets {pos} unpackable"] += 1
            return None
        return cws

    def record(arm, f, t, ff, tt, pay2, pay3):
        for order, pay in ((2, pay2), (3, pay3)):
            if pay is not None:
                recs.append({"arm": arm, "order": order, "stamp": stamp, "cf": f, "ct": t, "f": ff, "t": tt, "m": S.unpack(pay), "p": pay.hex()})

    for f, t, _score in strong:
        llr = amp_llr(wf, f, t)
        if llr is None:
            n["S no llr"] += 1
            continue
        n["S attempts"] += 1
        got = rescue(llr, 3)
        record("S", f, t, f, t, got[2] and got[2][0], got[3] and got[3][0])
        cws = codewords(f, t, "S")
        if cws:
            per_start = {}
            for s in STARTS:
                cut = np.array(llr, dtype=np.float32)
                cut[:3 * s] = 0.0
                if np.any(cut != cut[0]):
                    per_start[s] = mrb_errors(cut, cws)[0]
            w3 = deep().search(llr, 3)[0][3] if per_start.get(0) == 3 else None
            o0s.append({"pos": "S", **o0(llr, cws, w3), "e_min_over_starts": min(min(per_start.values()), 5), "key": [f, t]})
    for f, t, _score in weak:
        res, v3 = G.sets_at(pcm, f, t)
        n["W attempts"] += 1
        words, _piv = deep().search(v3, 3)
        record("W", f, t, float(f + res.est_df_hz), float(t + res.est_dt_s), *[None if words[o] is None else payload_of(a91_of(words[o])) for o in (2, 3)])
        cws = codewords(f, t, "W")
        if cws:
            o0s.append({"pos": "W", **o0(v3, cws, words[3])})
    return recs, o0s, n


def run(a):
    assert json.load(open(os.path.join(OUT, "checks.json")))["pass"]
    probe = G.load_probe()
    tasks = [(st, *G.positions(probe[st])[:2]) for st in sorted(probe)]
    t0 = time.time()
    words, o0s, total = [], [], collections.Counter()
    with ProcessPoolExecutor(a.workers) as ex:
        for i, (recs, z, n) in enumerate(ex.map(work, tasks, chunksize=1)):
            words += recs
            o0s += z
            total.update(n)
            if i % 200 == 199:
                print(f"  {i + 1}/{len(tasks)} cycles  {time.time() - t0:.0f} s", flush=True)
    # text for the two message types the reference library cannot render, from the shipped decoder (GATE-WIDE's route)
    new_types = [bytes.fromhex(r["p"]) for r in words if G.shipped_only_type(bytes.fromhex(r["p"]))]
    texts = G.shipped_texts(new_types)
    for r in words:
        p = bytes.fromhex(r["p"])
        if G.shipped_only_type(p):
            r["m"] = texts[p]
    with open(os.path.join(OUT, "words.jsonl"), "w", encoding="utf-8") as fh:
        fh.writelines(json.dumps(r) + "\n" for r in words)
    assert (total["W attempts"], total["S attempts"] + total["S no llr"]) == (G.N_WEAK, G.N_STRONG), dict(total)

    hist = {}
    for pos in ("S", "W"):
        rows = [z for z in o0s if z["pos"] == pos]
        h = lambda k: {str(e) if e < 5 else ">=5": sum(z[k] == e for z in rows) for e in range(6)}
        e3 = [z for z in rows if z["e"] == 3]
        hist[pos] = {"targets": total[f"targets {pos}"], "unpackable": total[f"targets {pos} unpackable"], "e": h("e"),
                     "e3_true_word_wins": sum(z["true_wins"] for z in e3), "e3_false_word_beats_it": sum(not z["true_wins"] for z in e3)}
        if pos == "S":
            hist[pos]["e_min_over_start_variants"] = h("e_min_over_starts")
    out = {"counts": dict(total), "O0": hist, "wall_s": round(time.time() - t0, 1), "words_sha256": S.sha(os.path.join(OUT, "words.jsonl")),
           "shipped_sha256": S.sha(S.SHIPPED), "script_sha256": S.sha(os.path.abspath(__file__))}
    json.dump(out, open(os.path.join(OUT, "run_info.json"), "w"), indent=1)
    print(json.dumps(out, indent=1))


# ------------------------------------------------------------------------------------------------------------------ report
def report(a):
    info = json.load(open(os.path.join(OUT, "run_info.json")))
    assert S.sha(os.path.join(OUT, "words.jsonl")) == info["words_sha256"]
    mine = [json.loads(l) for l in open(os.path.join(OUT, "words.jsonl"), encoding="utf-8")]
    old = [json.loads(l) for l in open(os.path.join(G.OUT, "words.jsonl"), encoding="utf-8")]
    probe = G.load_probe()
    stamps = sorted(probe)
    night, ours, delta = night_and_ours(probe)
    R.OUT = OUT
    texts = {r["m"] for r in mine + old if r["m"] is not None} | {r["m"] for st in stamps for r in probe[st]["results"]}
    ok, used = R.plausible(sorted(texts))
    non_osd = {st: [r for r in probe[st]["results"] if r["tier"] != G.TIER_OSD] for st in stamps}

    # ---- the gate (GATE-WIDE's replay): judged against earlier cycles only
    by_stamp = collections.defaultdict(set)
    for r in mine + old:
        if r["m"] is not None:
            by_stamp[r["stamp"]].add(r["m"])
    last_heard, seen_ok = {}, {}
    for st in stamps:
        now = G.when(st)
        for msg in by_stamp.get(st, ()):
            calls, _nf = CC.fields(msg)
            seen_ok[(st, msg)] = bool(calls) and not G.has_hash(msg) and all(c in last_heard and last_heard[c] < now and now - last_heard[c] <= G.WINDOW for c in calls)
        for r in non_osd[st]:
            if ok[r["m"]]:
                for c in CC.fields(r["m"])[0]:
                    last_heard[c] = now

    # ---- the judges (GATE-WIDE section 4: tests the gate does not use)
    pool = [(st, r["message"]) for st in stamps for r in night["ws"].get(st, [])] + [(st, r["m"]) for st in stamps for r in non_osd[st]]
    where, sent = collections.defaultdict(set), collections.defaultdict(list)
    for ts, msg in pool:
        for c in CC.fields(msg)[0]:
            where[c].add((ts, S.norm(msg)))
        g = GR.sender_grid(msg)
        if g:
            sent[g[0]].append((ts, S.norm(msg), g[1]))

    def judge(ts, msg):
        calls, nf = CC.fields(msg)
        if nf == 3:
            return "nj"
        tests = []
        if nf == 2 and len(calls) == 2:
            tests.append(bool((where.get(calls[0], set()) & where.get(calls[1], set())) - {(ts, S.norm(msg))}))
        g = GR.sender_grid(msg)
        if g:
            others = {grid for t2, n2, grid in sent.get(g[0], []) if (t2, n2) != (ts, S.norm(msg))}
            if others:
                tests.append(g[1] in others)
        return "nj" if not tests else ("pass" if all(tests) else "fail")

    def kinds(recs, gated=True):
        """{(cycle, message): class} for one arm: OLD, NEW_W, NEW_far, NEW_NW_pass / _half / _fail / _nj."""
        e = collections.defaultdict(list)
        for r in recs:
            if r["m"] is not None:
                e[(r["stamp"], S.norm(r["m"]))].append(r)
        out = {}
        for (ts, nmsg), rows in e.items():
            msg = rows[0]["m"]
            if not ok[msg] or (gated and not seen_ok[(ts, msg)]):
                continue
            if nmsg in ours[ts]:
                out[(ts, nmsg)] = "OLD"
                continue
            same = [w for w in night["ws"].get(ts, []) if S.norm(w["message"]) == nmsg]
            if any(abs(w["freq_hz"] - r["f"]) <= G.MATCH_HZ for w in same for r in rows):
                out[(ts, nmsg)] = "NEW_W"
            elif same:
                out[(ts, nmsg)] = "NEW_far"
            else:
                v = judge(ts, msg)
                if v == "pass" and any(abs(w["freq_hz"] - r["f"]) <= G.HALF_HZ and abs(w["dt"] + delta - r["t"]) <= G.HALF_S for w in night["ws"].get(ts, []) for r in rows):
                    v = "half"
                out[(ts, nmsg)] = "NEW_NW_" + v
        return out

    REAL = ("NEW_W", "NEW_NW_pass")
    ws_total = sum(len(night["ws"].get(st, [])) for st in stamps)

    def figures(k):
        c = collections.Counter(k.values())
        g, f = sum(c[x] for x in REAL), c["NEW_NW_fail"]
        return {"published_messages": len(k), **{x: c[x] for x in ("OLD", "NEW_W", "NEW_far", "NEW_NW_pass", "NEW_NW_half", "NEW_NW_fail", "NEW_NW_nj")},
                "G": g, "F": f, "G_pp": round(100 * g / ws_total, 4)}

    old_of = lambda arm, pos: [r for r in old if r["arm"] == arm and r["pos"] == pos]
    repro = {"W-COH": figures(kinds(old_of("COH", "W"))), "W-AMP": figures(kinds(old_of("AMP", "W")))}
    assert (repro["W-COH"]["G"], repro["W-COH"]["F"], repro["W-COH"]["NEW_NW_nj"]) == (244, 51, 1) and (repro["W-AMP"]["G"], repro["W-AMP"]["F"]) == (74, 13), repro
    res = {"checks": json.load(open(os.path.join(OUT, "checks.json"))), "run": info, "filter_assemblies_sha256": used,
           "gate_wide_reproduced": {k: {x: v[x] for x in ("G", "F", "NEW_NW_nj")} for k, v in repro.items()}, "wsjtx_rows": ws_total, "arms": {}}

    for name, pos, base_arm in (("S3", "S", "AMP"), ("W3", "W", "COH")):
        base = old_of(base_arm, pos)
        o2 = [r for r in mine if r["arm"] == pos and r["order"] == 2]
        o3 = [r for r in mine if r["arm"] == pos and r["order"] == 3]
        key = lambda rs: collections.Counter((r["stamp"], round(r["cf"], 4), round(r["ct"], 4), r["p"][:20]) for r in rs)
        a, b = key(base), key(o2)
        k2, k3 = kinds(base), kinds(o3)
        only3 = collections.Counter(v for k, v in k3.items() if k not in k2)
        only2 = collections.Counter(v for k, v in k2.items() if k not in k3)
        g3, l3 = sum(only3[x] for x in REAL), sum(only2[x] for x in REAL)
        f3, net = only3["NEW_NW_fail"], g3 - l3
        non_old = lambda rs: sum(r["m"] is None or S.norm(r["m"]) not in ours[r["stamp"]] for r in rs)
        attempts = info["counts"][f"{pos} attempts"]
        u2, u3 = figures(kinds(base, gated=False)), figures(kinds(o3, gated=False))
        res["arms"][name] = {
            "desk_order2_against_gate_wide_words": {"gate_wide": sum(a.values()), "desk": sum(b.values()), "same": sum((a & b).values())},
            "attempts": attempts, "words_order2": len(base), "words_order3": len(o3),
            "non_old_words_per_attempt": {"order2": round(non_old(base) / attempts, 4), "order3": round(non_old(o3) / attempts, 4), "ratio": round(non_old(o3) / non_old(base), 2)},
            "order2_gated": figures(k2), "order3_gated": figures(k3), "order2_ungated": u2, "order3_ungated": u3,
            "G3": g3, "G3_NEW_W": only3["NEW_W"], "L3_real": l3, "L3_NEW_W": only2["NEW_W"], "L3_NEW_NW_pass": only2["NEW_NW_pass"], "L3_NEW_NW_fail": only2["NEW_NW_fail"],
            "F3": f3, "NJ_only_order3": only3["NEW_NW_nj"], "net_G": net, "net_G_pp": round(100 * net / ws_total, 4), "net_G_to_F3": round(net / f3, 2) if f3 else None,
            "size_pass": 100 * net / ws_total >= BAR_PP, "ratio_pass": net >= BAR_RATIO * f3, "line_met": 100 * net / ws_total >= BAR_PP and net >= BAR_RATIO * f3}
        by2 = {(r["stamp"], r["cf"], r["ct"]): r["p"] for r in o2}
        res["arms"][name]["positions_where_order3_changed_the_word"] = sum((r["stamp"], r["cf"], r["ct"]) in by2 and by2[(r["stamp"], r["cf"], r["ct"])] != r["p"] for r in o3)

    # ---- both arms together (outside the pre-registered line, which is per arm): de-duplicated against both order-2 sets
    k2all = {**kinds(old_of("AMP", "S")), **kinds(old_of("COH", "W"))}
    k3all = {}
    for pos in ("S", "W"):
        for k, v in kinds([r for r in mine if r["arm"] == pos and r["order"] == 3]).items():
            if k not in k3all or v in REAL:
                k3all[k] = v
    only3 = collections.Counter(v for k, v in k3all.items() if k not in k2all)
    only2 = collections.Counter(v for k, v in k2all.items() if k not in k3all)
    net = sum(only3[x] for x in REAL) - sum(only2[x] for x in REAL)
    res["both_arms_together_outside_the_line"] = {"G3": sum(only3[x] for x in REAL), "G3_NEW_W": only3["NEW_W"], "L3_real": sum(only2[x] for x in REAL), "net_G": net,
                                                  "net_G_pp": round(100 * net / ws_total, 4), "F3": only3["NEW_NW_fail"], "NJ": only3["NEW_NW_nj"]}

    # ---- modelled CPU: the extra of order 3 over order 2, per cycle
    cpu = res["checks"]["cpu_ms_mean"]
    extra_call_ms = cpu["native_order2"] * (res["checks"]["desk_ratio_3_over_2"] - 1)
    for name in ("S3", "W3"):
        per_cycle = res["arms"][name]["attempts"] / len(stamps)
        cpu_s = per_cycle * extra_call_ms / 1e3
        res["arms"][name]["cpu_model"] = {"attempts_per_cycle": round(per_cycle, 2), "extra_cpu_s_per_cycle_one_osd_call": round(cpu_s, 3),
                                          "share_of_3_41": round(cpu_s / 3.41, 4), "share_of_4_67": round(cpu_s / 4.67, 4)}
    res["script_sha256"] = S.sha(os.path.abspath(__file__))
    json.dump(res, open(os.path.join(HERE, "deep_osd.json"), "w"), indent=1)
    print(json.dumps({"gate_wide_reproduced": res["gate_wide_reproduced"], "arms": res["arms"], "both": res["both_arms_together_outside_the_line"]}, indent=1))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("mode", choices=["checks", "run", "report"])
    ap.add_argument("--workers", type=int, default=14)
    a = ap.parse_args()
    {"checks": checks, "run": run, "report": report}[a.mode](a)


if __name__ == "__main__":
    main()
