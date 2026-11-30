"""AP-PLAYBACK daemon arm (spec section 3.3, pins P4/P5): builds the daemon config and starts the published daemon (read-back included).

    python ap_arm.py --work D:\\Projects\\claude\\_qa-scratch\\ap-playback\\daemon [--dry]

The decoder section is the STATION's own (read-only template, as fg-night-arm.py); the audio device is Voicemeeter Out B1 (the bus both WSJT-X
instances listen to); CAT, auto-answer, external reporting, remote access and PSK Reporter are all OFF (asserted before launch and read back
from /api/v1/config after). The callsign never enters the written config's printed output; stdout carries booleans and counts only (NFR-021).
"""
from __future__ import annotations

import argparse
import hashlib
import json
import shutil
import socket
import subprocess
import sys
import time
import urllib.request
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent.parent))      # qa/ (station_paths)
import station_paths as _sp  # noqa: E402

PUB = Path(r"D:\Projects\claude\_run-main\src\OpenWSFZ.Daemon\bin\Release\net10.0\win-x64\publish")
EXE = PUB / "OpenWSFZ.Daemon.exe"
DLL_SHA_PREFIX = "e7579112035ab4ee"             # shim 20260087 (win-x64), main ea36b4d4 / 651bea56 (the latter changes Linux and macOS binaries only)
BASE_CFG = Path(r"D:\Projects\claude\_qa-scratch\rr-main\config\config.json")
STATION_CFG = _sp.station_config()
B1_NAME = "Voicemeeter Out B1 (VB-Audio Voicemeeter VAIO)"
PORT = 8080


def port_free(port: int) -> bool:
    s = socket.socket()
    try:
        return s.connect_ex(("127.0.0.1", port)) != 0
    finally:
        s.close()


def get(ep: str):
    return json.loads(urllib.request.urlopen(f"http://127.0.0.1:{PORT}/api/v1/{ep}", timeout=10).read())


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--work", required=True)
    ap.add_argument("--dry", action="store_true")
    a = ap.parse_args()
    work = Path(a.work)
    sha = hashlib.sha256((PUB / "libft8.dll").read_bytes()).hexdigest()
    assert sha.startswith(DLL_SHA_PREFIX), sha
    prov = json.loads((PUB / "build_provenance.json").read_text(encoding="utf-8"))
    assert prov["build_dirty"] is False, prov
    assert port_free(PORT), "port 8080 in use"
    cfg = json.loads(BASE_CFG.read_text(encoding="utf-8"))
    st = json.loads(STATION_CFG.read_text(encoding="utf-8"))
    cfg["decoder"] = dict(st["decoder"])
    cfg["decodeNoiseSuppression"] = dict(st["decodeNoiseSuppression"])
    assert cfg["audioDeviceFriendlyName"] == B1_NAME, cfg["audioDeviceFriendlyName"]
    cfg["port"] = PORT
    cfg["logging"]["directory"] = (work / "daemon-logs").as_posix()
    cfg["decodeLog"]["path"] = (work / "ALL.TXT").as_posix()
    cfg["decodeLog"]["dialFrequencyMHz"] = 7.074
    cfg["cycleAudioArchive"].update(mode="all", directory=(work / "cycle-audio").as_posix(), maxSizeMb=4096, maxAgeHours=24, writeManifest=True)
    cfg["pskReporter"] = {"enabled": False}
    # P4 / P5, asserted before launch
    assert cfg["cat"]["enabled"] is False and cfg["tx"]["autoAnswer"] is False
    assert cfg["externalReporting"]["enabled"] is False and cfg["remoteAccess"]["enabled"] is False
    assert cfg["pskReporter"]["enabled"] is False
    d = cfg["decoder"]
    assert d.get("engine") in (None, "lean") and d.get("threads") in (None, 0) and d.get("effort") in (None, "normal"), d
    print("decoder:", json.dumps(d))
    print("dll", sha[:8], "| commit", prov.get("commit", "?")[:8], "| device", cfg["audioDeviceFriendlyName"])
    print("safety: CAT", cfg["cat"]["enabled"], "| autoAnswer", cfg["tx"]["autoAnswer"], "| externalReporting", cfg["externalReporting"]["enabled"],
          "| remoteAccess", cfg["remoteAccess"]["enabled"], "| pskReporter", cfg["pskReporter"]["enabled"])
    if a.dry:
        return
    work.mkdir(parents=True, exist_ok=True)
    for fn in ("callsign-grammar.json", "callsign-regions.json", "frequencies.json", "prop-modes.json"):
        shutil.copy2(STATION_CFG.parent / fn, work / fn)
    cfgp = work / "config.json"
    cfgp.write_text(json.dumps(cfg, indent=2), encoding="utf-8")
    out = open(work / "daemon_stdout.log", "w")
    proc = subprocess.Popen([str(EXE), "--config", str(cfgp), "--port", str(PORT)], stdout=out, stderr=subprocess.STDOUT, stdin=subprocess.DEVNULL,
                            creationflags=0x00000008 | 0x00000200 | 0x01000000)
    (work / "daemon.pid").write_text(str(proc.pid))
    time.sleep(25)
    rb = {ep: get(ep) for ep in ("config", "status")}
    (work / "arm_readback.json").write_text(json.dumps(rb, indent=1), encoding="utf-8")
    c, s = rb["config"], rb["status"]
    flags = {"cat": c["cat"]["enabled"], "autoAnswer": c["tx"]["autoAnswer"], "externalReporting": c["externalReporting"]["enabled"],
             "remoteAccess": c["remoteAccess"]["enabled"], "pskReporter": (c.get("pskReporter") or {}).get("enabled"),
             "crossCyclePrior": c["decoder"].get("crossCyclePrior"), "engine": c["decoder"].get("engine"), "captureActive": s.get("captureActive"),
             "audioDevice": str(s.get("audioDevice"))}
    print("READ-BACK:", json.dumps(flags), "| pid", proc.pid)
    ok = (flags["cat"] is False and flags["autoAnswer"] is False and flags["externalReporting"] is False and flags["remoteAccess"] is False
          and flags["pskReporter"] in (False, None) and flags["captureActive"] is True and "Voicemeeter Out B1" in flags["audioDevice"])
    print("ARM", "OK" if ok else "MISMATCH")
    sys.exit(0 if ok else 3)


if __name__ == "__main__":
    main()
