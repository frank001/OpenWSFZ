#!/usr/bin/env python3
"""A DESK ordered-statistics decoder for FT8's LDPC(174,91) with CRC-14, for STRONG-RESCUE (spec 1155 section 5b). Own code, from the published method (Fossorier and Lin, 1995);
no WSJT-X source was read. It is not product code.

  1. sort the positions by |LLR|, most reliable first;
  2. row-reduce the generator matrix, taking pivots in THAT order: the pivots are the most reliable basis (91 independent positions);
  3. order 0: the codeword agreeing with the hard decisions on the basis; order 1 and 2: the same with one or two basis bits flipped (all of them);
  4. CRC-aided: of the candidates whose CRC-14 holds, return the one with the smallest soft distance (sum of |LLR| where it differs from the hard decisions).
The CRC and the code are linear over GF(2), so each basis row carries its CRC syndrome and all 4,187 order-2 candidates are screened with XORs.
Input convention: positive LLR = bit 1 (the extractor's). An erased (zero) LLR is simply least reliable.
"""
import numpy as np

N, K, KPAY, KBYTES = 174, 91, 77, 22


class Code:
    def __init__(self, generator, crc14):
        """generator: the 83 parity rows of kFTX_LDPC_generator as 96-bit ints (MSB = bit 0); crc14: bit_profile.crc14(value96, nbits)."""
        self.rows, self.syn = [], []
        for k in range(K):
            v = 1 << (95 - k)                                                    # the unit message e_k, MSB-first in 96 bits
            word = 1 << k                                                        # codeword ints here: bit p = position p
            for m, g in enumerate(generator):
                if bin(v & g).count("1") & 1:
                    word |= 1 << (K + m)
            self.rows.append(word)
            self.syn.append(crc14(1 << (95 - k), 82) if k < KPAY else 1 << (13 - (k - KPAY)))
        self.a, self.b = np.triu_indices(K, 1)

    def reduce(self, order):
        """Gauss-Jordan over the generator, pivots in the given position order. Returns (rows, syndromes, pivot positions)."""
        rows, syn, piv, n = self.rows.copy(), self.syn.copy(), [], 0
        for col in order:
            bit = 1 << col
            for r in range(n, K):
                if rows[r] & bit:
                    break
            else:
                continue
            rows[n], rows[r], syn[n], syn[r] = rows[r], rows[n], syn[r], syn[n]
            w, s = rows[n], syn[n]
            for i in range(K):
                if i != n and rows[i] & bit:
                    rows[i] ^= w
                    syn[i] ^= s
            piv.append(col)
            n += 1
            if n == K:
                break
        assert n == K, "the generator is not full rank"
        return rows, syn, piv

    def decode(self, llr):
        """(best codeword bits with order <= 1, best with order <= 2); each a uint8[174] or None. The all-zero word is never returned."""
        mag = np.abs(llr)
        order = np.argsort(-mag, kind="stable").tolist()
        rows, syn, piv = self.reduce(order)
        self.piv = piv                                                           # the most reliable basis of this call (GATE-SEP reads the OSD order from it)
        hard = llr > 0
        c0, s0 = 0, 0
        for i, col in enumerate(piv):
            if hard[col]:
                c0 ^= rows[i]
                s0 ^= syn[i]
        s = np.array(syn, dtype=np.int64)

        def bits(word):
            return np.unpackbits(np.frombuffer(word.to_bytes(KBYTES, "little"), dtype=np.uint8), bitorder="little")[:N]

        def pick(words, best):
            for w in words:
                if w == 0:
                    continue
                c = bits(w)
                d = float(mag[c.astype(bool) != hard].sum())
                if best is None or d < best[0]:
                    best = (d, c)
            return best

        first = ([c0] if s0 == 0 else []) + [c0 ^ rows[i] for i in np.flatnonzero((s ^ s0) == 0)]
        best1 = pick(first, None)
        hit = np.flatnonzero((s[self.a] ^ s[self.b] ^ s0) == 0)
        best2 = pick([c0 ^ rows[self.a[h]] ^ rows[self.b[h]] for h in hit], best1)
        return (None if best1 is None else best1[1]), (None if best2 is None else best2[1])
