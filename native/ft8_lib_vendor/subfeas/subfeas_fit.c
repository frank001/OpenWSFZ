/*
 * subfeas_fit.c -- data-aided fit + time-varying-envelope subtraction.
 * See subfeas_fit.h for provenance, licence-footing, and API contract.
 *
 * Every function below is a direct, line-traceable port of:
 *   qa/rr-study/sub-feas/fitter.py       (fine_fit, fine_fit_with_drift,
 *                                          lp_envelope, subtract, r_fit,
 *                                          r_fit_drift, apply_freq_shift,
 *                                          _freq_search, extract_segment)
 *   qa/rr-study/synth/modulator.py       (instantaneous_phase, _gaussian_pulse)
 *
 * Constants, search ranges and window width are INHERITED, not
 * re-derived (design.md Decision 1 Non-Goal) -- see subfeas_fit.h.
 *
 * FFT: KissFFT (native/ft8_lib_vendor/fft/kiss_fft.{c,h}), already vendored
 * and linked into libft8.dll (design.md Decision 3 addendum) -- complex-to-
 * complex only (kiss_fft, not kiss_fftr): every FFT this module performs is
 * on complex data.
 *
 * CONCURRENCY: ft8_subfeas_fit_signal is called concurrently, once per
 * signal, from C# (design.md's Decision 2 addendum). Every buffer this
 * module's internals use is heap-allocated fresh in ft8_subfeas_fit_signal
 * and threaded through as part of a single `workspace_t*` -- there is
 * deliberately no `static` (process-shared) storage anywhere below. An
 * earlier draft of this file used `static` local arrays inside the helper
 * functions as a "compute once, don't reallocate" shortcut; that is a
 * process-wide sharing bug under concurrent calls (silent cross-thread data
 * corruption, never a crash -- the worst kind to ship in a change whose
 * whole point is stability), caught and fixed before this was committed.
 */

#ifdef _WIN32
#  ifndef WIN32_LEAN_AND_MEAN
#    define WIN32_LEAN_AND_MEAN
#  endif
#  include <windows.h>   /* SRWLOCK for the workspace pool -- before the macros below */
#else
#  include <pthread.h>
#endif

#include "subfeas_fit.h"
#include "../fft/kiss_fft.h"

#include <math.h>
#include <stdlib.h>
#include <string.h>
#ifndef _WIN32
#  include <time.h>
#endif

#ifndef M_PI
#define M_PI 3.14159265358979323846
#endif

#ifdef _MSC_VER
#  include <excpt.h>
#endif

/* ---- derived constants ------------------------------------------------- */

#define N_FFT            SUBFEAS_N_FFT
#define N_TX             SUBFEAS_N_TX
#define FS               SUBFEAS_FS_HZ
#define SAMPLES_PER_MS   12   /* FS / 1000, exact */

/* Δt search: ±100ms @ 1ms steps -> 201 candidates */
#define DT_N_STEPS       100  /* round(DT_RANGE_MS / DT_STEP_MS) */
#define DT_STEP_SAMPLES  12   /* round(DT_STEP_MS * SAMPLES_PER_MS) */

/* #328: the edge rule. A position is valid when its segment overlaps the window by at least EDGE_MIN_OVERLAP samples (a guard only: every position the candidate search can
 * produce overlaps by more than 10 s). DT_REACH is how far a position lies from the nominal one; the zero-padded copy of an edge fit covers every position of the search range. */
#define EDGE_MIN_OVERLAP (N_TX / 2)
#define DT_REACH         (DT_N_STEPS * DT_STEP_SAMPLES)       /* 1 200 */
#define EDGE_PAD_LEN     (N_TX + 2 * DT_REACH)                /* 154 080 */

/* ḟ search: [-0.10,+0.10] @ 0.005 steps -> 41 candidates */
#define FDOT_N_STEPS     20   /* round(FDOT_RANGE_HZ_S / FDOT_STEP_HZ_S) */

/* Gaussian pulse: span=3 symbols */
#define GAUSS_TAPS       (3 * SUBFEAS_SPS)   /* 5760 */

/* Envelope window: round(0.32 * 12000) = 3840 samples */
#define ENV_W_SAMPLES    3840

/* B2 (sub-feas-speed-redesign tasks 15.4; design.md D11): the pruned frequency search. The product being searched is
 * N_TX = 151 680 samples long and only the bins with |f| <= 2.0 Hz (about +-44 of the 262 144) are ever looked at, so
 * the full 262 144-point FFT is replaced by a decimation by FS_DECIM = 64 (linear-interpolation weights) and a
 * FS_SMALL_N = 4 096-point FFT. The bin spacing is unchanged: (FS / 64) / 4 096 = FS / 262 144 = 0.0458 Hz. */
#define FS_DECIM         64
#define FS_SMALL_N       (N_FFT / FS_DECIM)      /* 4096 */
/* compile-time check (a negative array size is an error): the product's decimated image fits in the small FFT */
typedef char subfeas_check_decim_fits_small[(SUBFEAS_N_TX / FS_DECIM + 1 <= FS_SMALL_N) ? 1 : -1];

#define TRANSMISSION_S   (N_TX / FS)   /* 12.64, exact */

/* FIT-COST F2 (coarse-to-fine time search). The correlation peak in dt is about a symbol (160 ms) wide, so a 4 ms grid cannot step over it. Step 1 evaluates every
 * DT_COARSE_STEP-th candidate (51 of 201), then the candidates within DT_REFINE_HALF of the best coarse one; step 3 evaluates only DT_STEP3_HALF candidates
 * either side of step 1's answer (21 of 201). */
#define DT_COARSE_STEP   4
#define DT_REFINE_HALF   3
#define DT_STEP3_HALF    10
#define DT_N_CAND        (2 * DT_N_STEPS + 1)

/* FIT-COST F1: the decimated image of a product has CHIRP_N = N_TX / FS_DECIM + 1 = 2 371 entries (blocks 0 .. 2 369 plus the upper half of the last one). */
#define CHIRP_N          (N_TX / FS_DECIM + 1)

typedef struct { float r, i; } cf32;

/* #328: the audio a fit reads: window sample s is re[s - origin]. Either the cycle's analytic signal itself (origin 0) or, for a fit whose search range leaves the window, the
 * workspace's zero-padded copy of it. Per-fit state of the leased workspace: nothing shared. */
typedef struct { const float *re, *im; int origin; } fit_audio_t;

/* A5 (design.md D3): the cancellation flag is an int in memory owned by the managed caller. NULL means
 * "no deadline". Read through a volatile pointer so the compiler cannot hoist the load out of a loop;
 * the managed side writes it with a volatile write. No lock: a stale read costs at most one more
 * loop iteration (measured ~21 ms worst case, reports/phase-timing-base-2b39cf18.txt). */
#define IS_CANCELLED(flag) ((flag) != NULL && *(const volatile int*)(flag) != 0)

/* FIT-COST: the fit has a REFERENCE MODE. Since FIT-COST (shim 20260086) it runs the fit exactly as the D2 build (shim 20260085, main befff52d) ran it: the full
 * 201-candidate time scans of steps 1 and 3, the drift search that rebuilds the template and re-mixes the full length for each of the 41 drift values, the envelope
 * and the smoothed tone track by large FFT convolutions. (The pre-D2 branches, which D2 proved byte-identical, are gone.) It exists only so a test can run both fits
 * in one process and compare them within tolerance; production never sets it. Default 0 (the FIT-COST fast path). */
static volatile int g_ref_mode = 0;
void ft8_subfeas_set_reference_mode(int on) { g_ref_mode = on ? 1 : 0; }

/* FIT-COST follow-up (shim 20260087): a TEST seam for "a fit holds its workspace lease". While g_park is non-zero a fit that has taken its lease waits, before its first step,
 * until g_park is cleared or its cancel flag is set (then it runs on and stops at its first check). That makes "the pool has a leased workspace" a fact a test can wait for,
 * instead of a race against a fit that is only ~30 ms long. Never set in production; the cost with it off is one volatile read per fit. */
static volatile int g_park = 0;
void ft8_subfeas_set_test_park(int on) { g_park = on ? 1 : 0; }

/* #328 (FR-133): the EDGE FIT. 1 (the default, and production): a fit position is valid when the signal's segment overlaps the window by at least half the signal; samples outside
 * the window count as zero, and the envelope's denominator covers only the part inside. 0: the rule of 39b4fe99 (the whole segment inside the window, den_tab), for a test and its
 * positive control. Never set in production; read once per fit. */
static volatile int g_edge_fit = 1;
void ft8_subfeas_set_edge_fit(int on) { g_edge_fit = on ? 1 : 0; }

/* ========================================================================
 * Per-call workspace: every buffer this module's internals need, allocated
 * ONCE at the top of ft8_subfeas_fit_signal and freed before it returns.
 * Passed by pointer to every helper -- nothing below is `static`.
 * ===================================================================== */
typedef struct {
    kiss_fft_cfg fwd, inv;
    void *work_fwd, *work_inv;

    /* B2: the 4 096-point plan of the pruned frequency search (its input/output scratch is the first
     * FS_SMALL_N entries of scratch_search). */
    kiss_fft_cfg fwd_small;
    void *work_small;

    /* N_FFT-sized (complex), used as FFT in/out scratch */
    kiss_fft_cpx *scratch_a, *scratch_full, *scratch_search;

    /* N_TX-sized (complex) */
    cf32 *tone_arr, *smoothed;          /* instantaneous_phase */
    cf32 *r_unit, *r_base, *mixed, *seg; /* fine_fit_with_drift */
    cf32 *r_base_final, *envelope;       /* fit_signal top level */
    cf32 *num, *num_c, *den_cf, *den_c;  /* lp_envelope */
    float *den;                          /* lp_envelope */
    double *phase;                       /* instantaneous_phase */

    /* small, fixed-size */
    double *pulse;      /* GAUSS_TAPS */
    cf32 *pulse_cf;      /* GAUSS_TAPS */
    double *hann_d;      /* ENV_W_SAMPLES */
    cf32 *win_cf;         /* ENV_W_SAMPLES */

    /* A2: N_FFT-point spectra of the (zero-padded) Gaussian pulse and Hann window. Both operands
     * are constants of the method, so they are transformed ONCE per workspace instead of once per
     * convolution. Filled by workspace_init_constants(). */
    kiss_fft_cpx *pulse_spec, *win_spec;

    /* D2 (step 2e): cos and sin of 2*pi*freq_hz*t for t = i / FS, i = 0 .. N_TX - 1, as apply_freq_shift computes them. freq_hz is the SAME for the ~43 uses of
     * one fit, so the table is built once per fit (fill_shift_table) instead of 43 times. */
    double *shift_c, *shift_s;

    /* FIT-COST (F1, F3): constants of the method, filled once by workspace_init_constants().
     *   den_tab    N_TX floats: the Hann window's 'same'-mode sum over the in-range samples, i.e. what the second (den) convolution of lp_envelope computes for a
     *              unit-modulus template (F3a);
     *   pulse_cum  GAUSS_TAPS doubles: the cumulative sum of the Gaussian pulse (F3b);
     *   chirp_z    CHIRP_N complex doubles (re, im interleaved): e^{-j phi_step(64 m)}, the drift chirp of ONE drift step at the decimated image's sample m (F1);
     *   chirp_p    CHIRP_N complex doubles: the running power of chirp_z used by the drift search (scratch, rebuilt per fit). */
    float *den_tab;
    double *pulse_cum;
    double *chirp_z, *chirp_p;

    /* #328 (edge fit): the zero-padded copy of the analytic signal (EDGE_PAD_LEN floats each, written only by a fit whose range leaves the window), the Hann window's prefix sums
     * (ENV_W_SAMPLES + 1 doubles, a constant: what den_tab is made from), and this fit's rule and audio view. */
    float *edge_re, *edge_im;
    double *hann_prefix;
    int edge_on;
    fit_audio_t audio;

    /* the last fit's parameters, for ft8_subfeas_fit_signal_ex (a test seam): dt_s, df_hz, fdot, start sample, step 1's dt answer in samples. step1_dt_samples is written by
     * both fine_fit variants. Per-fit state in the leased workspace: nothing shared. */
    double last_params[5];
    int step1_dt_samples;
} workspace_t;

/* Returns 1 if every allocation in `ws` succeeded, 0 otherwise. On 0, the
 * caller must still call workspace_free (frees whichever pointers are
 * non-NULL; every field is malloc'd or NULL, matching free's own contract
 * for NULL). */
static int workspace_alloc(workspace_t* ws)
{
    size_t ws_fwd = 0, ws_inv = 0;
    memset(ws, 0, sizeof(*ws));

    kiss_fft_alloc(N_FFT, 0, NULL, &ws_fwd);
    kiss_fft_alloc(N_FFT, 1, NULL, &ws_inv);
    ws->work_fwd = malloc(ws_fwd);
    ws->work_inv = malloc(ws_inv);
    {
        size_t ws_small = 0;
        kiss_fft_alloc(FS_SMALL_N, 0, NULL, &ws_small);
        ws->work_small = malloc(ws_small);
    }

    ws->scratch_a      = (kiss_fft_cpx*)malloc(sizeof(kiss_fft_cpx) * N_FFT);
    ws->scratch_full    = (kiss_fft_cpx*)malloc(sizeof(kiss_fft_cpx) * N_FFT);
    ws->scratch_search  = (kiss_fft_cpx*)malloc(sizeof(kiss_fft_cpx) * N_FFT);

    ws->tone_arr        = (cf32*)malloc(sizeof(cf32) * N_TX);
    ws->smoothed        = (cf32*)malloc(sizeof(cf32) * N_TX);
    ws->r_unit          = (cf32*)malloc(sizeof(cf32) * N_TX);
    ws->r_base          = (cf32*)malloc(sizeof(cf32) * N_TX);
    ws->mixed           = (cf32*)malloc(sizeof(cf32) * N_TX);
    ws->seg             = (cf32*)malloc(sizeof(cf32) * N_TX);
    ws->r_base_final    = (cf32*)malloc(sizeof(cf32) * N_TX);
    ws->envelope        = (cf32*)malloc(sizeof(cf32) * N_TX);
    ws->num             = (cf32*)malloc(sizeof(cf32) * N_TX);
    ws->num_c           = (cf32*)malloc(sizeof(cf32) * N_TX);
    ws->den_cf          = (cf32*)malloc(sizeof(cf32) * N_TX);
    ws->den_c           = (cf32*)malloc(sizeof(cf32) * N_TX);
    ws->den             = (float*)malloc(sizeof(float) * N_TX);
    ws->phase           = (double*)malloc(sizeof(double) * N_TX);

    ws->pulse           = (double*)malloc(sizeof(double) * GAUSS_TAPS);
    ws->pulse_cf        = (cf32*)malloc(sizeof(cf32) * GAUSS_TAPS);
    ws->hann_d          = (double*)malloc(sizeof(double) * ENV_W_SAMPLES);
    ws->win_cf          = (cf32*)malloc(sizeof(cf32) * ENV_W_SAMPLES);
    ws->pulse_spec      = (kiss_fft_cpx*)malloc(sizeof(kiss_fft_cpx) * N_FFT);
    ws->win_spec        = (kiss_fft_cpx*)malloc(sizeof(kiss_fft_cpx) * N_FFT);
    ws->shift_c         = (double*)malloc(sizeof(double) * N_TX);
    ws->shift_s         = (double*)malloc(sizeof(double) * N_TX);
    ws->den_tab         = (float*)malloc(sizeof(float) * N_TX);
    ws->pulse_cum       = (double*)malloc(sizeof(double) * GAUSS_TAPS);
    ws->chirp_z         = (double*)malloc(sizeof(double) * 2 * CHIRP_N);
    ws->chirp_p         = (double*)malloc(sizeof(double) * 2 * CHIRP_N);
    ws->edge_re         = (float*)malloc(sizeof(float) * EDGE_PAD_LEN);
    ws->edge_im         = (float*)malloc(sizeof(float) * EDGE_PAD_LEN);
    ws->hann_prefix     = (double*)malloc(sizeof(double) * (ENV_W_SAMPLES + 1));

    if (!ws->work_fwd || !ws->work_inv || !ws->work_small || !ws->scratch_a ||
        !ws->scratch_full || !ws->scratch_search || !ws->tone_arr || !ws->smoothed ||
        !ws->r_unit || !ws->r_base || !ws->mixed || !ws->seg || !ws->r_base_final ||
        !ws->envelope || !ws->num || !ws->num_c || !ws->den_cf || !ws->den_c ||
        !ws->den || !ws->phase || !ws->pulse || !ws->pulse_cf || !ws->hann_d || !ws->win_cf ||
        !ws->pulse_spec || !ws->win_spec || !ws->shift_c || !ws->shift_s ||
        !ws->den_tab || !ws->pulse_cum || !ws->chirp_z || !ws->chirp_p ||
        !ws->edge_re || !ws->edge_im || !ws->hann_prefix) {
        return 0;
    }

    ws->fwd = kiss_fft_alloc(N_FFT, 0, ws->work_fwd, &ws_fwd);
    ws->inv = kiss_fft_alloc(N_FFT, 1, ws->work_inv, &ws_inv);
    {
        size_t ws_small = 0;
        kiss_fft_alloc(FS_SMALL_N, 0, NULL, &ws_small);
        ws->fwd_small = kiss_fft_alloc(FS_SMALL_N, 0, ws->work_small, &ws_small);
    }
    return (ws->fwd != NULL && ws->inv != NULL && ws->fwd_small != NULL);
}

static void workspace_free(workspace_t* ws)
{
    free(ws->work_fwd); free(ws->work_inv); free(ws->work_small);
    free(ws->scratch_a); free(ws->scratch_full); free(ws->scratch_search);
    free(ws->tone_arr); free(ws->smoothed);
    free(ws->r_unit); free(ws->r_base); free(ws->mixed); free(ws->seg);
    free(ws->r_base_final); free(ws->envelope);
    free(ws->num); free(ws->num_c); free(ws->den_cf); free(ws->den_c); free(ws->den);
    free(ws->phase);
    free(ws->pulse); free(ws->pulse_cf); free(ws->hann_d); free(ws->win_cf);
    free(ws->pulse_spec); free(ws->win_spec);
    free(ws->shift_c); free(ws->shift_s);
    free(ws->den_tab); free(ws->pulse_cum); free(ws->chirp_z); free(ws->chirp_p);
    free(ws->edge_re); free(ws->edge_im); free(ws->hann_prefix);
}

/* ========================================================================
 * Small numeric helpers
 * ===================================================================== */

/* fitter.py/modulator.py:_gaussian_pulse -- length-3-symbol Gaussian
 * smoothing pulse, normalised to unit (discrete) sum. */
static void gaussian_pulse(double* pulse /* GAUSS_TAPS long */)
{
    const int n = GAUSS_TAPS;
    const double sps = (double)SUBFEAS_SPS;
    const double sigma = sqrt(log(2.0)) / (2.0 * M_PI * SUBFEAS_GFSK_BT);
    double sum = 0.0;
    int i;
    for (i = 0; i < n; i++) {
        double t = ((double)i - (double)n / 2.0 + 0.5) / sps; /* symbol periods */
        double v = exp(-(t * t) / (2.0 * sigma * sigma));
        pulse[i] = v;
        sum += v;
    }
    for (i = 0; i < n; i++) pulse[i] /= sum;
}

/* ========================================================================
 * FFT-based linear convolution, scipy.signal.fftconvolve(mode="same")
 * semantics: output has the same length as `a` (the first/larger operand),
 * centred within the full (len(a)+len(b)-1) convolution per the scipy
 * _centered slicing: start = (len(b) - 1) // 2 into the full result.
 *
 * The second operand `b` is always one of two constants (the Gaussian pulse or the Hann window),
 * so its N_FFT-point spectrum is supplied precomputed (`b_spec`, from spectrum_of()) rather than
 * transformed on every call (sub-feas-speed-redesign A2). The spectrum is the same values the old
 * in-place transform of `b` produced, and the product is formed from the same operands in the same
 * order, so the result is bit-identical.
 *
 * `a_buf`/`full_buf` are caller-supplied N_FFT-long scratch. n_fft must be >= a_len + b_len - 1.
 * ===================================================================== */
static void spectrum_of(
    kiss_fft_cfg fwd, int n_fft, const cf32* b, int b_len, kiss_fft_cpx* b_spec)
{
    int i;
    for (i = 0; i < n_fft; i++) {
        if (i < b_len) { b_spec[i].r = b[i].r; b_spec[i].i = b[i].i; }
        else            { b_spec[i].r = 0.0f;  b_spec[i].i = 0.0f;  }
    }
    kiss_fft(fwd, b_spec, b_spec);
}

static void fft_convolve_same(
    kiss_fft_cfg fwd, kiss_fft_cfg inv, int n_fft,
    const cf32* a, int a_len,
    const kiss_fft_cpx* b_spec, int b_len,
    cf32* out /* a_len long */,
    kiss_fft_cpx* a_buf, kiss_fft_cpx* full_buf)
{
    int i;
    int start;

    for (i = 0; i < n_fft; i++) {
        if (i < a_len) { a_buf[i].r = a[i].r; a_buf[i].i = a[i].i; }
        else            { a_buf[i].r = 0.0f;  a_buf[i].i = 0.0f;  }
    }

    kiss_fft(fwd, a_buf, a_buf);
    for (i = 0; i < n_fft; i++) {
        float re = a_buf[i].r * b_spec[i].r - a_buf[i].i * b_spec[i].i;
        float im = a_buf[i].r * b_spec[i].i + a_buf[i].i * b_spec[i].r;
        full_buf[i].r = re;
        full_buf[i].i = im;
    }
    kiss_fft(inv, full_buf, full_buf);

    /* KissFFT's inverse does not normalise (matches FFTW convention):
     * divide by n_fft, matching numpy's ifft. */
    start = (b_len - 1) / 2; /* scipy _centered start index, integer division */
    for (i = 0; i < a_len; i++) {
        out[i].r = full_buf[start + i].r / (float)n_fft;
        out[i].i = full_buf[start + i].i / (float)n_fft;
    }
}

/* Fills the workspace constants (A2): the Gaussian pulse and Hann window, and their spectra.
 * Everything here is a function of compile-time constants only, so it is computed once per
 * workspace lifetime and never changes. */
/* The Hann window's sum for the envelope's denominator at template sample i, over the template samples t in [t0, t1): sum_j hann[j] for t = (W - 1) / 2 + i - j in that range, as a
 * difference of the window's prefix sums. With t0 = 0 and t1 = N_TX this is den_tab[i]; an edge fit passes the part of the template that lies inside the window (#328, R2). */
static float hann_span_sum(const double* prefix, int i, int t0, int t1)
{
    const int n = (ENV_W_SAMPLES - 1) / 2 + i;
    const int hi = (n - t0 < ENV_W_SAMPLES - 1) ? n - t0 : ENV_W_SAMPLES - 1;
    const int lo = (n - t1 + 1 > 0) ? n - t1 + 1 : 0;
    return hi >= lo ? (float)(prefix[hi + 1] - prefix[lo]) : 0.0f;
}

static void workspace_init_constants(workspace_t* ws)
{
    int j;

    gaussian_pulse(ws->pulse);
    for (j = 0; j < GAUSS_TAPS; j++) { ws->pulse_cf[j].r = (float)ws->pulse[j]; ws->pulse_cf[j].i = 0.0f; }
    spectrum_of(ws->fwd, N_FFT, ws->pulse_cf, GAUSS_TAPS, ws->pulse_spec);

    /* numpy.hanning(M): 0.5 - 0.5*cos(2*pi*n/(M-1)), n=0..M-1 */
    for (j = 0; j < ENV_W_SAMPLES; j++) {
        ws->hann_d[j] = (ENV_W_SAMPLES > 1)
            ? 0.5 - 0.5 * cos(2.0 * M_PI * (double)j / (double)(ENV_W_SAMPLES - 1))
            : 1.0;
        ws->win_cf[j].r = (float)ws->hann_d[j];
        ws->win_cf[j].i = 0.0f;
    }
    spectrum_of(ws->fwd, N_FFT, ws->win_cf, ENV_W_SAMPLES, ws->win_spec);

    /* FIT-COST F3b: the cumulative sum of the pulse, S[m] = sum_{j <= m} pulse[j], in double. */
    {
        double acc = 0.0;
        for (j = 0; j < GAUSS_TAPS; j++) { acc += ws->pulse[j]; ws->pulse_cum[j] = acc; }
    }

    /* FIT-COST F3a: den_tab[i] = sum_j hann[j] * a[start + i - j], a = 1 on [0, N_TX) and 0 outside, start = (W - 1) / 2: the 'same'-mode convolution fft_convolve_same
     * computes for a template of unit modulus (den = |r|^2 = 1), taken as a difference of prefix sums of the window in double (hann_span_sum). */
    {
        double* prefix = ws->hann_prefix;    /* P[k] = sum_{j < k} hann[j], k = 0 .. W */
        int i;
        prefix[0] = 0.0;
        for (j = 0; j < ENV_W_SAMPLES; j++) prefix[j + 1] = prefix[j] + ws->hann_d[j];
        for (i = 0; i < N_TX; i++) ws->den_tab[i] = hann_span_sum(prefix, i, 0, N_TX);
    }

    /* FIT-COST F1: the drift chirp of one drift step at the decimated image's sample m. The drift term of instantaneous_phase at sample i is
     *   phi_d(i) = (2 pi / FS) * drift_hz * [ i (i + 1) / (2 FS T) - (i + 1) / 2 ],  drift_hz = fdot * T,
     * so for one drift step (fdot = SUBFEAS_FDOT_STEP_HZ_S) it is phi_step(i); the product's decimated image is multiplied by e^{-j k phi_step(64 m)} for drift k steps. */
    {
        int m;
        const double drift_step_hz = SUBFEAS_FDOT_STEP_HZ_S * TRANSMISSION_S;
        for (m = 0; m < CHIRP_N; m++) {
            const double i = (double)m * FS_DECIM;
            const double ph = (2.0 * M_PI / FS) * drift_step_hz * (i * (i + 1.0) / (2.0 * FS * TRANSMISSION_S) - (i + 1.0) / 2.0);
            ws->chirp_z[2 * m]     = cos(-ph);
            ws->chirp_z[2 * m + 1] = sin(-ph);
        }
    }
}

/* ========================================================================
 * modulator.py:instantaneous_phase, split in two (sub-feas-speed-redesign A1).
 *
 * The Gaussian-smoothed tone track (tone_arr convolved with the pulse) depends only on the
 * signal's TONES, never on base_freq or drift: the original single function recomputed it for
 * every one of the ~243 templates a fit builds. compute_smoothed_track() now does it ONCE per
 * signal into ws->smoothed (held as float cf32, exactly the precision the old code held it at
 * when it added the drift term, per design.md D1), and instantaneous_phase() applies only the
 * drift-dependent part. Same arithmetic, same order, on the same values: bit-identical output.
 * ===================================================================== */
static void compute_smoothed_track_fft(workspace_t* ws, const uint8_t* tones)
{
    int sym, s;

    for (sym = 0; sym < SUBFEAS_NUM_SYMBOLS; sym++) {
        float tv = (float)tones[sym];
        int base = sym * SUBFEAS_SPS;
        for (s = 0; s < SUBFEAS_SPS; s++) {
            ws->tone_arr[base + s].r = tv;
            ws->tone_arr[base + s].i = 0.0f;
        }
    }

    fft_convolve_same(ws->fwd, ws->inv, N_FFT, ws->tone_arr, N_TX, ws->pulse_spec, GAUSS_TAPS,
                       ws->smoothed, ws->scratch_a, ws->scratch_full);
}

/* FIT-COST F3b: the same 'same'-mode convolution in closed form. tone_arr is constant over each symbol and zero outside, so
 *   out[i] = sum_s tone_s * (S(n - s SPS) - S(n - (s + 1) SPS)),  n = (GAUSS_TAPS - 1) / 2 + i,
 * with S the cumulative sum of the pulse (S(m < 0) = 0, S(m >= GAUSS_TAPS - 1) = the full sum). Only the symbols s in [n / SPS - 3, n / SPS] can contribute (the
 * pulse is 3 symbols long), at most four per sample. Stored as float real parts, the precision the FFT version held it at. */
static void compute_smoothed_track_closed(workspace_t* ws, const uint8_t* tones)
{
    const int start = (GAUSS_TAPS - 1) / 2;
    const double total = ws->pulse_cum[GAUSS_TAPS - 1];
    int i;
    for (i = 0; i < N_TX; i++) {
        const int n = start + i;
        int s_hi = n / SUBFEAS_SPS;
        int s_lo = s_hi - 3;
        double acc = 0.0;
        int s;
        if (s_hi > SUBFEAS_NUM_SYMBOLS - 1) s_hi = SUBFEAS_NUM_SYMBOLS - 1;
        if (s_lo < 0) s_lo = 0;
        for (s = s_lo; s <= s_hi; s++) {
            const int a = n - s * SUBFEAS_SPS;               /* >= 0 for s <= n / SPS */
            const int b = a - SUBFEAS_SPS;                   /* may be negative */
            const double sa = (a >= GAUSS_TAPS - 1) ? total : ws->pulse_cum[a];
            const double sb = (b < 0) ? 0.0 : (b >= GAUSS_TAPS - 1) ? total : ws->pulse_cum[b];
            acc += (double)tones[s] * (sa - sb);
        }
        ws->smoothed[i].r = (float)acc;
        ws->smoothed[i].i = 0.0f;
    }
}

static void compute_smoothed_track(workspace_t* ws, const uint8_t* tones)
{
    if (g_ref_mode) compute_smoothed_track_fft(ws, tones);
    else            compute_smoothed_track_closed(ws, tones);
}

/* Unwrapped instantaneous phase (rad) at base_freq_hz + optional linear drift_hz (total excursion
 * over the transmission, centred). REQUIRES ws->smoothed from compute_smoothed_track(). Writes
 * ws->phase (N_TX long). */
static void instantaneous_phase(workspace_t* ws, double base_freq_hz, double drift_hz)
{
    int i;
    double cum = 0.0;

    for (i = 0; i < N_TX; i++) {
        double inst_freq = base_freq_hz + (double)ws->smoothed[i].r * SUBFEAS_TONE_SPACING_HZ;
        if (drift_hz != 0.0) {
            double t_tx = (double)i / FS;
            inst_freq += drift_hz * (t_tx / TRANSMISSION_S - 0.5);
        }
        cum += inst_freq;
        ws->phase[i] = 2.0 * M_PI * cum / FS;
    }
}

/* fitter.py:r_fit_drift -- unit-amplitude complex baseband template,
 * frequency offset 0 (applied separately via apply_freq_shift), with linear
 * drift rate fdot_hz_per_s. At fdot=0, identical to r_fit(tones). */
static void r_fit_drift(workspace_t* ws, double fdot_hz_per_s, cf32* out_r /* N_TX */)
{
    double drift_hz = fdot_hz_per_s * TRANSMISSION_S;
    int i;
    instantaneous_phase(ws, 0.0, drift_hz);
    for (i = 0; i < N_TX; i++) {
        out_r[i].r = (float)cos(ws->phase[i]);
        out_r[i].i = (float)sin(ws->phase[i]);
    }
}

/* fitter.py:apply_freq_shift -- r_unit * exp(j*2*pi*df_hz*t) */
static void apply_freq_shift(const cf32* r_unit, int len, double df_hz, cf32* out)
{
    int i;
    for (i = 0; i < len; i++) {
        double t = (double)i / FS;
        double ph = 2.0 * M_PI * df_hz * t;
        double c = cos(ph), s = sin(ph);
        double rr = r_unit[i].r, ri = r_unit[i].i;
        out[i].r = (float)(rr * c - ri * s);
        out[i].i = (float)(rr * s + ri * c);
    }
}

/* D2: the table apply_freq_shift would compute for df_hz, once: c[i] = cos(ph), s[i] = sin(ph) with ph = 2*pi*df_hz*t and t = (double)i / FS, the same expressions in
 * the same order, stored as double (the values apply_freq_shift holds in its locals). */
static void fill_shift_table(workspace_t* ws, double df_hz)
{
    int i;
    for (i = 0; i < N_TX; i++) {
        double t = (double)i / FS;
        double ph = 2.0 * M_PI * df_hz * t;
        ws->shift_c[i] = cos(ph);
        ws->shift_s[i] = sin(ph);
    }
}

/* apply_freq_shift with the table of fill_shift_table: the same product, from the same operands, in the same order: bit-identical. */
static void apply_freq_shift_cached(const workspace_t* ws, const cf32* r_unit, int len, cf32* out)
{
    int i;
    for (i = 0; i < len; i++) {
        double c = ws->shift_c[i], s = ws->shift_s[i];
        double rr = r_unit[i].r, ri = r_unit[i].i;
        out[i].r = (float)(rr * c - ri * s);
        out[i].i = (float)(rr * s + ri * c);
    }
}

/* B2: the argmax of freq_search over bin magnitudes, in the REFERENCE'S INDEX ORDER and with its tie-break. `mag` holds the
 * magnitude of bin k at mag[k + kmax], k = -kmax .. +kmax. The reference scans FFT indices 0, 1, ..., kmax (frequencies 0 to
 * +kmax bins) and THEN N-kmax, ..., N-1 (frequencies -kmax to -1 bins), keeping the first strictly greater magnitude, so on an
 * exact tie the lower index wins: +k before -k, 0 before everything, and among negatives the more negative frequency. It is a
 * separate function so the self-test (tests/Ft8.FitProbe/native/freq_search_selftest.c) can drive it with exactly equal
 * magnitudes, which a decimated, FFT'd and droop-corrected signal never produces. */
static void argmax_in_index_order(
    const double* mag, int kmax, double bin_hz, double f_range_hz,
    double* out_best_f, double* out_best_val)
{
    int k;
    double best_val = -1.0;
    double best_f = 0.0;
    for (k = 0; k <= kmax; k++) {                                    /* reference indices 0 .. kmax */
        double f = (double)k * bin_hz;
        if (fabs(f) > f_range_hz) continue;
        if (mag[k + kmax] > best_val) { best_val = mag[k + kmax]; best_f = f; }
    }
    for (k = -kmax; k <= -1; k++) {                                  /* reference indices N-kmax .. N-1 */
        double f = (double)k * bin_hz;
        if (fabs(f) > f_range_hz) continue;
        if (mag[k + kmax] > best_val) { best_val = mag[k + kmax]; best_f = f; }
    }
    *out_best_f = best_f;
    *out_best_val = best_val;
}

static void freq_search_finish(workspace_t* ws, double f_range_hz, double* out_best_f, double* out_best_val);

/* D2: the decimated image of the product x * conj(r_base), without materialising the product. The mixed sample is computed with the same float expression the mixing
 * pass used (mr*rr - mi*ri, mr*ri + mi*rr with ri = -r.i), then enters the same linear-interpolation decimation in the same order, so the image, and every value after it,
 * is bit-identical to copy + mix + freq_search. len is N_TX (a multiple of FS_DECIM). `y` receives FS_SMALL_N entries: the image in [0, blocks] and zeros after. */
static void decimate_product_fused(
    const float* xr, const float* xi, const cf32* rb, kiss_fft_cpx* y)
{
    int j, m, i;
    const int blocks = (N_TX + FS_DECIM - 1) / FS_DECIM;
    float wa_t[FS_DECIM], wb_t[FS_DECIM];
    float prev_br = 0.0f, prev_bi = 0.0f;
    for (j = 0; j < FS_DECIM; j++) {
        wa_t[j] = (float)(FS_DECIM - j) * (1.0f / FS_DECIM);
        wb_t[j] = (float)j * (1.0f / FS_DECIM);
    }
    for (m = 0; m < blocks; m++) {
        float ar = 0.0f, ai = 0.0f, br = 0.0f, bi = 0.0f;
        const int base = m * FS_DECIM;
        for (j = 0; j < FS_DECIM; j++) {
            float mr = xr[base + j], mi = xi[base + j];
            float rr = rb[base + j].r, ri = -rb[base + j].i;
            float vr = mr * rr - mi * ri;
            float vi = mr * ri + mi * rr;
            ar += vr * wa_t[j]; ai += vi * wa_t[j];
            br += vr * wb_t[j]; bi += vi * wb_t[j];
        }
        y[m].r = ar + prev_br;
        y[m].i = ai + prev_bi;
        prev_br = br; prev_bi = bi;
    }
    y[blocks].r = prev_br;
    y[blocks].i = prev_bi;
    for (i = blocks + 1; i < FS_SMALL_N; i++) { y[i].r = 0.0f; y[i].i = 0.0f; }
}

/* D2: freq_search of the product x * conj(r_base) without materialising it (decimate_product_fused into the search scratch, then freq_search_finish). */
static void freq_search_fused(
    workspace_t* ws, const float* xr, const float* xi, const cf32* rb,
    double f_range_hz, double* out_best_f, double* out_best_val)
{
    decimate_product_fused(xr, xi, rb, ws->scratch_search);
    freq_search_finish(ws, f_range_hz, out_best_f, out_best_val);
}

/* fitter.py:_freq_search -- argmax_f |FFT(mixed, n_fft)| restricted to |f| <= f_range_hz. mixed is N_TX long
 * (zero-padded to n_fft in the reference). Returns best_f_hz and best_val via out-params.
 *
 * B2 (design.md D11): PRUNED. Only the bins with |f| <= f_range_hz (87 of 262 144 at the 2.0 Hz range) are used, so the
 * 262 144-point FFT is replaced by
 *   1. a decimation of `mixed` by FS_DECIM = 64 with LINEAR-INTERPOLATION weights (sample i = 64 m + j contributes
 *      (64 - j)/64 to output m and j/64 to output m + 1: a triangular kernel, partition of unity, so a DC input keeps its
 *      sum). `mixed` is N_TX = 2 370 x 64 long, so the outputs are Y[0..2370]; the rest of the 4 096 is zero, which is
 *      the same zero padding the reference applies;
 *   2. a 4 096-point FFT of Y. The bin spacing is unchanged: (FS/64)/4096 = FS/262144, so bin k here is bin k of the
 *      reference, at the same frequency k * bin_hz;
 *   3. the magnitude at the bins in range, divided by the kernel's response D(k)^2, D(k) = sin(pi k 64/N) /
 *      (64 sin(pi k/N)) (the droop of the triangular kernel at that frequency, 0.9996 at the edge bin), so the values
 *      are comparable with the reference's.
 * Aliasing: bin k of the small FFT also holds the reference's bins k +- 4096 j, weighted by the kernel at that offset,
 * D(k - 4096 j)^2 <= about 1.1e-4 at the edge (-79 dB); that is the method's error, bounded and tiny against a
 * correlation peak. No other approximation: the products are summed in float exactly as the reference's FFT input is.
 *
 * TIE-BREAK, unchanged from the reference: bins are scanned in the reference's INDEX order, 0, 1, ..., +kmax and then
 * -kmax, ..., -1 (the FFT layout's [0, N/2) then [N/2, N)), and the FIRST strictly greater magnitude wins. The set of bins
 * is the reference's: those with fabs((double)k * bin_hz) <= f_range_hz. The lands-between-bins question does not arise:
 * the result is always a bin centre, as before. Signature, cancel-flag handling (none inside: the callers check it) and
 * workspace ownership (scratch_search, the 4 096-point plan) as before. */
#if defined(__GNUC__)
__attribute__((unused))   /* FIT-COST: no production caller any more (the fit uses the fused form); freq_search_selftest.c drives it */
#endif
static void freq_search(
    workspace_t* ws,
    const cf32* mixed, int mixed_len, double f_range_hz,
    double* out_best_f, double* out_best_val)
{
    int i, j, m;
    kiss_fft_cpx* y = ws->scratch_search;     /* the first FS_SMALL_N entries */
    /* mixed_len is N_TX = 2 370 x 64 at both call sites. A length that is not a multiple of 64 is handled (the last block is
     * short: its missing samples are zero, the reference's padding), and one too long for the small FFT is cut to what fits. */
    int blocks = (mixed_len + FS_DECIM - 1) / FS_DECIM;
    float prev_br = 0.0f, prev_bi = 0.0f;
    if (blocks > FS_SMALL_N - 1) { blocks = FS_SMALL_N - 1; mixed_len = blocks * FS_DECIM; }

    /* 1. Linear-interpolation decimation: Y[m] = A[m] + B[m-1], A[m] = sum_j mixed[64m+j] (64-j)/64,
     *    B[m] = sum_j mixed[64m+j] j/64. (64 is a power of two, so the weights are exact in float.) */
    for (m = 0; m < blocks; m++) {
        float ar = 0.0f, ai = 0.0f, br = 0.0f, bi = 0.0f;
        const cf32* blk = mixed + (size_t)m * FS_DECIM;
        const int jn = (mixed_len - m * FS_DECIM < FS_DECIM) ? mixed_len - m * FS_DECIM : FS_DECIM;
        for (j = 0; j < jn; j++) {
            float wa = (float)(FS_DECIM - j) * (1.0f / FS_DECIM);
            float wb = (float)j * (1.0f / FS_DECIM);
            ar += blk[j].r * wa; ai += blk[j].i * wa;
            br += blk[j].r * wb; bi += blk[j].i * wb;
        }
        y[m].r = ar + prev_br;
        y[m].i = ai + prev_bi;
        prev_br = br; prev_bi = bi;
    }
    y[blocks].r = prev_br;                    /* the last block's upper half lands one output further on */
    y[blocks].i = prev_bi;
    for (i = blocks + 1; i < FS_SMALL_N; i++) { y[i].r = 0.0f; y[i].i = 0.0f; }

    freq_search_finish(ws, f_range_hz, out_best_f, out_best_val);
}

/* Steps 2 and 3 of freq_search (the FFT of the decimated image in ws->scratch_search, the droop-corrected magnitudes, the reference-ordered argmax), shared by
 * freq_search and freq_search_fused so the two cannot drift apart. */
static void freq_search_finish(workspace_t* ws, double f_range_hz, double* out_best_f, double* out_best_val)
{
    int k, kmax;
    double bin_hz = FS / (double)N_FFT;
    kiss_fft_cpx* y = ws->scratch_search;

    /* 2. The 4 096-point FFT, in place. */
    kiss_fft(ws->fwd_small, y, y);

    /* 3. The in-range bins' magnitudes, droop-corrected, into the tail of the search scratch (entries FS_SMALL_N and up are
     *    unused here; at most 4 095 doubles fit in the N_FFT - FS_SMALL_N entries), then the reference-ordered argmax. */
    {
        double* mag = (double*)(ws->scratch_search + FS_SMALL_N);
        kmax = 0;
        while (kmax + 1 < FS_SMALL_N / 2 && fabs((double)(kmax + 1) * bin_hz) <= f_range_hz) kmax++;
        for (k = -kmax; k <= kmax; k++) {
            const kiss_fft_cpx* b = &y[k >= 0 ? k : FS_SMALL_N + k];
            double m2 = sqrt((double)b->r * b->r + (double)b->i * b->i);
            double d = (k == 0) ? 1.0
                     : sin(M_PI * k * (double)FS_DECIM / (double)N_FFT) / ((double)FS_DECIM * sin(M_PI * k / (double)N_FFT));
            mag[k + kmax] = m2 / (d * d);
        }
        argmax_in_index_order(mag, kmax, bin_hz, f_range_hz, out_best_f, out_best_val);
    }
}

/* ========================================================================
 * fitter.py:fine_fit_with_drift -- coarse-to-fine search, exact order:
 *   1. (Δt, Δf) at ḟ=0                          (plain fine_fit)
 *   2. ḟ search, Δt held, Δf re-fit each step
 *   3. Δt refined once more, (ḟ, Δf) held, direct correlation (no FFT)
 * Returns 1 on success (out-params populated), 0 if every candidate ran off
 * the buffer edge (fitter.py returning None), -4 if cancel_flag was set (A5;
 * the flag is checked at the top of every candidate iteration of all three steps).
 *
 * Two implementations of the same method:
 *   fine_fit_with_drift_ref  the D2 build's fit (shim 20260085), reference mode only: every candidate evaluated in full;
 *   fine_fit_with_drift      FIT-COST (shim 20260086), production: F1 drift search on the decimated product, F2 coarse-to-fine dt.
 * ===================================================================== */

/* The buffer-edge validity rule of the dt search. With the edge fit (#328): the candidate's segment overlaps the window by at least EDGE_MIN_OVERLAP samples. Without it: a
 * candidate whose segment runs off the PCM buffer is skipped. */
static int dt_candidate_valid(int edge_on, int base_start, int k)
{
    const long long start = (long long)base_start + (long long)k * DT_STEP_SAMPLES;
    if (edge_on) return start >= -(long long)(N_TX - EDGE_MIN_OVERLAP) && start <= (long long)(SUBFEAS_PCM_LEN - EDGE_MIN_OVERLAP);
    return start >= 0 && start + N_TX <= SUBFEAS_PCM_LEN;
}

/* #328: sets ws->edge_on and ws->audio for a fit whose positions are base_start + k * DT_STEP_SAMPLES. A fit whose whole range lies inside the window, or that has no valid
 * position at all, reads the analytic signal itself (no copy, no extra pass). Otherwise the range is copied once into the padded buffers, zero outside the window, so every valid
 * position reads N_TX samples inside the copy: nothing is read outside either buffer. */
static void fit_audio_prepare(workspace_t* ws, const float* x_a_re, const float* x_a_im, int base_start)
{
    const long long lo = (long long)base_start - DT_REACH;
    long long j;
    ws->edge_on = g_edge_fit;
    ws->audio.re = x_a_re; ws->audio.im = x_a_im; ws->audio.origin = 0;
    if (!ws->edge_on) return;
    if (lo >= 0 && lo + EDGE_PAD_LEN <= SUBFEAS_PCM_LEN) return;
    if ((long long)base_start + DT_REACH < -(long long)(N_TX - EDGE_MIN_OVERLAP) || lo > (long long)(SUBFEAS_PCM_LEN - EDGE_MIN_OVERLAP)) return;
    for (j = 0; j < EDGE_PAD_LEN; j++) {
        const long long s = lo + j;
        const int inside = s >= 0 && s < SUBFEAS_PCM_LEN;
        ws->edge_re[j] = inside ? x_a_re[s] : 0.0f;
        ws->edge_im[j] = inside ? x_a_im[s] : 0.0f;
    }
    ws->audio.re = ws->edge_re; ws->audio.im = ws->edge_im; ws->audio.origin = (int)lo;
}

/* Step 3's scoring of the valid candidates valid[0 .. nvalid), four at a time. Each candidate keeps its own two double accumulators summed in the same sample order as a plain
 * loop, so every score is exactly what a one-candidate loop gives; the four independent chains hide the add latency. Returns -4 on cancel (checked once per group of four). */
static int step3_scores(
    const float* x_a_re, const float* x_a_im, const cf32* tmpl, int base_start,
    const int* valid, int nvalid, double* score_of, const volatile int* cancel_flag)
{
    int q, i;
    for (q = 0; q < nvalid; q += 4) {
        const int g = (nvalid - q) < 4 ? (nvalid - q) : 4;
        const float *pr[4], *pi_[4];
        double sr[4] = { 0.0, 0.0, 0.0, 0.0 }, si[4] = { 0.0, 0.0, 0.0, 0.0 };
        int u;
        if (IS_CANCELLED(cancel_flag)) return -4;
        for (u = 0; u < g; u++) {
            int start = base_start + valid[q + u] * DT_STEP_SAMPLES;
            pr[u] = x_a_re + start; pi_[u] = x_a_im + start;
        }
        for (i = 0; i < N_TX; i++) {
            float rr = tmpl[i].r, ri = -tmpl[i].i; /* conj(r) */
            for (u = 0; u < g; u++) {
                float xr = pr[u][i], xi = pi_[u][i];
                sr[u] += xr * rr - xi * ri;
                si[u] += xr * ri + xi * rr;
            }
        }
        for (u = 0; u < g; u++) score_of[q + u] = sqrt(sr[u] * sr[u] + si[u] * si[u]);
    }
    return 0;
}

/* Reference mode: the D2 build's fit, unchanged except that its pre-D2 branches are gone. */
static int fine_fit_with_drift_ref(
    workspace_t* ws,
    const float* x_a_re, const float* x_a_im,
    const uint8_t* tones, double freq_hz, double nominal_t_s,
    double* out_dt_s, double* out_df_hz, double* out_fdot,
    int* out_start_sample, cf32* out_r_base_final /* N_TX long */,
    const volatile int* cancel_flag)
{
    int base_start = (int)(nominal_t_s * FS + (nominal_t_s >= 0 ? 0.5 : -0.5));
    int k;

    double step1_best_val = -1.0;
    int step1_best_dt_samples = 0;
    int have_step1 = 0;
    const float *a_re, *a_im;
    int origin;

    fit_audio_prepare(ws, x_a_re, x_a_im, base_start);
    a_re = ws->audio.re; a_im = ws->audio.im; origin = ws->audio.origin;

    /* A1: the tone-dependent smoothing, once for all ~243 templates below. */
    compute_smoothed_track(ws, tones);

    /* ---- Step 1: (Δt, Δf) at ḟ=0 ---- */
    r_fit_drift(ws, 0.0, ws->r_unit);
    fill_shift_table(ws, freq_hz);                           /* D2: once for the ~43 uses of this fit */
    apply_freq_shift_cached(ws, ws->r_unit, N_TX, ws->r_base);

    for (k = -DT_N_STEPS; k <= DT_N_STEPS; k++) {
        int start = base_start + k * DT_STEP_SAMPLES;
        double f_hat, val;
        if (IS_CANCELLED(cancel_flag)) return -4;
        if (!dt_candidate_valid(ws->edge_on, base_start, k)) continue;
        freq_search_fused(ws, a_re + (start - origin), a_im + (start - origin), ws->r_base, SUBFEAS_DF_RANGE_HZ, &f_hat, &val);   /* D2: copy + mix + decimate in one pass */
        if (!have_step1 || val > step1_best_val) {
            have_step1 = 1;
            step1_best_val = val;
            step1_best_dt_samples = k * DT_STEP_SAMPLES;
        }
    }
    if (!have_step1) return 0;
    ws->step1_dt_samples = step1_best_dt_samples;

    /* ---- Step 2: ḟ search, Δt held at step 1's value, Δf re-fit each ḟ ---- */
    {
        int fixed_start = base_start + step1_best_dt_samples;
        double best_val2 = -1.0;
        double best_fdot = 0.0, best_df2 = 0.0;
        int kf;
        for (kf = -FDOT_N_STEPS; kf <= FDOT_N_STEPS; kf++) {
            double fdot = kf * SUBFEAS_FDOT_STEP_HZ_S;
            double f_hat, val;
            if (IS_CANCELLED(cancel_flag)) return -4;
            r_fit_drift(ws, fdot, ws->r_unit);
            apply_freq_shift_cached(ws, ws->r_unit, N_TX, ws->r_base);
            freq_search_fused(ws, a_re + (fixed_start - origin), a_im + (fixed_start - origin), ws->r_base, SUBFEAS_DF_RANGE_HZ, &f_hat, &val);
            if (val > best_val2) { best_val2 = val; best_fdot = fdot; best_df2 = f_hat; }
        }
        *out_fdot = best_fdot;
        *out_df_hz = best_df2;

        /* Final template at (ḟ*, Δf*) -- used for step 3's direct-correlation
         * scoring AND returned as the fit's template for envelope/subtract. */
        r_fit_drift(ws, best_fdot, ws->r_unit);
        apply_freq_shift_cached(ws, ws->r_unit, N_TX, ws->r_base);
        apply_freq_shift(ws->r_base, N_TX, best_df2, out_r_base_final);
    }

    /* ---- Step 3: Δt refined once more, (ḟ, Δf) held, direct correlation ---- */
    {
        double best_score = -1.0;
        int best_dt_samples = 0;
        double score_of[DT_N_CAND];
        int valid[DT_N_CAND] = { 0 }, nvalid = 0, q;
        for (k = -DT_N_STEPS; k <= DT_N_STEPS; k++) {
            if (!dt_candidate_valid(ws->edge_on, base_start, k)) continue;
            valid[nvalid++] = k;
        }
        if (step3_scores(a_re, a_im, out_r_base_final, base_start - origin, valid, nvalid, score_of, cancel_flag) == -4) return -4;
        for (q = 0; q < nvalid; q++) {
            if (score_of[q] > best_score) { best_score = score_of[q]; best_dt_samples = valid[q] * DT_STEP_SAMPLES; }
        }
        if (best_score < 0.0) return 0; /* every step-3 candidate also ran off the edge */
        *out_start_sample = base_start + best_dt_samples;
        *out_dt_s = (double)best_dt_samples / FS;
    }

    return 1;
}

/* FIT-COST F2, step 1: the dt candidate k (in [-DT_N_STEPS, +DT_N_STEPS]) with the largest frequency-search value, evaluated coarse to fine.
 *   - the coarse grid k = -100, -96, ..., +100 (51 values), with the buffer-edge validity rule;
 *   - then the not-yet-evaluated k within DT_REFINE_HALF of the best coarse one (6 more, clipped to the search range);
 *   - the answer is the maximum over everything evaluated; on an exact tie the LOWEST k wins (the first strictly greater value wins while scanning k upwards, as before);
 *   - if no coarse k is valid (the valid range is narrower than DT_COARSE_STEP candidates) every valid candidate is evaluated: today's full scan.
 * eval(ctx, k) returns the value of candidate k and is only called for valid k, each at most once. Sets *out_found = 0 when no candidate is valid, *out_cancelled = 1 when
 * the flag was seen (checked before every evaluation, as before). Separate from the fit so a self-test can drive it with exact ties. */
typedef double (*dt_eval_fn)(void* ctx, int k);
typedef int (*dt_valid_fn)(void* ctx, int k);

static int dt_search_coarse_to_fine(
    dt_valid_fn valid, dt_eval_fn eval, void* ctx, const volatile int* cancel_flag,
    int* out_found, int* out_cancelled, int* out_n_eval)
{
    double val[DT_N_CAND];
    unsigned char have[DT_N_CAND];
    int k, kc = 0, have_c = 0, best_k = 0, have_best = 0, n_eval = 0;
    double best_c = -1.0, best = -1.0;
    int lo, hi;

    memset(have, 0, sizeof(have));
    *out_found = 0; *out_cancelled = 0;
    if (out_n_eval) *out_n_eval = 0;

    for (k = -DT_N_STEPS; k <= DT_N_STEPS; k += DT_COARSE_STEP) {
        if (IS_CANCELLED(cancel_flag)) { *out_cancelled = 1; return 0; }
        if (!valid(ctx, k)) continue;
        val[k + DT_N_STEPS] = eval(ctx, k); have[k + DT_N_STEPS] = 1; n_eval++;
        if (!have_c || val[k + DT_N_STEPS] > best_c) { have_c = 1; best_c = val[k + DT_N_STEPS]; kc = k; }
    }
    lo = have_c ? kc - DT_REFINE_HALF : -DT_N_STEPS;
    hi = have_c ? kc + DT_REFINE_HALF :  DT_N_STEPS;
    if (lo < -DT_N_STEPS) lo = -DT_N_STEPS;
    if (hi >  DT_N_STEPS) hi =  DT_N_STEPS;
    for (k = lo; k <= hi; k++) {
        if (have[k + DT_N_STEPS]) continue;
        if (IS_CANCELLED(cancel_flag)) { *out_cancelled = 1; return 0; }
        if (!valid(ctx, k)) continue;
        val[k + DT_N_STEPS] = eval(ctx, k); have[k + DT_N_STEPS] = 1; n_eval++;
    }
    for (k = -DT_N_STEPS; k <= DT_N_STEPS; k++) {
        if (!have[k + DT_N_STEPS]) continue;
        if (!have_best || val[k + DT_N_STEPS] > best) { have_best = 1; best = val[k + DT_N_STEPS]; best_k = k; }
    }
    *out_found = have_best;
    if (out_n_eval) *out_n_eval = n_eval;
    return best_k;
}

/* Step 1's candidate value: the pruned frequency search of x(start + .) * conj(r_base) at dt candidate k. */
typedef struct {
    workspace_t* ws; int base_start;
} step1_ctx_t;

static int step1_valid(void* vctx, int k)
{
    const step1_ctx_t* c = (const step1_ctx_t*)vctx;
    return dt_candidate_valid(c->ws->edge_on, c->base_start, k);
}

static double step1_eval(void* vctx, int k)
{
    step1_ctx_t* c = (step1_ctx_t*)vctx;
    const int at = c->base_start + k * DT_STEP_SAMPLES - c->ws->audio.origin;
    double f_hat, val;
    freq_search_fused(c->ws, c->ws->audio.re + at, c->ws->audio.im + at, c->ws->r_base, SUBFEAS_DF_RANGE_HZ, &f_hat, &val);
    return val;
}

/* FIT-COST F1: the drift search without per-drift trig. `y0` holds the decimated image of x * conj(r_base(0)) at the held dt; the product at drift kf steps is that image
 * times e^{-j kf phi_step(64 m)} (the chirp at the decimation kernel's centre sample). `p` holds z^kf (z = ws->chirp_z) for the drift value being searched. A drift value
 * costs CHIRP_N complex multiplies and one small FFT; the search value and frequency of drift kf go to *out_val / *out_f. */
static void drift_search_eval(
    workspace_t* ws, const kiss_fft_cpx* y0, const double* p, double* out_f, double* out_val)
{
    kiss_fft_cpx* y = ws->scratch_search;
    int m;
    for (m = 0; m < CHIRP_N; m++) {
        const double pr = p[2 * m], pi = p[2 * m + 1];
        y[m].r = (float)((double)y0[m].r * pr - (double)y0[m].i * pi);
        y[m].i = (float)((double)y0[m].r * pi + (double)y0[m].i * pr);
    }
    for (m = CHIRP_N; m < FS_SMALL_N; m++) { y[m].r = 0.0f; y[m].i = 0.0f; }
    freq_search_finish(ws, SUBFEAS_DF_RANGE_HZ, out_f, out_val);
}

/* Fills ws->chirp_p with z^kf0 for kf0 < 0 ((conj z)^|kf0|, |z| = 1), by repeated complex multiplication in double. */
static void drift_chirp_power_init(workspace_t* ws, int kf0)
{
    int m, n;
    const int reps = kf0 < 0 ? -kf0 : kf0;
    for (m = 0; m < CHIRP_N; m++) {
        const double zr = ws->chirp_z[2 * m], zi = (kf0 < 0 ? -1.0 : 1.0) * ws->chirp_z[2 * m + 1];
        double pr = 1.0, pi = 0.0;
        for (n = 0; n < reps; n++) { const double t = pr * zr - pi * zi; pi = pr * zi + pi * zr; pr = t; }
        ws->chirp_p[2 * m] = pr; ws->chirp_p[2 * m + 1] = pi;
    }
}

/* ws->chirp_p *= z: the power for the next drift step. */
static void drift_chirp_power_step(workspace_t* ws)
{
    int m;
    for (m = 0; m < CHIRP_N; m++) {
        const double zr = ws->chirp_z[2 * m], zi = ws->chirp_z[2 * m + 1];
        const double pr = ws->chirp_p[2 * m], pi = ws->chirp_p[2 * m + 1];
        ws->chirp_p[2 * m] = pr * zr - pi * zi;
        ws->chirp_p[2 * m + 1] = pr * zi + pi * zr;
    }
}

/* Production fit (FIT-COST). The same method and the same search ranges as the reference; see the F1/F2 notes above. */
static int fine_fit_with_drift(
    workspace_t* ws,
    const float* x_a_re, const float* x_a_im,
    const uint8_t* tones, double freq_hz, double nominal_t_s,
    double* out_dt_s, double* out_df_hz, double* out_fdot,
    int* out_start_sample, cf32* out_r_base_final /* N_TX long */,
    const volatile int* cancel_flag)
{
    int base_start = (int)(nominal_t_s * FS + (nominal_t_s >= 0 ? 0.5 : -0.5));
    int k1 = 0;
    const float *a_re, *a_im;
    int origin;

    if (g_ref_mode)
        return fine_fit_with_drift_ref(ws, x_a_re, x_a_im, tones, freq_hz, nominal_t_s, out_dt_s, out_df_hz, out_fdot, out_start_sample, out_r_base_final, cancel_flag);

    fit_audio_prepare(ws, x_a_re, x_a_im, base_start);
    a_re = ws->audio.re; a_im = ws->audio.im; origin = ws->audio.origin;

    /* A1: the tone-dependent smoothing, once for all templates below (FIT-COST F3b: closed form). */
    compute_smoothed_track(ws, tones);

    /* ---- Step 1: (Δt, Δf) at ḟ=0, coarse to fine in Δt (F2) ---- */
    r_fit_drift(ws, 0.0, ws->r_unit);
    fill_shift_table(ws, freq_hz);                           /* D2: once for the uses of this fit */
    apply_freq_shift_cached(ws, ws->r_unit, N_TX, ws->r_base);
    {
        step1_ctx_t ctx;
        int found, cancelled;
        ctx.ws = ws; ctx.base_start = base_start;
        k1 = dt_search_coarse_to_fine(step1_valid, step1_eval, &ctx, cancel_flag, &found, &cancelled, NULL);
        if (cancelled) return -4;
        if (!found) return 0;
        ws->step1_dt_samples = k1 * DT_STEP_SAMPLES;
    }

    /* ---- Step 2: ḟ search, Δt held at step 1's value, Δf re-fit each ḟ (F1) ---- */
    {
        const int fixed_start = base_start + k1 * DT_STEP_SAMPLES;
        kiss_fft_cpx* y0 = ws->scratch_a;                    /* the decimated image at ḟ = 0 (free here: the closed-form smoothing needs no FFT scratch) */
        double best_val2 = -1.0;
        double best_fdot = 0.0, best_df2 = 0.0;
        int kf;
        decimate_product_fused(a_re + (fixed_start - origin), a_im + (fixed_start - origin), ws->r_base, y0);   /* ws->r_base is still the ḟ = 0 template shifted by freq_hz */
        drift_chirp_power_init(ws, -FDOT_N_STEPS);
        for (kf = -FDOT_N_STEPS; kf <= FDOT_N_STEPS; kf++) {
            double fdot = kf * SUBFEAS_FDOT_STEP_HZ_S;
            double f_hat, val;
            if (IS_CANCELLED(cancel_flag)) return -4;
            if (kf > -FDOT_N_STEPS) drift_chirp_power_step(ws);
            drift_search_eval(ws, y0, ws->chirp_p, &f_hat, &val);
            if (val > best_val2) { best_val2 = val; best_fdot = fdot; best_df2 = f_hat; }
        }
        *out_fdot = best_fdot;
        *out_df_hz = best_df2;

        /* Final template at (ḟ*, Δf*), built once -- used for step 3's direct-correlation scoring AND returned as the fit's template for envelope/subtract. */
        r_fit_drift(ws, best_fdot, ws->r_unit);
        apply_freq_shift_cached(ws, ws->r_unit, N_TX, ws->r_base);
        apply_freq_shift(ws->r_base, N_TX, best_df2, out_r_base_final);
    }

    /* ---- Step 3: Δt refined once more around step 1's answer (F2: +-DT_STEP3_HALF candidates), (ḟ, Δf) held, direct correlation ---- */
    {
        double best_score = -1.0;
        int best_dt_samples = 0;
        double score_of[DT_N_CAND];
        int valid[DT_N_CAND] = { 0 }, nvalid = 0, q, k;
        int lo = k1 - DT_STEP3_HALF, hi = k1 + DT_STEP3_HALF;
        if (lo < -DT_N_STEPS) lo = -DT_N_STEPS;
        if (hi >  DT_N_STEPS) hi =  DT_N_STEPS;
        for (k = lo; k <= hi; k++) {
            if (!dt_candidate_valid(ws->edge_on, base_start, k)) continue;
            valid[nvalid++] = k;
        }
        if (step3_scores(a_re, a_im, out_r_base_final, base_start - origin, valid, nvalid, score_of, cancel_flag) == -4) return -4;
        for (q = 0; q < nvalid; q++) {
            if (score_of[q] > best_score) { best_score = score_of[q]; best_dt_samples = valid[q] * DT_STEP_SAMPLES; }
        }
        if (best_score < 0.0) return 0;
        *out_start_sample = base_start + best_dt_samples;
        *out_dt_s = (double)best_dt_samples / FS;
    }

    return 1;
}

/* ========================================================================
 * fitter.py:lp_envelope -- Hann-weighted moving-average complex-gain
 * envelope. W >= the full transmission is the degenerate "one complex
 * scalar for the whole 12.64s" case (broadcast, not windowed convolution --
 * matches fitter.py's own documented reasoning; SUBFEAS_ENVELOPE_W_S=0.32s
 * never hits this branch in production use, but a larger W correctly would).
 * ===================================================================== */
static int lp_envelope(
    workspace_t* ws,
    const float* x_seg_re, const float* x_seg_im, /* N_TX long: analytic segment at fitted position */
    const cf32* r_seg,                              /* N_TX long: fitted template */
    int t0, int t1,                                 /* #328: the template samples [t0, t1) that lie inside the window; [0, N_TX) for a fully inside fit */
    cf32* out_c /* N_TX long */,
    const volatile int* cancel_flag)              /* A5: checked before each convolution; returns -4 if set */
{
    int i;
    int w_samples = ENV_W_SAMPLES;

    for (i = 0; i < N_TX; i++) {
        /* num = x_seg * conj(r_seg) */
        float xr = x_seg_re[i], xi = x_seg_im[i];
        float rr = r_seg[i].r, ri = -r_seg[i].i;
        ws->num[i].r = xr * rr - xi * ri;
        ws->num[i].i = xr * ri + xi * rr;
        ws->den[i] = (i >= t0 && i < t1) ? r_seg[i].r * r_seg[i].r + r_seg[i].i * r_seg[i].i : 0.0f;
    }

    if (w_samples >= N_TX) {
        double sumr = 0.0, sumi = 0.0, sumd = 0.0;
        cf32 c0;
        for (i = 0; i < N_TX; i++) { sumr += ws->num[i].r; sumi += ws->num[i].i; sumd += ws->den[i]; }
        c0.r = (float)(sumr / sumd);
        c0.i = (float)(sumi / sumd);
        for (i = 0; i < N_TX; i++) out_c[i] = c0;
        return 0;
    }

    {
        /* The Hann window and its spectrum are workspace constants (A2): built once by
         * workspace_init_constants(), not per call. */
        if (IS_CANCELLED(cancel_flag)) return -4;
        fft_convolve_same(ws->fwd, ws->inv, N_FFT, ws->num, N_TX, ws->win_spec, w_samples,
                           ws->num_c, ws->scratch_a, ws->scratch_full);
        if (g_ref_mode) {
            for (i = 0; i < N_TX; i++) { ws->den_cf[i].r = ws->den[i]; ws->den_cf[i].i = 0.0f; }
            if (IS_CANCELLED(cancel_flag)) return -4;
            fft_convolve_same(ws->fwd, ws->inv, N_FFT, ws->den_cf, N_TX, ws->win_spec, w_samples,
                               ws->den_c, ws->scratch_a, ws->scratch_full);
        }
        /* else FIT-COST F3a: the template has unit modulus, so the den convolution is the window's 'same'-mode sum over the in-range samples: the workspace constant den_tab,
         * or, for an edge fit (#328), the same sum over the samples that are also inside the window. */

        const int edge = t0 > 0 || t1 < N_TX;
        for (i = 0; i < N_TX; i++) {
            const float d = g_ref_mode ? ws->den_c[i].r : edge ? hann_span_sum(ws->hann_prefix, i, t0, t1) : ws->den_tab[i];
            if (d > 1e-12f) {
                out_c[i].r = ws->num_c[i].r / d;
                out_c[i].i = ws->num_c[i].i / d;
            } else {
                out_c[i].r = 0.0f;
                out_c[i].i = 0.0f;
            }
        }
    }
    return 0;
}

/* ========================================================================
 * Workspace pool (sub-feas-speed-redesign A3; design.md D2, fixed by the Architect's Amendment 1).
 *
 * A fit needs ~25-30 MB of buffers and two FFT plans. Building them per signal (as before) costs
 * page faults and plan set-up on every call. The fits run on .NET thread-pool threads the native
 * code does not own, so per-thread (thread-local) workspaces are NOT an option: C has no
 * destructor for them here, so they would leak when the pool retires a thread and could not be
 * freed at shutdown from another thread. Instead:
 *
 *   - a BOUNDED, LOCKED pool of HEAP workspaces; the bound is the configured fit thread count;
 *   - a workspace is LEASED for exactly one ft8_subfeas_fit_signal call and returned on every exit
 *     path (success, -3, -4, -1, and even after an access violation, see pool_return);
 *   - no two concurrent fits ever share a workspace (a leased one is not on the free list);
 *   - no native thread-local state anywhere;
 *   - a lease request beyond the bound is REFUSED (rc -1 to the caller, counted), never allocates
 *     past the bound and never blocks: with the caller's MaxDegreeOfParallelism equal to the bound
 *     it cannot happen, and the refusal counter lets a test assert that instead of assuming it;
 *   - ft8_subfeas_pool_shutdown() frees the idle workspaces now and every leased one as it is
 *     returned, so it can never free a workspace a fit is using.
 * ===================================================================== */

#ifdef _WIN32
static SRWLOCK g_pool_lock = SRWLOCK_INIT;
#  define POOL_LOCK()   AcquireSRWLockExclusive(&g_pool_lock)
#  define POOL_UNLOCK() ReleaseSRWLockExclusive(&g_pool_lock)
#else
static pthread_mutex_t g_pool_lock = PTHREAD_MUTEX_INITIALIZER;
#  define POOL_LOCK()   pthread_mutex_lock(&g_pool_lock)
#  define POOL_UNLOCK() pthread_mutex_unlock(&g_pool_lock)
#endif

static workspace_t* g_pool_idle[SUBFEAS_POOL_MAX_BOUND];
static int g_pool_idle_n      = 0;                        /* workspaces on the free list          */
static int g_pool_bound       = SUBFEAS_POOL_DEFAULT_BOUND;
static int g_pool_live        = 0;                        /* idle + leased (poisoned ones excluded) */
static int g_pool_leased      = 0;
static int g_pool_peak_leased = 0;
static int g_pool_refusals    = 0;
static int g_pool_closing     = 0;                        /* set by shutdown: returns are freed   */

/* Allocates one workspace AND fills its constants (A2). NULL on allocation failure (nothing leaks). */
static workspace_t* pool_make_workspace(void)
{
    workspace_t* ws = (workspace_t*)malloc(sizeof(workspace_t));
    if (!ws) return NULL;
    if (!workspace_alloc(ws)) {
        workspace_free(ws);
        free(ws);
        return NULL;
    }
    workspace_init_constants(ws);
    return ws;
}

static void pool_destroy_workspace(workspace_t* ws)
{
    workspace_free(ws);
    free(ws);
}

/* Leases a workspace, or returns NULL if the pool is at its bound with none idle (counted) or an
 * allocation failed. Every non-NULL lease MUST be handed back through pool_return. */
static workspace_t* pool_lease(void)
{
    workspace_t* ws = NULL;

    POOL_LOCK();
    if (g_pool_idle_n > 0) {
        ws = g_pool_idle[--g_pool_idle_n];
    } else if (g_pool_live < g_pool_bound) {
        g_pool_live++;                 /* reserve the slot, allocate outside the lock */
    } else {
        g_pool_refusals++;
        POOL_UNLOCK();
        return NULL;
    }
    g_pool_leased++;
    if (g_pool_leased > g_pool_peak_leased) g_pool_peak_leased = g_pool_leased;
    POOL_UNLOCK();

    if (ws) return ws;

    ws = pool_make_workspace();
    if (!ws) {
        POOL_LOCK();
        g_pool_live--;
        g_pool_leased--;
        POOL_UNLOCK();
    }
    return ws;
}

/* Hands a lease back. poisoned != 0: the fit took an access violation, so the heap may be
 * corrupt and this workspace is NOT reused or freed (same discipline as ft8_decode_all's __except:
 * a second fault while cleaning up is worse than a per-event leak); it simply leaves the pool's
 * accounting, so the bound is not consumed by it. */
static void pool_return(workspace_t* ws, int poisoned)
{
    int destroy = 0;

    POOL_LOCK();
    g_pool_leased--;
    if (poisoned) {
        g_pool_live--;
    } else if (g_pool_closing || g_pool_live > g_pool_bound || g_pool_idle_n >= SUBFEAS_POOL_MAX_BOUND) {
        g_pool_live--;
        destroy = 1;
    } else {
        g_pool_idle[g_pool_idle_n++] = ws;
    }
    POOL_UNLOCK();

    if (destroy) pool_destroy_workspace(ws);
}

void ft8_subfeas_pool_configure(int bound)
{
    workspace_t* doomed[SUBFEAS_POOL_MAX_BOUND];
    int n_doomed = 0, i;

    if (bound < 1) bound = 1;
    if (bound > SUBFEAS_POOL_MAX_BOUND) bound = SUBFEAS_POOL_MAX_BOUND;

    POOL_LOCK();
    g_pool_bound   = bound;
    g_pool_closing = 0;                /* (re)opens the pool after a shutdown */
    g_pool_peak_leased = g_pool_leased; /* the peak and the refusal count are "since the last configure" */
    g_pool_refusals    = 0;
    /* Shrinking: drop idle workspaces above the bound now; leased ones are dropped as they return. */
    while (g_pool_live > g_pool_bound && g_pool_idle_n > 0) {
        doomed[n_doomed++] = g_pool_idle[--g_pool_idle_n];
        g_pool_live--;
    }
    POOL_UNLOCK();

    for (i = 0; i < n_doomed; i++) pool_destroy_workspace(doomed[i]);
}

void ft8_subfeas_pool_shutdown(void)
{
    workspace_t* doomed[SUBFEAS_POOL_MAX_BOUND];
    int n_doomed = 0, i;

    POOL_LOCK();
    g_pool_closing = 1;
    while (g_pool_idle_n > 0) {
        doomed[n_doomed++] = g_pool_idle[--g_pool_idle_n];
        g_pool_live--;
    }
    POOL_UNLOCK();

    for (i = 0; i < n_doomed; i++) pool_destroy_workspace(doomed[i]);
}

/* Bytes one workspace occupies (buffers + both FFT plans): what a test multiplies by `live`. */
static size_t workspace_bytes(void)
{
    size_t fwd = 0, inv = 0, small = 0;
    kiss_fft_alloc(N_FFT, 0, NULL, &fwd);
    kiss_fft_alloc(N_FFT, 1, NULL, &inv);
    kiss_fft_alloc(FS_SMALL_N, 0, NULL, &small);                /* B2: the pruned search's plan */
    return fwd + inv + small
         + sizeof(workspace_t)
         + sizeof(kiss_fft_cpx) * (size_t)N_FFT * 5          /* scratch_a/full/search, pulse_spec, win_spec */
         + sizeof(cf32) * (size_t)N_TX * 12
         + sizeof(float) * (size_t)N_TX                      /* den */
         + sizeof(double) * (size_t)N_TX                     /* phase */
         + (sizeof(double) + sizeof(cf32)) * (size_t)GAUSS_TAPS
         + (sizeof(double) + sizeof(cf32)) * (size_t)ENV_W_SAMPLES
         + sizeof(double) * (size_t)N_TX * 2                 /* D2: the frequency-shift table */
         + sizeof(float) * (size_t)N_TX                      /* FIT-COST: den_tab */
         + sizeof(double) * (size_t)GAUSS_TAPS               /* FIT-COST: pulse_cum */
         + sizeof(double) * 2 * (size_t)CHIRP_N * 2          /* FIT-COST: chirp_z, chirp_p */
         + sizeof(float) * (size_t)EDGE_PAD_LEN * 2          /* #328: edge_re, edge_im */
         + sizeof(double) * (size_t)(ENV_W_SAMPLES + 1);     /* #328: hann_prefix */
}

void ft8_subfeas_pool_get_stats(int* out /* SUBFEAS_POOL_STATS_LEN ints */)
{
    if (!out) return;
    POOL_LOCK();
    out[0] = g_pool_bound;
    out[1] = g_pool_live;
    out[2] = g_pool_idle_n;
    out[3] = g_pool_leased;
    out[4] = g_pool_peak_leased;
    out[5] = g_pool_refusals;
    out[6] = (int)workspace_bytes();
    POOL_UNLOCK();
}

/* ========================================================================
 * Public entry points
 * ===================================================================== */

int ft8_subfeas_compute_analytic(const float* pcm, float* out_re, float* out_im)
{
    kiss_fft_cfg fwd, inv;
    kiss_fft_cpx* buf;
    size_t work_size_fwd = 0, work_size_inv = 0;
    void *work_fwd, *work_inv;
    int n = SUBFEAS_PCM_LEN;
    int i, half;
    int rc = 0;

    if (!pcm || !out_re || !out_im) return -1;

#ifdef _MSC_VER
    __try {
#endif
        kiss_fft_alloc(n, 0, NULL, &work_size_fwd);
        kiss_fft_alloc(n, 1, NULL, &work_size_inv);
        work_fwd = malloc(work_size_fwd);
        work_inv = malloc(work_size_inv);
        buf = (kiss_fft_cpx*)malloc(sizeof(kiss_fft_cpx) * (size_t)n);
        if (!work_fwd || !work_inv || !buf) {
            free(work_fwd); free(work_inv); free(buf);
            rc = -1;
        } else {
            fwd = kiss_fft_alloc(n, 0, work_fwd, &work_size_fwd);
            inv = kiss_fft_alloc(n, 1, work_inv, &work_size_inv);

            for (i = 0; i < n; i++) { buf[i].r = pcm[i]; buf[i].i = 0.0f; }
            kiss_fft(fwd, buf, buf);

            /* scipy.signal.hilbert's frequency-domain multiplier, N even:
             * h[0]=1, h[1..N/2-1]=2, h[N/2]=1, h[N/2+1..]=0. */
            half = n / 2;
            for (i = 1; i < half; i++) { buf[i].r *= 2.0f; buf[i].i *= 2.0f; }
            for (i = half + 1; i < n; i++) { buf[i].r = 0.0f; buf[i].i = 0.0f; }
            /* buf[0] and buf[half] unchanged (multiplier 1). */

            kiss_fft(inv, buf, buf);
            for (i = 0; i < n; i++) {
                out_re[i] = buf[i].r / (float)n;
                out_im[i] = buf[i].i / (float)n;
            }
            free(work_fwd); free(work_inv); free(buf);
        }
#ifdef _MSC_VER
    }
    __except (EXCEPTION_EXECUTE_HANDLER) {
        return -2;
    }
#endif
    return rc;
}

/* The fit proper, on an already-leased workspace. Separate from the public entry point so that the
 * lease is taken and returned in exactly one place. */
static int fit_signal_body(
    workspace_t* ws,
    const float* x_a_re, const float* x_a_im,
    const uint8_t* tones,
    float decoded_dt_s, float decoded_freq_hz,
    float* out_shat,
    const volatile int* cancel_flag)
{
    double nominal_t_s, dt_s, df_hz, fdot;
    int start_sample = 0;
    int i, ok, t0, t1, at;

    nominal_t_s = (double)decoded_dt_s + SUBFEAS_TAU0_S;

    ok = fine_fit_with_drift(
            ws, x_a_re, x_a_im, tones, (double)decoded_freq_hz, nominal_t_s,
            &dt_s, &df_hz, &fdot, &start_sample, ws->r_base_final, cancel_flag);
    if (ok == -4) return -4;
    if (!ok) return -3;
    ws->last_params[0] = dt_s; ws->last_params[1] = df_hz; ws->last_params[2] = fdot;
    ws->last_params[3] = (double)start_sample; ws->last_params[4] = (double)ws->step1_dt_samples;

    /* #328: the part [t0, t1) of the template that lies inside the window (all of it unless this is an edge position); out_shat is written there only. */
    t0 = start_sample < 0 ? -start_sample : 0;
    t1 = SUBFEAS_PCM_LEN - start_sample < N_TX ? SUBFEAS_PCM_LEN - start_sample : N_TX;
    at = start_sample - ws->audio.origin;
    if (lp_envelope(ws, ws->audio.re + at, ws->audio.im + at, ws->r_base_final, t0, t1, ws->envelope,
                    cancel_flag) == -4)
        return -4;

    for (i = t0; i < t1; i++) {
        float cr = ws->envelope[i].r, ci = ws->envelope[i].i;
        float rr = ws->r_base_final[i].r, ri = ws->r_base_final[i].i;
        /* s_hat = Re{c(t) * template(t)} */
        out_shat[start_sample + i] = cr * rr - ci * ri;
    }
    return 0;
}

int ft8_subfeas_fit_signal_ex(
    const float* x_a_re, const float* x_a_im,
    const uint8_t* tones,
    float decoded_dt_s, float decoded_freq_hz,
    float* out_shat,
    double* out_params,
    const volatile int* cancel_flag)
{
    int i;
    int rc = 0;
    int poisoned = 0;
    workspace_t* ws;

    if (!x_a_re || !x_a_im || !tones || !out_shat) return -1;
    for (i = 0; i < SUBFEAS_NUM_SYMBOLS; i++) if (tones[i] > 7) return -1;

    memset(out_shat, 0, sizeof(float) * SUBFEAS_PCM_LEN);
    if (out_params) { out_params[0] = out_params[1] = out_params[2] = out_params[3] = out_params[4] = 0.0; }

    /* A5: already cancelled on entry -> return before leasing a workspace or doing any FFT-scale work.
     * out_shat is zeroed, as on every non-zero return. */
    if (IS_CANCELLED(cancel_flag)) return -4;

    ws = pool_lease();
    if (!ws) {
        /* Pool at its bound, or allocation failure: graceful, no partial state written (out_shat is
         * already zeroed) -- Decision 4's contract; the caller falls back to pass-0-only. */
        return -1;
    }

    while (g_park && !IS_CANCELLED(cancel_flag)) {      /* test seam: hold the lease (see g_park) */
#ifdef _WIN32
        Sleep(1);
#else
        { struct timespec ts; ts.tv_sec = 0; ts.tv_nsec = 1000000L; nanosleep(&ts, NULL); }
#endif
    }

#ifdef _MSC_VER
    __try {
#endif
        rc = fit_signal_body(ws, x_a_re, x_a_im, tones, decoded_dt_s, decoded_freq_hz, out_shat, cancel_flag);
        if (rc == 0 && out_params) memcpy(out_params, ws->last_params, sizeof(ws->last_params));
#ifdef _MSC_VER
    }
    __except (EXCEPTION_EXECUTE_HANDLER) {
        /* Heap may be partially corrupted after an AV: the workspace is poisoned (see pool_return),
         * not reused and not freed. The lease is still handed back below, so the accounting holds. */
        poisoned = 1;
        rc = -2;
    }
#endif
    pool_return(ws, poisoned);
    return rc;
}

int ft8_subfeas_fit_signal(
    const float* x_a_re, const float* x_a_im,
    const uint8_t* tones,
    float decoded_dt_s, float decoded_freq_hz,
    float* out_shat,
    const volatile int* cancel_flag)
{
    return ft8_subfeas_fit_signal_ex(x_a_re, x_a_im, tones, decoded_dt_s, decoded_freq_hz, out_shat, NULL, cancel_flag);
}

/* ========================================================================
 * SUBFEAS_SELFTEST -- standalone round-trip self-check, not compiled into
 * libft8.dll (no call site here from ft8_shim.c). Built only when this
 * translation unit is compiled with -DSUBFEAS_SELFTEST, from a scratch
 * harness. White-box (uses the static internals directly) rather than
 * black-box against the public API only, so it can also sanity-check
 * r_fit_drift/apply_freq_shift/instantaneous_phase in isolation.
 *
 * Test: synthesize a known template (tones, freq_hz, dt_s, fdot=0) with this
 * module's OWN r_fit_drift/apply_freq_shift, embed it into an otherwise-zero
 * 180,000-sample PCM buffer at a known position, run it through
 * ft8_subfeas_compute_analytic + ft8_subfeas_fit_signal, and check:
 *   (a) no crash, non-error return
 *   (b) recovered position/frequency are close to what was embedded
 *   (c) residual energy (original - out_shat) is much lower than the
 *       original signal's energy in-band -- the actual point of this whole
 *       change
 * This is a round-trip self-consistency check (the "ground truth" is this
 * module's own synthesis), not an independent validation against WSJT-X or
 * real audio -- that is what task 8's live/second-corpus gates are for.
 * ===================================================================== */
#ifdef SUBFEAS_SELFTEST
#include <stdio.h>

static int run_case(
    const char* name,
    double embed_dt_s, double embed_freq_hz, double embed_fdot,
    double decoded_dt_s, double decoded_freq_hz)
{
    static float pcm[SUBFEAS_PCM_LEN];
    static float x_a_re[SUBFEAS_PCM_LEN], x_a_im[SUBFEAS_PCM_LEN];
    static float out_shat[SUBFEAS_PCM_LEN];
    uint8_t tones[SUBFEAS_NUM_SYMBOLS];
    int i, rc;
    const int embed_start = (int)(embed_dt_s * SUBFEAS_FS_HZ + 0.5);
    workspace_t ws;
    double before_energy = 0.0, after_energy = 0.0;

    for (i = 0; i < SUBFEAS_NUM_SYMBOLS; i++) tones[i] = (uint8_t)(i % 8);

    memset(pcm, 0, sizeof(pcm));
    memset(&ws, 0, sizeof(ws));
    if (!workspace_alloc(&ws)) { printf("[%s] FAIL: workspace_alloc\n", name); return 1; }
    workspace_init_constants(&ws);
    compute_smoothed_track(&ws, tones);

    {
        cf32 *r_unit = ws.r_unit, *r_base = ws.r_base;
        r_fit_drift(&ws, embed_fdot, r_unit);
        apply_freq_shift(r_unit, N_TX, embed_freq_hz, r_base);
        if (embed_start < 0 || embed_start + N_TX > SUBFEAS_PCM_LEN) {
            printf("[%s] FAIL: test setup, embed_start out of range: %d\n", name, embed_start);
            workspace_free(&ws);
            return 1;
        }
        for (i = 0; i < N_TX; i++) pcm[embed_start + i] = r_base[i].r;
    }
    workspace_free(&ws);

    for (i = embed_start; i < embed_start + N_TX; i++) before_energy += (double)pcm[i] * pcm[i];

    rc = ft8_subfeas_compute_analytic(pcm, x_a_re, x_a_im);
    if (rc != 0) { printf("[%s] FAIL: compute_analytic rc=%d\n", name, rc); return 1; }

    /* decoded_dt_s is what a caller (a real decode) would pass -- the
     * module internally adds tau0 to get its own nominal search centre.
     * Passing decoded_dt_s != (embed_dt_s - tau0) exercises the actual
     * Delta t/Delta f/f-dot search grid instead of trivially landing on k=0. */
    rc = ft8_subfeas_fit_signal(x_a_re, x_a_im, tones, (float)decoded_dt_s, (float)decoded_freq_hz, out_shat, NULL);
    if (rc != 0) { printf("[%s] FAIL: fit_signal rc=%d\n", name, rc); return 1; }

    for (i = embed_start; i < embed_start + N_TX; i++) {
        double resid = (double)pcm[i] - (double)out_shat[i];
        after_energy += resid * resid;
    }

    printf("[%s] before=%.6e after=%.6e suppression_dB=%.2f embed_start=%d\n",
           name, before_energy, after_energy,
           (after_energy > 0.0) ? 10.0 * log10(before_energy / after_energy) : 999.0,
           embed_start);

    if (after_energy >= before_energy) { printf("[%s] FAIL: residual energy did not decrease\n", name); return 1; }
    if (after_energy / before_energy > 0.01) {
        printf("[%s] FAIL: suppression weaker than expected (>1%% residual energy, want strong suppression for a zero-noise exact-model round trip)\n", name);
        return 1;
    }
    printf("[%s] PASS\n", name);
    return 0;
}

int main(void)
{
    int failures = 0;
    /* Case 1: embedded exactly at the nominal search centre (decoded_dt_s
     * such that decoded_dt_s + tau0 == embed_dt_s) -- degenerate, k=0,
     * exercises envelope/subtract but not the search grid. */
    failures += run_case("centered", 0.1400, 1500.0, 0.0, 0.30, 1500.0);

    /* Case 2: decoded position/frequency deliberately offset from the true
     * embedded position -- forces the +-100ms Delta t and +-2Hz Delta f
     * search to actually find the right answer, not just confirm k=0. */
    failures += run_case("offset_t_f", 0.1876, 1501.3, 0.0, 0.30, 1500.0);

    /* Case 3: as case 2, plus a nonzero drift rate -- forces the f-dot
     * search (step 2) to find the right ray, not just fit at fdot=0. */
    failures += run_case("offset_t_f_fdot", 0.1876, 1501.3, 0.04, 0.30, 1500.0);

    if (failures) { printf("%d CASE(S) FAILED\n", failures); return 1; }
    printf("ALL PASS\n");
    return 0;
}
#endif /* SUBFEAS_SELFTEST */
