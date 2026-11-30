#!/usr/bin/env python3
"""AP-PLAYBACK T_E sweep arm: fg_night_run.py with the cross-cycle SHADOW ON (--xc-shadow 1), every other flag as the nf run. Same CLI as fg_night_run.py."""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import fg_night_run as F  # noqa: E402,F401  (registers the NB / NQ slices)
import lc_base_run as R  # noqa: E402

i = R.COMMON.index("--xc-shadow")
assert R.COMMON[i + 1] == "0"
R.COMMON[i + 1] = "1"

if __name__ == "__main__":
    R.main()
