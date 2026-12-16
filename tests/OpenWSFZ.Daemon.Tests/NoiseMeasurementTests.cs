using FluentAssertions;
using OpenWSFZ.Daemon;
using Xunit;

namespace OpenWSFZ.Daemon.Tests;

/// <summary>
/// NOISE-HUM (FR-187; spec section 7 items 1 and 2): the measurement against the formula. Synthetic windows only (Q-prefix rule does not arise: no messages).
/// A seeded generator, so a window is the same on every platform; the tolerances are the spec's (0.5 dB on the bands, 0.05 dB on the level).
/// </summary>
[Trait("Category", "Unit")]
public sealed class NoiseMeasurementTests
{
    private const int    Production = 180_000;   // 15 s at 12 kHz
    private const double Fs         = 12_000.0;

    private static double[] Window(int n, double sigma, int seed, params (double Hz, double Amp)[] tones)
    {
        var rng = new Random(seed);
        var x = new double[n];
        for (int i = 0; i < n; i++)
        {
            double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
            double v = sigma * Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
            foreach (var (hz, amp) in tones) v += amp * Math.Sin(2.0 * Math.PI * hz * i / Fs);
            x[i] = Math.Round(v);   // what an int16 capture holds
        }
        return x;
    }

    /// <summary>The report's number by the book: exact-length DFT bins (no padding), band mean over lo &lt;= f &lt; hi, 10 log10(mean + 1e-9).</summary>
    private static double ReferenceBandDb(double[] x, double lo, double hi)
    {
        int n = x.Length;
        double dc = x.Average();
        var xw = new double[n];
        for (int i = 0; i < n; i++) xw[i] = (x[i] - dc) * (0.5 - 0.5 * Math.Cos(2.0 * Math.PI * i / (n - 1)));
        var cos = new double[n];
        var sin = new double[n];
        for (int i = 0; i < n; i++) { cos[i] = Math.Cos(2.0 * Math.PI * i / n); sin[i] = Math.Sin(2.0 * Math.PI * i / n); }
        double total = 0;
        int count = 0;
        for (int k = 0; k <= n / 2; k++)
        {
            double f = k * Fs / n;
            if (f < lo) continue;
            if (f >= hi) break;
            double re = 0, im = 0;
            for (int i = 0; i < n; i++)
            {
                int idx = (int)((long)k * i % n);
                re += xw[i] * cos[idx];
                im -= xw[i] * sin[idx];
            }
            total += re * re + im * im;
            count++;
        }
        return 10.0 * Math.Log10(total / count + 1e-9);
    }

    /// <summary>What the formula predicts for a tone of amplitude A over white noise of sigma, in a band of the given width: 10 log10(1 + A^2 fs / (4 W sigma^2)).</summary>
    private static double PredictedOverFloorDb(double amp, double sigma, double bandWidthHz)
        => 10.0 * Math.Log10(1.0 + amp * amp * Fs / (4.0 * bandWidthHz * sigma * sigma));

    [Fact(DisplayName = "FR-187: the padded transform agrees with an exact-length transform of the same window on the four columns (within 0.5 dB)")]
    public void PaddedTransform_MatchesExactLength()
    {
        const int n = 36_000;   // 3 s: exact-length bins are cheap enough to compute by the book; padded to 65 536
        var x = Window(n, sigma: 300, seed: 7, (100.0, 1500.0), (50.0, 400.0), (1234.5, 2000.0));

        var m = NoiseMeasurement.MeasureInt16Scale(x);

        double floor = ReferenceBandDb(x, 5000, 5900);
        m.FloorDb.Should().BeApproximately(floor, 0.5);
        m.Hum50Db.Should().BeApproximately(ReferenceBandDb(x, 45, 65) - floor, 0.5);
        m.Hum100Db.Should().BeApproximately(ReferenceBandDb(x, 95, 125) - floor, 0.5);
        double rms = Math.Sqrt(x.Sum(v => v * v) / n);
        m.LevelDbfs.Should().BeApproximately(20.0 * Math.Log10(rms / 32768.0), 0.001, "the level is over the raw samples, DC included, no window");
    }

    [Fact(DisplayName = "FR-187: a 100 Hz tone moves hum100_db to the formula's value and leaves hum50_db alone")]
    public void Tone100_MovesHum100()
    {
        const double amp = 200, sigma = 100;
        var m = NoiseMeasurement.MeasureInt16Scale(Window(Production, sigma, 11, (100.0, amp)));

        m.Hum100Db.Should().BeApproximately(PredictedOverFloorDb(amp, sigma, 30.0), 0.5);
        Math.Abs(m.Hum50Db).Should().BeLessThan(1.0, "the 45-65 Hz band holds no tone");
    }

    [Fact(DisplayName = "FR-187: a 50 Hz tone moves hum50_db to the formula's value and leaves hum100_db alone")]
    public void Tone50_MovesHum50()
    {
        const double amp = 200, sigma = 100;
        var m = NoiseMeasurement.MeasureInt16Scale(Window(Production, sigma, 12, (50.0, amp)));

        m.Hum50Db.Should().BeApproximately(PredictedOverFloorDb(amp, sigma, 20.0), 0.5);
        Math.Abs(m.Hum100Db).Should().BeLessThan(1.0);
    }

    [Fact(DisplayName = "FR-187: a 1000 Hz tone moves neither hum value and not the floor")]
    public void Tone1000_MovesNeither()
    {
        var quiet = NoiseMeasurement.MeasureInt16Scale(Window(Production, 100, 13));
        var tone  = NoiseMeasurement.MeasureInt16Scale(Window(Production, 100, 13, (1000.0, 3000.0)));

        Math.Abs(tone.Hum50Db  - quiet.Hum50Db).Should().BeLessThan(0.5);
        Math.Abs(tone.Hum100Db - quiet.Hum100Db).Should().BeLessThan(0.5);
        Math.Abs(tone.FloorDb  - quiet.FloorDb).Should().BeLessThan(0.5);
        tone.Ft8BandDb.Should().BeGreaterThan(quiet.Ft8BandDb + 10, "the tone is inside the FT8 band");
    }

    [Theory(DisplayName = "FR-187: the level of a sine of amplitude A is 20 log10(A / sqrt 2) within 0.05 dB")]
    [InlineData(0.5)]
    [InlineData(0.05)]
    [InlineData(0.001)]
    public void Level_OfSine(double amplitude)
    {
        var samples = new float[Production];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = (float)(amplitude * Math.Sin(2.0 * Math.PI * 1000.0 * i / Fs));   // 15 000 whole cycles

        var m = NoiseMeasurement.Measure(samples);

        m.LevelDbfs.Should().BeApproximately(20.0 * Math.Log10(amplitude / Math.Sqrt(2.0)), 0.05);
    }

    [Fact(DisplayName = "FR-187: silence gives -999.0 and finite band numbers")]
    public void Silence_Gives999()
    {
        var m = NoiseMeasurement.Measure(new float[Production]);

        m.LevelDbfs.Should().Be(-999.0);
        m.IsFinite.Should().BeTrue();
    }

    [Fact(DisplayName = "FR-187: the float entry (full scale 1.0) and the int16-scale hook give the same numbers")]
    public void FloatEntry_EqualsInt16Hook()
    {
        var ints = Window(Production, 150, 21, (100.0, 300.0));
        var shorts = ints.Select(v => (short)v).ToArray();
        var floats = shorts.Select(s => s / 32768f).ToArray();

        var viaFloat = NoiseMeasurement.Measure(floats);
        var viaShort = NoiseMeasurement.MeasureInt16Scale(shorts);

        viaFloat.LevelDbfs.Should().BeApproximately(viaShort.LevelDbfs, 1e-6);
        viaFloat.FloorDb.Should().BeApproximately(viaShort.FloorDb, 1e-6);
        viaFloat.Hum100Db.Should().BeApproximately(viaShort.Hum100Db, 1e-6);
        viaFloat.Hum50Db.Should().BeApproximately(viaShort.Hum50Db, 1e-6);
        viaFloat.Ft8BandDb.Should().BeApproximately(viaShort.Ft8BandDb, 1e-6);
    }

    [Fact(DisplayName = "FR-187: a constant offset (DC) changes the level but no band number")]
    public void Dc_CountsInLevelOnly()
    {
        var plain = Window(Production, 100, 31);
        var offset = plain.Select(v => v + 5000.0).ToArray();

        var a = NoiseMeasurement.MeasureInt16Scale(plain);
        var b = NoiseMeasurement.MeasureInt16Scale(offset);

        b.LevelDbfs.Should().BeGreaterThan(a.LevelDbfs + 10);
        b.FloorDb.Should().BeApproximately(a.FloorDb, 0.01);
        b.Hum100Db.Should().BeApproximately(a.Hum100Db, 0.01);
    }
}
