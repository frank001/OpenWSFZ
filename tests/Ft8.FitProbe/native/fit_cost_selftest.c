/*
 * fit_cost_selftest.c -- TEST-ONLY. FIT-COST (shim 20260086; spec docs/decoder-rebuild/spec-fit-cost.md, task dev-tasks/2026-11-29-fit-cost.md): the unit tests of the
 * three changes, against what each replaces. White-box: it #includes the product source so it can call the static helpers; the product file is not edited and no
 * export is added for it. Build and run with run_fit_cost_selftest.py (MSVC cl on Windows, cc/gcc/clang elsewhere). Exit code 0 = every assertion held.
 *
 *   F2  the coarse-to-fine dt search: (a) on an exact tie the LOWEST k wins, in three layouts (two coarse maxima; a coarse and a refined maximum; a refined candidate
 *       BELOW the coarse maximum); (b) it evaluates 51 + 6 candidates for a peak in the interior, and finds a one-ms-wide needle next to the coarse grid (k = kc +- 3);
 *       (c) the fallback: when no coarse candidate is valid every valid candidate is evaluated (a mock validity rule, since with the shipped constants the valid
 *       range always contains k = +-100); (d) a cancel flag is seen before the first evaluation.
 *   F3a den_tab against a direct double-precision 'same'-mode convolution of the Hann window with ones, at every sample: tolerance 1e-6 relative (one float ulp is 6e-8).
 *   F3b the closed-form smoothed tone track against the FFT convolution it replaces, on three tone patterns (all 0, all 7, random): tolerance 1e-4 absolute on values in
 *       [0, 7] (the FFT's float rounding is the larger error).
 *   F1  the drift search on the decimated product against the full rebuild (r_fit_drift + shift + fused decimation) at all 41 drift values, on a drifting signal in
 *       noise: the correlation value within 1e-3 of the peak value at every drift value and the same argmax bin; the measured error is printed for the Architect's
 *       bound (about 1e-4 of the peak).
 */
#include "../../../native/ft8_lib_vendor/subfeas/subfeas_fit.c"

#include <stdio.h>

static int g_failures = 0;
#define CHECK(cond, ...) do { if (!(cond)) { g_failures++; printf("FAIL: "); printf(__VA_ARGS__); printf("\n"); } } while (0)

/* ---- F2 ------------------------------------------------------------------------------------------------------------ */
typedef struct { double v[DT_N_CAND]; int n_calls; int valid_lo, valid_hi; int stride_mask_nonzero; unsigned char seen[DT_N_CAND]; int repeat; } mock_t;

static int mock_valid(void* c, int k) { mock_t* m = (mock_t*)c; return k >= m->valid_lo && k <= m->valid_hi; }
static double mock_eval(void* c, int k)
{
    mock_t* m = (mock_t*)c;
    m->n_calls++;
    if (m->seen[k + DT_N_STEPS]) m->repeat++;
    m->seen[k + DT_N_STEPS] = 1;
    return m->v[k + DT_N_STEPS];
}
static void mock_reset(mock_t* m, double fill)
{
    int i;
    memset(m, 0, sizeof(*m));
    for (i = 0; i < DT_N_CAND; i++) m->v[i] = fill;
    m->valid_lo = -DT_N_STEPS; m->valid_hi = DT_N_STEPS;
}

static void test_f2(void)
{
    mock_t m;
    int found, cancelled, n, k;

    /* (a1) two coarse maxima, equal: k = -8 and k = +40 -> -8 */
    mock_reset(&m, 0.0); m.v[-8 + 100] = 5.0; m.v[40 + 100] = 5.0;
    k = dt_search_coarse_to_fine(mock_valid, mock_eval, &m, NULL, &found, &cancelled, &n);
    CHECK(found && !cancelled && k == -8, "tie, two coarse maxima: got k=%d (want -8)", k);
    /* (a2) a coarse maximum at -8 and a refined one at -9 (inside kc +- 3): lowest = -9 */
    mock_reset(&m, 0.0); m.v[-8 + 100] = 5.0; m.v[-9 + 100] = 5.0;
    k = dt_search_coarse_to_fine(mock_valid, mock_eval, &m, NULL, &found, &cancelled, &n);
    CHECK(found && k == -9, "tie, coarse -8 and refined -9: got k=%d (want -9)", k);
    /* (a3) a coarse maximum at -8 and a refined one at -6: lowest = -8 */
    mock_reset(&m, 0.0); m.v[-8 + 100] = 5.0; m.v[-6 + 100] = 5.0;
    k = dt_search_coarse_to_fine(mock_valid, mock_eval, &m, NULL, &found, &cancelled, &n);
    CHECK(found && k == -8, "tie, coarse -8 and refined -6: got k=%d (want -8)", k);
    /* (a4) every candidate equal: lowest valid = -100 */
    mock_reset(&m, 1.0);
    k = dt_search_coarse_to_fine(mock_valid, mock_eval, &m, NULL, &found, &cancelled, &n);
    CHECK(found && k == -DT_N_STEPS, "all equal: got k=%d (want -100)", k);

    /* (b1) an interior peak: 51 coarse + 6 refined = 57 evaluations, each candidate at most once */
    mock_reset(&m, 0.0); m.v[20 + 100] = 3.0;
    k = dt_search_coarse_to_fine(mock_valid, mock_eval, &m, NULL, &found, &cancelled, &n);
    CHECK(found && k == 20 && n == 57 && m.n_calls == 57 && m.repeat == 0, "interior peak: k=%d n=%d calls=%d repeats=%d (want 20, 57, 57, 0)", k, n, m.n_calls, m.repeat);
    /* (b2) a smooth peak (triangle, 160 ms wide = 160 candidates... here a +-60 candidate triangle) at k = 37: found exactly */
    mock_reset(&m, 0.0);
    for (k = -DT_N_STEPS; k <= DT_N_STEPS; k++) m.v[k + 100] = 60.0 - abs(k - 37);
    k = dt_search_coarse_to_fine(mock_valid, mock_eval, &m, NULL, &found, &cancelled, &n);
    CHECK(found && k == 37, "triangle peak at 37: got k=%d", k);
    /* (b3) the peak at the range edge: k = +99 (coarse 100 is the best coarse; 97..100 refined) */
    mock_reset(&m, 0.0); for (k = 90; k <= DT_N_STEPS; k++) m.v[k + 100] = 10.0 - abs(k - 99);
    k = dt_search_coarse_to_fine(mock_valid, mock_eval, &m, NULL, &found, &cancelled, &n);
    CHECK(found && k == 99, "edge peak at 99: got k=%d", k);

    /* (c) fallback: no coarse candidate valid. Valid {-99, -98, -97}: none is a multiple of 4. Every valid candidate is evaluated, none twice; the best is returned. */
    mock_reset(&m, 0.0); m.valid_lo = -99; m.valid_hi = -97; m.v[-98 + 100] = 2.0;
    k = dt_search_coarse_to_fine(mock_valid, mock_eval, &m, NULL, &found, &cancelled, &n);
    CHECK(found && k == -98 && n == 3 && m.repeat == 0, "fallback: k=%d n=%d repeats=%d (want -98, 3, 0)", k, n, m.repeat);
    /* ... and nothing valid at all: not found */
    mock_reset(&m, 0.0); m.valid_lo = 1; m.valid_hi = 0;
    k = dt_search_coarse_to_fine(mock_valid, mock_eval, &m, NULL, &found, &cancelled, &n);
    CHECK(!found && n == 0, "nothing valid: found=%d n=%d", found, n);

    /* (d) a cancel flag set on entry is seen before any evaluation */
    {
        volatile int flag = 1;
        mock_reset(&m, 0.0);
        k = dt_search_coarse_to_fine(mock_valid, mock_eval, &m, &flag, &found, &cancelled, &n);
        CHECK(cancelled && m.n_calls == 0, "cancel: cancelled=%d calls=%d", cancelled, m.n_calls);
    }
    printf("F2 done\n");
}

/* ---- F3a ----------------------------------------------------------------------------------------------------------- */
static void test_f3a(workspace_t* ws)
{
    /* direct 'same' convolution of the window with ones: out[i] = sum_j b[j] * a[start + i - j], a = 1 on [0, N_TX) */
    const int start = (ENV_W_SAMPLES - 1) / 2;
    double max_rel = 0.0, min_val = 1e30;
    int i, j, worst = 0;
    for (i = 0; i < N_TX; i++) {
        double acc = 0.0;
        const int lo = (start + i - (N_TX - 1) > 0) ? start + i - (N_TX - 1) : 0;
        const int hi = (start + i < ENV_W_SAMPLES - 1) ? start + i : ENV_W_SAMPLES - 1;
        double rel;
        for (j = lo; j <= hi; j++) acc += ws->hann_d[j];
        rel = fabs((double)ws->den_tab[i] - acc) / acc;
        if (rel > max_rel) { max_rel = rel; worst = i; }
        if (acc < min_val) min_val = acc;
    }
    printf("F3a: max relative error of den_tab against the direct double convolution %.3e (at i = %d); smallest den %.1f\n", max_rel, worst, min_val);
    CHECK(max_rel <= 1e-6, "den_tab relative error %.3e > 1e-6", max_rel);
    CHECK(min_val > 1e-12 && min_val > 900.0, "smallest den %.1f (the guard never fires: > 900 expected)", min_val);

    /* and against the FFT convolution the reference mode still runs (informational: its own float error is the larger) */
    {
        for (i = 0; i < N_TX; i++) { ws->den_cf[i].r = 1.0f; ws->den_cf[i].i = 0.0f; }
        fft_convolve_same(ws->fwd, ws->inv, N_FFT, ws->den_cf, N_TX, ws->win_spec, ENV_W_SAMPLES, ws->den_c, ws->scratch_a, ws->scratch_full);
        {
            double mx = 0.0;
            for (i = 0; i < N_TX; i++) { double d = fabs((double)ws->den_c[i].r - (double)ws->den_tab[i]) / ws->den_tab[i]; if (d > mx) mx = d; }
            printf("F3a: (info) max relative difference den_tab vs the FFT convolution of ones %.3e\n", mx);
        }
    }
}

/* ---- F3b ----------------------------------------------------------------------------------------------------------- */
static void test_f3b(workspace_t* ws)
{
    uint8_t tones[SUBFEAS_NUM_SYMBOLS];
    int pat, i;
    float* fft_out = (float*)malloc(sizeof(float) * N_TX);
    unsigned rng = 12345u;
    for (pat = 0; pat < 3; pat++) {
        double max_abs = 0.0;
        for (i = 0; i < SUBFEAS_NUM_SYMBOLS; i++) {
            rng = rng * 1664525u + 1013904223u;
            tones[i] = (uint8_t)(pat == 0 ? 0 : pat == 1 ? 7 : (rng >> 24) % 8);
        }
        compute_smoothed_track_fft(ws, tones);
        for (i = 0; i < N_TX; i++) fft_out[i] = ws->smoothed[i].r;
        compute_smoothed_track_closed(ws, tones);
        for (i = 0; i < N_TX; i++) { double d = fabs((double)ws->smoothed[i].r - (double)fft_out[i]); if (d > max_abs) max_abs = d; }
        printf("F3b: pattern %d: max |closed form - FFT| = %.3e\n", pat, max_abs);
        CHECK(max_abs <= 1e-4, "pattern %d: closed form differs from the FFT convolution by %.3e > 1e-4", pat, max_abs);
        if (pat == 1) { /* all 7: the interior is exactly 7 (unit-sum pulse) to float precision */
            double mid = ws->smoothed[N_TX / 2].r;
            CHECK(fabs(mid - 7.0) < 1e-5, "all-7 interior value %.9f", mid);
        }
    }
    free(fft_out);
}

/* ---- F1 ------------------------------------------------------------------------------------------------------------ */
static double gauss_rng(unsigned* st)
{
    double u1, u2;
    *st = *st * 1664525u + 1013904223u; u1 = ((*st >> 8) + 1.0) / 16777217.0;
    *st = *st * 1664525u + 1013904223u; u2 = (*st >> 8) / 16777216.0;
    return sqrt(-2.0 * log(u1)) * cos(2.0 * M_PI * u2);
}

static void test_f1(workspace_t* ws, double drift_true_hz_s, double freq_hz, double sigma, unsigned seed, const char* name)
{
    static float pcm[SUBFEAS_PCM_LEN], xr[SUBFEAS_PCM_LEN], xi[SUBFEAS_PCM_LEN];
    uint8_t tones[SUBFEAS_NUM_SYMBOLS];
    const int embed_start = 5000;
    int i, kf, same_bin = 0, best_kf_new = 0, best_kf_full = 0;
    double best_new = -1.0, best_full = -1.0;
    double max_dv = 0.0, peak = 0.0, worst_kf_dv = 0.0;
    unsigned st = seed;
    kiss_fft_cpx* y0 = ws->scratch_a;

    for (i = 0; i < SUBFEAS_NUM_SYMBOLS; i++) tones[i] = (uint8_t)((i * 5 + 3) % 8);
    memset(pcm, 0, sizeof(pcm));
    compute_smoothed_track(ws, tones);
    r_fit_drift(ws, drift_true_hz_s, ws->r_unit);
    apply_freq_shift(ws->r_unit, N_TX, freq_hz + 0.7, ws->r_base);
    for (i = 0; i < N_TX; i++) pcm[embed_start + i] = 0.1f * ws->r_base[i].r;
    for (i = 0; i < SUBFEAS_PCM_LEN; i++) pcm[i] += (float)(sigma * gauss_rng(&st));
    if (ft8_subfeas_compute_analytic(pcm, xr, xi) != 0) { CHECK(0, "compute_analytic failed"); return; }

    /* the product at the held dt, mixed with the drift-0 template shifted by freq_hz (what step 2 starts from) */
    r_fit_drift(ws, 0.0, ws->r_unit);
    fill_shift_table(ws, freq_hz);
    apply_freq_shift_cached(ws, ws->r_unit, N_TX, ws->r_base);
    {
        cf32* r0 = (cf32*)malloc(sizeof(cf32) * N_TX);
        memcpy(r0, ws->r_base, sizeof(cf32) * N_TX);
        decimate_product_fused(xr + embed_start, xi + embed_start, r0, y0);
        drift_chirp_power_init(ws, -FDOT_N_STEPS);
        for (kf = -FDOT_N_STEPS; kf <= FDOT_N_STEPS; kf++) {
            double f_full, v_full, f_new, v_new;
            if (kf > -FDOT_N_STEPS) drift_chirp_power_step(ws);
            /* the new path (writes scratch_search) */
            drift_search_eval(ws, y0, ws->chirp_p, &f_new, &v_new);
            /* the full rebuild (the reference's step-2 body) */
            r_fit_drift(ws, kf * SUBFEAS_FDOT_STEP_HZ_S, ws->r_unit);
            apply_freq_shift_cached(ws, ws->r_unit, N_TX, ws->r_base);
            freq_search_fused(ws, xr + embed_start, xi + embed_start, ws->r_base, SUBFEAS_DF_RANGE_HZ, &f_full, &v_full);
            if (v_full > peak) peak = v_full;
            if (fabs(v_new - v_full) > max_dv) { max_dv = fabs(v_new - v_full); worst_kf_dv = kf; }
            if (f_new == f_full) same_bin++;
            if (v_new > best_new) { best_new = v_new; best_kf_new = kf; }
            if (v_full > best_full) { best_full = v_full; best_kf_full = kf; }
        }
        free(r0);
    }
    printf("F1 [%s]: drift %.3f Hz/s, peak value %.4g: max |value(new) - value(full)| = %.3e = %.3e of the peak (at kf = %.0f); argmax bin equal at %d of 41\n",
           name, drift_true_hz_s, peak, max_dv, max_dv / peak, worst_kf_dv, same_bin);
    CHECK(max_dv / peak <= 1e-3, "[%s] value error %.3e of the peak > 1e-3", name, max_dv / peak);
    printf("F1 [%s]: winning drift step: new %d, full rebuild %d\n", name, best_kf_new, best_kf_full);
    CHECK(best_kf_new == best_kf_full, "[%s] the winning drift step differs: new %d, full %d", name, best_kf_new, best_kf_full);
    CHECK(same_bin == 2 * FDOT_N_STEPS + 1, "[%s] the argmax bin differs at %d of 41 drift values", name, 41 - same_bin);
}

int main(void)
{
    workspace_t ws;
    memset(&ws, 0, sizeof(ws));
    if (!workspace_alloc(&ws)) { printf("FAIL: workspace_alloc\n"); return 1; }
    workspace_init_constants(&ws);

    test_f2();
    test_f3a(&ws);
    test_f3b(&ws);
    test_f1(&ws,  0.00, 1500.0, 0.02, 1u, "no drift, SNR high");
    test_f1(&ws,  0.07, 1500.0, 0.05, 2u, "drift +0.07, moderate noise");
    test_f1(&ws, -0.10, 1503.0, 0.10, 3u, "drift -0.10 (the range edge), strong noise");
    test_f1(&ws,  0.035, 800.0, 0.30, 4u, "drift +0.035, weak signal");

    workspace_free(&ws);
    if (g_failures) { printf("%d CHECK(S) FAILED\n", g_failures); return 1; }
    printf("ALL PASS\n");
    return 0;
}
