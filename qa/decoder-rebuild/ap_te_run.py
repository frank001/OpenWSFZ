#!/usr/bin/env python3
"""AP-PLAYBACK T_E arm: fg_night_run.py with an explicit cross-cycle T_E = FACTOR x the shipped default (3.076041980658299), T_P and the veto as shipped (2.2220253019230114, veto on),
shadow off. FACTOR comes from the environment variable AP_TE_FACTOR. Same CLI as fg_night_run.py. No src change: the harness sets the thresholds through the product's own setters."""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import fg_night_run as F  # noqa: E402,F401
import lc_base_run as R  # noqa: E402

TE_DEFAULT, TP_DEFAULT = 3.076041980658299, 2.2220253019230114      # read from xc.csv of the nf / ap runs (constant over the cycles)
f = float(os.environ["AP_TE_FACTOR"])
assert 0.4 <= f <= 1.0
i = R.COMMON.index("--xc-defaults")
assert R.COMMON[i + 1] == "1"
R.COMMON[i:i + 2] = ["--xc-te", repr(TE_DEFAULT * f), "--xc-veto", "1", "--xc-tp", repr(TP_DEFAULT)]

if __name__ == "__main__":
    R.main()
