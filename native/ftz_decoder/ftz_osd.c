/*
 * ftz_osd.c -- an ordered-statistics decode, order 2 or 3, of FT8's LDPC(174,91) with CRC-14, for the lean decoder's OSD-RESCUE step (FR-170, FR-185, #347).
 *
 * PROVENANCE: OpenWSFZ-original, written 2026-12-12 from the published method (Fossorier and Lin, 1995), with our own desk version
 * qa/decoder-rebuild/osd_desk.py as the reference. No line of WSJT-X is copied or ported, and the vendored osd_decode (patched/ft8/decode.c)
 * is not used: it is not an OSD (#361).
 *
 * THIS FILE IS NOT A SEPARATE TRANSLATION UNIT: ftz_decoder.c #includes it. No static state: the basis is built on the stack of each call, so any
 * number of threads may decode at once.
 *
 *   1. sort the positions by |LLR|, most reliable first (a tie keeps the lower position first);
 *   2. row-reduce the generator, pivots taken in that order: the pivots are the most reliable basis (91 independent positions);
 *   3. order 0 is the codeword that agrees with the hard decisions on the basis; orders 1, 2 and (if asked) 3 flip one, two or three basis bits, all of them,
 *      in that order and each ascending, so that of two equally near words the one of the lower order stays;
 *   4. of the candidates whose CRC-14 holds, the one with the smallest soft distance (sum of |LLR| where it differs from the hard decisions).
 * The code and the CRC are linear over GF(2), so each basis row carries its CRC syndrome and all 4,187 candidates of order 2 (125,672 of order 3) are screened with XORs.
 * Input convention: positive LLR = bit 1 (ft8_extract_likelihood's). The all-zero word passes CRC-14 and is never returned.
 */

#define FTZ_OSD_W 3     /* 64-bit words of a 174-bit codeword: bit p of the set = position p */
#define FTZ_OSD_ORDER  2    /* the order of the rescue and of OSD-WEAK as shipped                                  */
#define FTZ_OSD_ORDER3 3    /* the rescue's with FTZ_FLAG_OSD_RESCUE_ORDER3 (FR-185)                              */

typedef struct
{
    uint64_t row[FTX_LDPC_K][FTZ_OSD_W];
    uint16_t syn[FTX_LDPC_K];
} ftz_osd_basis_t;

static int ftz_osd_bit(const uint64_t* w, int p) { return (int)((w[p >> 6] >> (p & 63)) & 1u); }

/* The unreduced systematic generator: row k is the codeword of the unit message e_k (positions 0..90), with its CRC syndrome. */
static void ftz_osd_generator(ftz_osd_basis_t* b)
{
    memset(b, 0, sizeof(*b));
    for (int k = 0; k < FTX_LDPC_K; ++k)
    {
        b->row[k][k >> 6] |= (uint64_t)1 << (k & 63);
        for (int m = 0; m < FTX_LDPC_M; ++m)
            if ((kFTX_LDPC_generator[m][k / 8] >> (7 - (k % 8))) & 1u)
            {
                const int p = FTX_LDPC_K + m;
                b->row[k][p >> 6] |= (uint64_t)1 << (p & 63);
            }
        if (k < FTX_PAYLOAD_LENGTH_BITS_FTZ)
        {
            uint8_t a91[FTX_LDPC_K_BYTES];
            memset(a91, 0, sizeof(a91));
            a91[k / 8] = (uint8_t)(0x80u >> (k % 8));
            b->syn[k] = ftx_compute_crc(a91, 96 - 14);
        }
        else
            b->syn[k] = (uint16_t)(1u << (13 - (k - FTX_PAYLOAD_LENGTH_BITS_FTZ)));
    }
}

/* Gauss-Jordan with pivots in the given position order. After it row[n] has its own pivot position. Returns 0, or -1 if the generator was not full rank. */
static int ftz_osd_reduce(ftz_osd_basis_t* b, const int* order, int* pivots)
{
    int n = 0;
    for (int o = 0; o < FTX_LDPC_N && n < FTX_LDPC_K; ++o)
    {
        const int col = order[o];
        int r = n;
        while (r < FTX_LDPC_K && !ftz_osd_bit(b->row[r], col)) ++r;
        if (r == FTX_LDPC_K) continue;
        if (r != n)
        {
            for (int w = 0; w < FTZ_OSD_W; ++w) { const uint64_t t = b->row[n][w]; b->row[n][w] = b->row[r][w]; b->row[r][w] = t; }
            const uint16_t s = b->syn[n]; b->syn[n] = b->syn[r]; b->syn[r] = s;
        }
        for (int i = 0; i < FTX_LDPC_K; ++i)
            if (i != n && ftz_osd_bit(b->row[i], col))
            {
                for (int w = 0; w < FTZ_OSD_W; ++w) b->row[i][w] ^= b->row[n][w];
                b->syn[i] ^= b->syn[n];
            }
        pivots[n++] = col;
    }
    return n == FTX_LDPC_K ? 0 : -1;
}

/* Position order by |LLR| descending, ties keeping the lower position first (a stable insertion sort: 174 entries). */
static void ftz_osd_order(const float* mag, int* order)
{
    for (int i = 0; i < FTX_LDPC_N; ++i)
    {
        int j = i;
        while (j > 0 && mag[order[j - 1]] < mag[i]) { order[j] = order[j - 1]; --j; }
        order[j] = i;
    }
}

/* Keeps word if it is not all zero and nearer to the received values than the best so far (strictly: the first of equals stays). n_flips: the basis bits word was
 * made by flipping, kept with it. */
static void ftz_osd_consider(const uint64_t* word, const float* mag, const uint64_t* hard, int n_flips, uint64_t* best, double* best_d, int* best_flips)
{
    if ((word[0] | word[1] | word[2]) == 0) return;
    double d = 0.0;
    for (int p = 0; p < FTX_LDPC_N; ++p)
        if (ftz_osd_bit(word, p) != ftz_osd_bit(hard, p)) d += (double)mag[p];
    if (*best_d < 0.0 || d < *best_d)
    {
        *best_d = d;
        *best_flips = n_flips;
        memcpy(best, word, sizeof(uint64_t) * FTZ_OSD_W);
    }
}

/* llr174: positive = bit 1. plain174: the codeword, one byte per bit. max_order: FTZ_OSD_ORDER or FTZ_OSD_ORDER3. Returns 1 when a CRC-valid, non-zero codeword of
 * order <= max_order exists, else 0 (also for a non-finite input). flips, if not NULL, receives the number of basis bits flipped for the returned word. */
static int ftz_osd_decode(const float* llr174, int max_order, uint8_t* plain174, int* flips)
{
    float mag[FTX_LDPC_N];
    uint64_t hard[FTZ_OSD_W] = { 0, 0, 0 };
    for (int p = 0; p < FTX_LDPC_N; ++p)
    {
        if (!isfinite(llr174[p])) return 0;
        mag[p] = fabsf(llr174[p]);
        if (llr174[p] > 0.0f) hard[p >> 6] |= (uint64_t)1 << (p & 63);
    }

    int order[FTX_LDPC_N], pivots[FTX_LDPC_K];
    ftz_osd_order(mag, order);
    ftz_osd_basis_t b;
    ftz_osd_generator(&b);
    if (ftz_osd_reduce(&b, order, pivots) != 0) return 0;

    uint64_t c0[FTZ_OSD_W] = { 0, 0, 0 };
    uint16_t s0 = 0;
    for (int i = 0; i < FTX_LDPC_K; ++i)
        if (ftz_osd_bit(hard, pivots[i]))
        {
            for (int w = 0; w < FTZ_OSD_W; ++w) c0[w] ^= b.row[i][w];
            s0 ^= b.syn[i];
        }

    uint64_t best[FTZ_OSD_W] = { 0, 0, 0 };
    double best_d = -1.0;
    int best_flips = 0;
    uint64_t word[FTZ_OSD_W];
    if (s0 == 0) ftz_osd_consider(c0, mag, hard, 0, best, &best_d, &best_flips);
    for (int i = 0; i < FTX_LDPC_K; ++i)
    {
        if ((b.syn[i] ^ s0) != 0) continue;
        for (int w = 0; w < FTZ_OSD_W; ++w) word[w] = c0[w] ^ b.row[i][w];
        ftz_osd_consider(word, mag, hard, 1, best, &best_d, &best_flips);
    }
    for (int i = 0; i < FTX_LDPC_K; ++i)
        for (int j = i + 1; j < FTX_LDPC_K; ++j)
        {
            if ((b.syn[i] ^ b.syn[j] ^ s0) != 0) continue;
            for (int w = 0; w < FTZ_OSD_W; ++w) word[w] = c0[w] ^ b.row[i][w] ^ b.row[j][w];
            ftz_osd_consider(word, mag, hard, 2, best, &best_d, &best_flips);
        }
    if (max_order >= FTZ_OSD_ORDER3)
        for (int i = 0; i < FTX_LDPC_K; ++i)
            for (int j = i + 1; j < FTX_LDPC_K; ++j)
            {
                const uint16_t need = (uint16_t)(b.syn[i] ^ b.syn[j] ^ s0);     /* the third row's syndrome must be this */
                for (int k = j + 1; k < FTX_LDPC_K; ++k)
                {
                    if (b.syn[k] != need) continue;
                    for (int w = 0; w < FTZ_OSD_W; ++w) word[w] = c0[w] ^ b.row[i][w] ^ b.row[j][w] ^ b.row[k][w];
                    ftz_osd_consider(word, mag, hard, 3, best, &best_d, &best_flips);
                }
            }
    if (best_d < 0.0) return 0;
    if (flips != NULL) *flips = best_flips;
    for (int p = 0; p < FTX_LDPC_N; ++p) plain174[p] = (uint8_t)ftz_osd_bit(best, p);
    return 1;
}
