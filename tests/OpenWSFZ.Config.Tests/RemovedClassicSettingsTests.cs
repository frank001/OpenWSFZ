using FluentAssertions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Config;
using System.Text.Json;
using Xunit;

namespace OpenWSFZ.Config.Tests;

/// <summary>
/// REMOVE-CLASSIC (spec <c>docs/decoder-rebuild/spec-remove-classic.md</c> §2(f) and §4 (i)): a stored config written by an older build still holds the
/// <c>decoder</c> keys of the classic decoder. They are ignored, named ONCE in the start-up log (key names only, never values), and the next save writes none of them;
/// the keys of settings the lean engine reads stay. All values are synthetic.
/// </summary>
/// <remarks>
/// The class is in the <c>ConsoleError</c> collection because the tests capture <c>Console.Error</c> (a process-global).
/// </remarks>
[Collection("ConsoleError")]
public sealed class RemovedClassicSettingsTests
{
    /// <summary>The 11 keys the change removes, as an older build wrote them.</summary>
    private static readonly string[] RemovedKeys =
    [
        "engine", "leanEngineMigrationApplied",
        "subtractionEnabled", "subtractionOnMigrationApplied", "subtractionMaxThreads",
        "decodingDepth",
        "coherentFallbackEnabled", "coherentFallbackMultiSet",
        "lateSubtractionRound",
        "earlyDecodeEnabled", "earlyDecodeCutSeconds",
    ];

    /// <summary>A value no log line may carry: the log line names keys, never values.</summary>
    private const string SentinelValue = "sentinel-value-zq9";

    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "openwsfz-removed-" + System.IO.Path.GetRandomFileName());
        public TempDirectory() => Directory.CreateDirectory(Path);
        public void Dispose() { try { Directory.Delete(Path, recursive: true); } catch { /* best-effort */ } }
    }

    private static string ConfigPath(TempDirectory dir) => System.IO.Path.Combine(dir.Path, "config.json");

    /// <summary>A decoder section holding every removed key (with the sentinel as a string value where the key takes a string) beside kept ones.</summary>
    private static string DecoderWithEveryRemovedKey()
    {
        var removed = string.Join(",", RemovedKeys.Select(k => $"\"{k}\":\"{SentinelValue}\""));
        // nhard markers true: the nhard migrations do not act, so the only thing that can write the file back is a deliberate save.
        return "{\"decoder\":{\"kMinScorePass2\":12,\"threads\":3,\"effort\":\"fast\",\"cqApEnabled\":true,"
             + "\"nhard40MigrationApplied\":true,\"nhard24MigrationApplied\":true," + removed + "}}";
    }

    private static (JsonConfigStore Store, string[] Lines) LoadCapturingStderr(string path)
    {
        var original = Console.Error;
        var captured = new StringWriter();
        Console.SetError(captured);
        JsonConfigStore store;
        try { store = new JsonConfigStore(path); }
        finally { Console.SetError(original); }
        return (store, captured.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact(DisplayName = "FR-077, FR-082, FR-083, FR-100, FR-102, FR-109: REMOVE-CLASSIC: a config holding every removed key loads, logs exactly one line naming them (never a value), keeps the kept keys, and the next save writes none of them")]
    public async Task EveryRemovedKey_LoadsLogsOnce_AndIsDroppedOnTheNextSave()
    {
        using var dir = new TempDirectory();
        var path = ConfigPath(dir);
        File.WriteAllText(path, DecoderWithEveryRemovedKey());

        var (store, lines) = LoadCapturingStderr(path);

        // the daemon starts normally: the store loads and the kept settings are as written
        var decoder = store.Current.Decoder;
        decoder.Should().NotBeNull();
        decoder!.KMinScorePass2.Should().Be(12);
        decoder.Threads.Should().Be(3);
        decoder.Effort.Should().Be("fast");
        decoder.CqApEnabled.Should().BeTrue();

        // exactly one line, every key named, no value, no unrelated key
        var removedLines = lines.Where(l => l.Contains("ignoring removed settings")).ToArray();
        removedLines.Should().HaveCount(1, "one line, however many keys were found");
        foreach (var key in RemovedKeys)
            removedLines[0].Should().Contain(key);
        removedLines[0].Should().NotContain(SentinelValue, "key names only, never values");
        removedLines[0].Should().NotContain("kMinScorePass2").And.NotContain("threads", "kept keys are not named");
        removedLines[0].Should().Contain("dropped on the next save");

        // the load itself does not rewrite the file; the next save does, without any removed key
        File.ReadAllText(path).Should().Contain("\"engine\"", "the stored file is not rewritten by a load");
        await store.SaveAsync(store.Current with { ShowCycleCountdown = !store.Current.ShowCycleCountdown });

        using var written = JsonDocument.Parse(File.ReadAllText(path));
        var writtenDecoder = written.RootElement.GetProperty("decoder");
        foreach (var key in RemovedKeys)
            writtenDecoder.TryGetProperty(key, out _).Should().BeFalse($"the save must not write the removed key '{key}'");
        writtenDecoder.GetProperty("kMinScorePass2").GetInt32().Should().Be(12);
        writtenDecoder.GetProperty("threads").GetInt32().Should().Be(3);

        // and the saved file loads again without the line
        var (_, secondLines) = LoadCapturingStderr(path);
        secondLines.Should().NotContain(l => l.Contains("ignoring removed settings"), "once: the saved file has none of the keys");
    }

    [Fact(DisplayName = "FR-109: REMOVE-CLASSIC: only the removed keys that are present are named, and a file with none logs nothing")]
    public void OnlyPresentRemovedKeysAreNamed()
    {
        using var dir = new TempDirectory();
        var path = ConfigPath(dir);
        File.WriteAllText(path, "{\"decoder\":{\"nhard40MigrationApplied\":true,\"nhard24MigrationApplied\":true,\"engine\":\"x\",\"decodingDepth\":\"Deep\"}}");

        var (_, lines) = LoadCapturingStderr(path);

        var line = lines.Single(l => l.Contains("ignoring removed settings"));
        line.Should().Contain("engine").And.Contain("decodingDepth");
        line.Should().NotContain("subtractionEnabled").And.NotContain("earlyDecodeEnabled");

        using var dir2 = new TempDirectory();
        var path2 = ConfigPath(dir2);
        File.WriteAllText(path2, "{\"decoder\":{\"nhard40MigrationApplied\":true,\"nhard24MigrationApplied\":true,\"effort\":\"normal\"}}");
        var (_, none) = LoadCapturingStderr(path2);
        none.Should().NotContain(l => l.Contains("ignoring removed settings"));

        using var dir3 = new TempDirectory();
        var path3 = ConfigPath(dir3);
        File.WriteAllText(path3, "{\"engine\":\"classic\"}");   // the same word outside the decoder section is not a decoder key
        var (_, outside) = LoadCapturingStderr(path3);
        outside.Should().NotContain(l => l.Contains("ignoring removed settings"));
    }

    [Fact(DisplayName = "FR-109: REMOVE-CLASSIC: a fresh install's new config carries none of the removed keys")]
    public void FreshInstall_HasNoRemovedKey()
    {
        using var dir = new TempDirectory();
        var path = ConfigPath(dir);

        var (_, lines) = LoadCapturingStderr(path);

        lines.Should().NotContain(l => l.Contains("ignoring removed settings"));
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var decoder = doc.RootElement.GetProperty("decoder");
        foreach (var key in RemovedKeys)
            decoder.TryGetProperty(key, out _).Should().BeFalse($"a new config must not write '{key}'");
    }

    [Fact(DisplayName = "FR-109: REMOVE-CLASSIC: the decoder record has no property for any removed key, and the kept settings are still there")]
    public void DecoderConfig_HasNoRemovedProperty_AndKeepsTheLeanOnes()
    {
        var names = typeof(DecoderConfig).GetProperties().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var key in RemovedKeys)
            names.Should().NotContain(key, $"'{key}' was removed");

        // the settings lean reads (spec §1): not removed
        names.Should().Contain(
        [
            "KMinScorePass2", "OsdCorrThreshold", "OsdNhardMax", "Nhard40MigrationApplied", "Nhard24MigrationApplied",
            "CoherentFallbackAudio", "CoherentFallbackResidualUngated", "CoherentFallbackResidualCandidates",
            "CqApEnabled", "CrossCyclePrior", "CrossCyclePriorShadow", "Threads", "Effort",
        ]);
    }
}
