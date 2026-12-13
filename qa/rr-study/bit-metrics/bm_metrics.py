#!/usr/bin/env python3
"""BIT-METRICS (Architect spec 2026-12-13-1039 section 2): the four new bit-metric sets PJ2, PJ3, PN1, MX.

Written from the spec's prose. No WSJT-X source was opened (licence policy). Extends coh-multiset/ms_metrics.py, which is imported, not edited.
Input X[79, 8] (complex tone correlations) and `gray` as there; output 174 raw values, positive = bit 1.
"""
from __future__ import annotations

import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "..", "coh-multiset"))
import ms_metrics as MM  # noqa: E402

N_DATA = MM.N_DATA
ORDER = ("MX", "PJ3", "PJ2", "PN1")          # the fixed attempt order of the new block (spec section 2), never tuned on data


def _group_bits_power(X, ks, gray):
    """ms_metrics._group_bits with |sum X|**2 instead of |sum X|."""
    n = len(ks)
    syms = [MM.DATA_SYM_IDX[k] for k in ks]
    joint = X[syms[0], :]
    for s in syms[1:]:
        joint = joint[..., None] + X[s, :]
    score = joint.real ** 2 + joint.imag ** 2
    for ax in range(n):
        score = np.take(score, list(gray), axis=ax)
    out = np.zeros(3 * n)
    for p in range(n):
        other = tuple(ax for ax in range(n) if ax != p)
        by_j = score.max(axis=other) if other else score
        for b, shift in enumerate((2, 1, 0)):
            ones = [j for j in range(8) if (j >> shift) & 1]
            zeros = [j for j in range(8) if not (j >> shift) & 1]
            out[3 * p + b] = by_j[ones].max() - by_j[zeros].max()
    return out


def _grouped_power(X, size, gray):
    v = np.zeros(3 * N_DATA)
    for ks in MM.partition(size):
        vals = _group_bits_power(X, ks, gray)
        for p, k in enumerate(ks):
            v[3 * k:3 * k + 3] = vals[3 * p:3 * p + 3]
    return v


def pj2(X, gray=MM.GRAY_MAP):
    return _grouped_power(X, 2, gray)


def pj3(X, gray=MM.GRAY_MAP):
    return _grouped_power(X, 3, gray)


def _order1(X, gray, power, divide):
    v = np.zeros(3 * N_DATA)
    for k in range(N_DATA):
        row = X[MM.DATA_SYM_IDX[k], :]
        by_j = ((row.real ** 2 + row.imag ** 2) if power else np.abs(row))[list(gray)]
        for b, shift in enumerate((2, 1, 0)):
            m1 = by_j[[j for j in range(8) if (j >> shift) & 1]].max()
            m0 = by_j[[j for j in range(8) if not (j >> shift) & 1]].max()
            if divide:
                den = max(m1, m0)
                v[3 * k + b] = 0.0 if den == 0 else (m1 - m0) / den
            else:
                v[3 * k + b] = m1 - m0
    return v


def pn1(X, gray=MM.GRAY_MAP):
    return _order1(X, gray, power=True, divide=True)


def _unit_rms(v):
    r = float(np.sqrt(np.mean(v * v)))
    return v / r if r > 0 else np.zeros_like(v)


def mx(X, gray=MM.GRAY_MAP):
    """Per bit, the value of largest magnitude among S1 (order 1, magnitude, undivided), J2, J3, each scaled to unit RMS; ties prefer S1, J2, J3."""
    sets = np.stack([_unit_rms(_order1(X, gray, power=False, divide=False)), _unit_rms(MM.j2(X, gray)), _unit_rms(MM.j3(X, gray))])
    pick = np.argmax(np.abs(sets), axis=0)              # argmax returns the first maximum: the tie rule
    return sets[pick, np.arange(sets.shape[1])]


SETS = {"MX": mx, "PJ3": pj3, "PJ2": pj2, "PN1": pn1}
assert tuple(SETS) == ORDER
