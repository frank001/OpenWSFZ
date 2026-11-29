using System.Diagnostics;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// FIT-COST (FR-108, shim 20260086): the unit tests of the three changes to the native fit, against what each replaces. The helpers are <c>static</c> inside <c>subfeas_fit.c</c> and no
/// export is added for them, so they are checked by a C self-test, <c>tests/Ft8.FitProbe/native/fit_cost_selftest.c</c>, that <c>#include</c>s the product source (the same arrangement
/// as <c>SubfeasPrunedFreqSearchTests</c>). This test BUILDS AND RUNS it with the shipped flags and requires: F2 (the coarse-to-fine dt search: the lowest k wins an exact tie, 51 + 6
/// evaluations for an interior peak, the fallback to the full scan when no coarse candidate is valid, the cancel flag), F3a (the Hann table against a direct double convolution),
/// F3b (the closed-form smoothed tone track against the FFT convolution) and F1 (the drift search on the decimated product against the full rebuild at all 41 drift values).
/// It fails, it does not skip, when no C compiler can be found.
/// </summary>
public sealed class SubfeasFitCostSelfTests(ITestOutputHelper output)
{
    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "OpenWSFZ.slnx"))) return dir.FullName;
        throw new InvalidOperationException("OpenWSFZ.slnx not found above " + AppContext.BaseDirectory);
    }

    private static (int ExitCode, string Output) Python(string script, string scratch)
    {
        foreach (var exe in new[] { "python", "python3" })
        {
            try
            {
                var psi = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
                psi.ArgumentList.Add(script);
                psi.ArgumentList.Add(scratch);
                using var p = Process.Start(psi)!;
                var stdout = p.StandardOutput.ReadToEndAsync();
                var stderr = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(TimeSpan.FromMinutes(8)))
                {
                    p.Kill(entireProcessTree: true);
                    return (-1, "timed out after 8 minutes");
                }
                return (p.ExitCode, stdout.Result + stderr.Result);
            }
            catch (System.ComponentModel.Win32Exception) { /* try the next interpreter name */ }
        }
        return (3, "no python interpreter found");
    }

    [Fact(DisplayName = "FR-108: FIT-COST: F2 (lowest k wins a tie, 51 + 6 evaluations, fallback, cancel), F3a (Hann table), F3b (closed-form smoothing) and F1 (drift search on the decimated product, all 41 drift values) against what each replaces")]
    public void FitCost_NativeUnits_HoldAgainstTheirReferences()
    {
        string root = RepoRoot();
        string script = Path.Combine(root, "tests", "Ft8.FitProbe", "native", "run_fit_cost_selftest.py");
        string scratch = Path.Combine(Path.GetTempPath(), "fit_cost_selftest_" + Environment.ProcessId);

        var (code, text) = Python(script, scratch);
        output.WriteLine(text);
        try { Directory.Delete(scratch, recursive: true); } catch (IOException) { /* a still-open exe handle: leave it to the temp cleaner */ }

        code.Should().NotBe(3, "a C compiler is needed to build the self-test (the same one that builds libft8)");
        code.Should().Be(0, "the self-test's own assertions must all hold; its output is above");
        text.Should().Contain("ALL PASS");
        text.Should().Contain("F2 done");
        text.Should().MatchRegex(@"F3a: max relative error of den_tab");
        text.Should().MatchRegex(@"F3b: pattern 2");
        text.Should().MatchRegex(@"F1 \[drift -0\.10 \(the range edge\), strong noise\].*argmax bin equal at 41 of 41");
    }
}
