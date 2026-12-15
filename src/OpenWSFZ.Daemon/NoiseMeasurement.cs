namespace OpenWSFZ.Daemon;

/// <summary>The five numbers of one window (FR-187). Hum values are already "over the floor".</summary>
internal readonly record struct NoiseMeasurementResult(double LevelDbfs, double FloorDb, double Ft8BandDb, double Hum50Db, double Hum100Db)
{
    /// <summary>All five are finite (a window the arithmetic cannot describe is not written or shown).</summary>
    public bool IsFinite
        => double.IsFinite(LevelDbfs) && double.IsFinite(FloorDb) && double.IsFinite(Ft8BandDb) && double.IsFinite(Hum50Db) && double.IsFinite(Hum100Db);
}

/// <summary>
/// NOISE-HUM (FR-187): the night report's numbers, live. A line-by-line port of <c>analyse_file</c> and <c>band_power_db</c> in
/// <c>qa/endurance/spectrum_scan.py</c> (lines 45-49 and 68-122), which is the definition. Nothing here is invented.
///
/// <list type="bullet">
/// <item>Samples are scaled to int16 units (x 32768), so band powers come out in the report's units.</item>
/// <item><c>level_dbfs</c> = 20 log10(rms / 32768) over the raw samples, DC included; rms 0 gives -999.0.</item>
/// <item>The mean is subtracted, a Hann window <c>0.5 - 0.5 cos(2 pi n / (N - 1))</c> (denominator N - 1, as <c>np.hanning</c>) is applied over the whole window,
///   power = re^2 + im^2.</item>
/// <item><b>FFT length:</b> the window is 180 000 samples and the transform is radix-2, so the windowed samples are zero-padded after windowing to the next
///   power of two (262 144). The mean and the Hann window use the N real samples; the bin frequency is <c>k * fs / padded length</c>. A zero-padded transform
///   samples the same spectrum on a finer grid, so a band mean is the same quantity, only evaluated at more points.</item>
/// <item>A band is the bins with <c>lo &lt;= f &lt; hi</c>; its value is <c>10 log10(mean power + 1e-9)</c>. All sums in <see cref="double"/>.</item>
/// </list>
/// </summary>
internal static class NoiseMeasurement
{
    /// <summary>Sample rate of the capture, as <c>FS_EXPECT</c>.</summary>
    internal const double SampleRate = 12_000.0;

    /// <summary>Float samples (full scale = 1.0) to the int16 values the archived WAV holds.</summary>
    internal const double Int16Scale = 32768.0;

    private const double PowerEpsilon = 1e-9;                 // band_power_db's eps
    private const double SilenceDbfs  = -999.0;               // analyse_file's value for rms 0
    private static readonly (double Lo, double Hi) FloorBand = (5000.0, 5900.0);   // NOISE_FLOOR_HZ
    private static readonly (double Lo, double Hi) Ft8Band   = (200.0, 2900.0);    // FT8_BAND
    private static readonly (double Lo, double Hi) HumFund   = (45.0, 65.0);       // HUM_FUND
    private static readonly (double Lo, double Hi) HumH2     = (95.0, 125.0);      // HUM_H2

    /// <summary>The decoder's float samples (full scale 1.0). Production entry.</summary>
    internal static NoiseMeasurementResult Measure(ReadOnlySpan<float> samples)
    {
        var x = new double[samples.Length];
        for (int i = 0; i < x.Length; i++) x[i] = samples[i] * Int16Scale;
        return MeasureInt16Scale(x);
    }

    /// <summary>
    /// <b>The V-SCAN test hook.</b> Samples already in int16 units (what <c>analyse_file</c> reads from a WAV, e.g. <c>x.astype(float64)</c>): feed a WAV's values
    /// here and compare the four columns with the script's. Callable from <c>OpenWSFZ.Daemon.Tests</c> (<c>InternalsVisibleTo</c>).
    /// </summary>
    internal static NoiseMeasurementResult MeasureInt16Scale(ReadOnlySpan<short> samples)
    {
        var x = new double[samples.Length];
        for (int i = 0; i < x.Length; i++) x[i] = samples[i];
        return MeasureInt16Scale(x);
    }

    /// <summary>The core: <paramref name="x"/> is in int16 units. It is not changed.</summary>
    internal static NoiseMeasurementResult MeasureInt16Scale(double[] x)
    {
        int n = x.Length;
        if (n == 0) return new NoiseMeasurementResult(double.NaN, double.NaN, double.NaN, double.NaN, double.NaN);

        double sum = 0, sumSq = 0;
        foreach (var v in x) { sum += v; sumSq += v * v; }
        double dc  = sum / n;
        double rms = Math.Sqrt(sumSq / n);
        double level = rms > 0 ? 20.0 * Math.Log10(rms / Int16Scale) : SilenceDbfs;

        int size = 1;
        while (size < n) size <<= 1;
        var re = new double[size];
        var im = new double[size];
        double denom = n > 1 ? n - 1 : 1;
        for (int i = 0; i < n; i++)
            re[i] = (x[i] - dc) * (0.5 - 0.5 * Math.Cos(2.0 * Math.PI * i / denom));   // pad after windowing: re[n..] stays 0

        Fft(re, im);

        double binHz = SampleRate / size;
        double floor = BandDb(re, im, binHz, FloorBand);
        double ft8   = BandDb(re, im, binHz, Ft8Band);
        double hum1  = BandDb(re, im, binHz, HumFund);
        double hum2  = BandDb(re, im, binHz, HumH2);
        return new NoiseMeasurementResult(level, floor, ft8, hum1 - floor, hum2 - floor);
    }

    /// <summary><c>band_power_db</c>: 10 log10 of the mean power over bins <c>lo &lt;= f &lt; hi</c>, NaN when no bin is in the band. Positive frequencies only (rfft).</summary>
    private static double BandDb(double[] re, double[] im, double binHz, (double Lo, double Hi) band)
    {
        int half = re.Length / 2;                         // rfft: bins 0 .. size/2
        double total = 0;
        int count = 0;
        for (int k = 0; k <= half; k++)
        {
            double f = k * binHz;
            if (f < band.Lo) continue;
            if (f >= band.Hi) break;
            total += re[k] * re[k] + im[k] * im[k];
            count++;
        }
        return count == 0 ? double.NaN : 10.0 * Math.Log10(total / count + PowerEpsilon);
    }

    /// <summary>In-place radix-2 FFT in double precision, twiddles from a table computed directly (no recurrence drift). Length must be a power of two.</summary>
    private static void Fft(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        int halfN = n / 2;
        var cos = new double[halfN];
        var sin = new double[halfN];
        for (int k = 0; k < halfN; k++)
        {
            double a = -2.0 * Math.PI * k / n;
            cos[k] = Math.Cos(a);
            sin[k] = Math.Sin(a);
        }

        for (int len = 2; len <= n; len <<= 1)
        {
            int half = len / 2;
            int step = n / len;
            for (int i = 0; i < n; i += len)
            {
                for (int j = 0, t = 0; j < half; j++, t += step)
                {
                    int p = i + j, q = p + half;
                    double vRe = re[q] * cos[t] - im[q] * sin[t];
                    double vIm = re[q] * sin[t] + im[q] * cos[t];
                    re[q] = re[p] - vRe;
                    im[q] = im[p] - vIm;
                    re[p] += vRe;
                    im[p] += vIm;
                }
            }
        }
    }
}
