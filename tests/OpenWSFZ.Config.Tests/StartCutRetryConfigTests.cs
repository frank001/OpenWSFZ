using FluentAssertions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Config;
using System.Text.Json;
using Xunit;

namespace OpenWSFZ.Config.Tests;

/// <summary>
/// START-CUT (FR-168): <c>decoder.startCutRetry</c> defaults to <c>true</c> (an absent key and a missing decoder section read true; ON since the Captain's decision of 2026-12-12); an explicit value survives a load, an
/// unrelated save and a reload. HK-035: what an ABSENT key deserialises to is checked through the real source-generated deserialisation and the real <see cref="JsonConfigStore"/>.
/// </summary>
public sealed class StartCutRetryConfigTests
{
    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "openwsfz-startcut-" + System.IO.Path.GetRandomFileName());
        public TempDirectory() => Directory.CreateDirectory(Path);
        public void Dispose() { try { Directory.Delete(Path, recursive: true); } catch { /* best-effort */ } }
    }

    private static string ConfigPath(TempDirectory dir) => System.IO.Path.Combine(dir.Path, "config.json");

    private static bool Effective(JsonConfigStore store) => (store.Current.Decoder ?? new DecoderConfig()).StartCutRetry;

    // Both markers true so no migration rewrites the decoder section: the file under test is read as written.
    private const string MarkersOnly = "\"nhard40MigrationApplied\":true";

    [Fact(DisplayName = "FR-168: the code default is true, an absent key reads true, explicit values are read, the wire name is camelCase")]
    public void CodeDefault_IsTrue_AbsentKeyReadsTrue()
    {
        new DecoderConfig().StartCutRetry.Should().BeTrue();
        JsonSerializer.Deserialize("""{"decoder":{}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!.StartCutRetry.Should().BeTrue();
        JsonSerializer.Deserialize("""{}""", ConfigJsonContext.Default.AppConfig)!.Decoder.Should().BeNull("no decoder section: the daemon falls back to a new DecoderConfig, which is true");
        JsonSerializer.Deserialize("""{"decoder":{"startCutRetry":true}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!.StartCutRetry.Should().BeTrue();
        JsonSerializer.Deserialize("""{"decoder":{"startCutRetry":false}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!.StartCutRetry.Should().BeFalse();

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new DecoderConfig { StartCutRetry = true }, ConfigJsonContext.Default.DecoderConfig));
        doc.RootElement.GetProperty("startCutRetry").GetBoolean().Should().BeTrue();
    }

    [Fact(DisplayName = "FR-168: an existing config file without the key loads true (ON on upgrade, intended), as does one with no decoder section; saved back it carries the key as true")]
    public async Task StoredWithoutTheKey_LoadsTrue()
    {
        using var dir = new TempDirectory();
        File.WriteAllText(ConfigPath(dir), "{\"decoder\":{\"kMinScorePass2\":10," + MarkersOnly + "}}");
        var store = new JsonConfigStore(ConfigPath(dir));
        Effective(store).Should().BeTrue();
        await store.SaveAsync(store.Current with { ShowCycleCountdown = !store.Current.ShowCycleCountdown });
        using (var written = JsonDocument.Parse(File.ReadAllText(ConfigPath(dir))))
            written.RootElement.GetProperty("decoder").GetProperty("startCutRetry").GetBoolean().Should().BeTrue();

        File.WriteAllText(ConfigPath(dir), "{\"showCycleCountdown\":true," + MarkersOnly + "}");
        Effective(new JsonConfigStore(ConfigPath(dir))).Should().BeTrue();
    }

    [Theory(DisplayName = "FR-168: an explicit value survives a load, an unrelated save and a reload")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExplicitValue_Survives(bool expected)
    {
        using var dir = new TempDirectory();
        File.WriteAllText(ConfigPath(dir), "{\"decoder\":{\"kMinScorePass2\":10,\"startCutRetry\":" + (expected ? "true" : "false") + "," + MarkersOnly + "}}");

        var store = new JsonConfigStore(ConfigPath(dir));
        Effective(store).Should().Be(expected);

        await store.SaveAsync(store.Current with { ShowCycleCountdown = !store.Current.ShowCycleCountdown });
        Effective(new JsonConfigStore(ConfigPath(dir))).Should().Be(expected);
    }
}
