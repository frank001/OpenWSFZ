"""Passive listener on WSJT-X's UDP port (read-only): per instance id, the latest Status fields that matter for the AP-PLAYBACK pins, and Decode-message counts.
Never prints message text or callsigns (NFR-021): booleans, numbers and the instance id only (the id is the config name, e.g. 'FT991A', not a callsign).

    python udp_probe.py [--port 2237] [--seconds 40] [--out <json>]
Format: WSJT-X NetworkMessage.hpp (Qt QDataStream, big endian): magic 0xadbccbda, schema, type; type 1 = Status, 2 = Decode.
"""
from __future__ import annotations

import argparse
import json
import socket
import struct
import time


def rd_str(b: bytes, o: int):
    n = struct.unpack_from(">i", b, o)[0]
    o += 4
    if n == -1:
        return None, o
    return b[o:o + n].decode("utf-8", "replace"), o + n


def parse(b: bytes):
    if len(b) < 12 or struct.unpack_from(">I", b, 0)[0] != 0xADBCCBDA:
        return None
    typ = struct.unpack_from(">I", b, 8)[0]
    o = 12
    inst, o = rd_str(b, o)
    if typ == 1:
        o += 8                                            # dial frequency
        mode, o = rd_str(b, o)
        _dx, o = rd_str(b, o)
        _rep, o = rd_str(b, o)
        txmode, o = rd_str(b, o)
        tx_en, transmitting, decoding = struct.unpack_from(">???", b, o)
        o += 3
        rx_df, tx_df = struct.unpack_from(">II", b, o)
        o += 8
        _de, o = rd_str(b, o)
        _deg, o = rd_str(b, o)
        _dxg, o = rd_str(b, o)
        o += 1                                            # Tx watchdog
        _sub, o = rd_str(b, o)
        o += 1                                            # fast mode
        o += 1                                            # special operation mode
        ftol = struct.unpack_from(">I", b, o)[0]
        o += 4
        o += 4                                            # T/R period
        _cfg, o = rd_str(b, o)
        return inst, {"type": "status", "mode": mode, "tx_enabled": tx_en, "transmitting": transmitting, "rx_df": rx_df, "tx_df": tx_df, "ftol": ftol, "dx_call_empty": not _dx}
    if typ == 2:
        new = struct.unpack_from(">?", b, o)[0]
        o += 1 + 4 + 4 + 4 + 4                            # new, time, snr, dt, df
        _mode, o = rd_str(b, o)
        msg, o = rd_str(b, o)
        o_after = o
        low_conf = struct.unpack_from(">?", b, o_after)[0] if o_after < len(b) else None
        last_tok = ((msg or "").split() or [""])[-1]
        return inst, {"type": "decode", "new": new, "low_confidence": low_conf, "ap_token": last_tok in ("a1", "a2", "a3", "a4", "a5", "a6", "a7") or last_tok == "?"}
    return inst, {"type": "other%d" % typ}


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--port", type=int, default=2237)
    ap.add_argument("--seconds", type=float, default=40)
    ap.add_argument("--out", default=None)
    a = ap.parse_args()
    s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    s.bind(("127.0.0.1", a.port))
    s.settimeout(1.0)
    end = time.time() + a.seconds
    last, counts = {}, {}
    while time.time() < end:
        try:
            data, _ = s.recvfrom(65535)
        except socket.timeout:
            continue
        try:
            r = parse(data)
        except Exception as e:  # noqa: BLE001
            counts["parse_error_" + type(e).__name__] = counts.get("parse_error_" + type(e).__name__, 0) + 1
            continue
        if r is None:
            continue
        inst, d = r
        counts[(inst or "?") + ":" + d["type"]] = counts.get((inst or "?") + ":" + d["type"], 0) + 1
        if d["type"] == "status":
            last[inst] = d
        elif d["type"] == "decode":
            for flag in ("low_confidence", "ap_token"):
                if d.get(flag):
                    k = "%s:decode_%s" % (inst or "?", flag)
                    counts[k] = counts.get(k, 0) + 1
    res = {"last_status": last, "counts": counts}
    print(json.dumps(res, indent=1))
    if a.out:
        with open(a.out, "w", encoding="utf8", newline="\n") as fh:
            json.dump(res, fh, indent=1)


if __name__ == "__main__":
    main()
