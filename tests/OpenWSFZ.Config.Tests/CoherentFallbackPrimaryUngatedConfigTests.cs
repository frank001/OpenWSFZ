using FluentAssertions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Config;
using System.Text.Json;
using Xunit;

namespace OpenWSFZ.Config.Tests;

/// <summary>
/// T1-ROUND0 (FR-152): <c>decoder.coherentFallbackPrimaryUngated</c> defaults to <c>true</c> (an absent key and a missing decoder section read true; ON since the Captain's decision of 2026-12-06); an explicit value survives
/// a load, an unrelated save and a reload. HK-035: what an ABSENT key deserialises to is checked through the real source-generated deserialisation and the real
/// <see cref="JsonConfigStore"/> path.
/// </summary>
public sealed class CoherentFallbackPrimaryUngatedConfigTests
{
    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "openwsfz-primungated-" + System.IO.Path.GetRandomFileName());
        public TempDirectory() => Directory.CreateDirectory(Path);
        public void Dispose() { try { Directory.Delete(Path, recursive: true); } catch { /* best-effort */ } }
    }

    private static string ConfigPath(TempDirectory dir) => System.IO.Path.Combine(dir.Path, "config.json");

    private static bool Effective(JsonConfigStore store) => (store.Current.Decoder ?? new DecoderConfig()).CoherentFallbackPrimaryUngated;

    // Both markers true so no migration rewrites the decoder section: the file under test is read as written.
    private const string MarkersOnly = "\"nhard40MigrationApplied\":true";

    [Fact(DisplayName = "FR-152: the code default is true, an absent key reads true, explicit values are read, the wire name is camelCase")]
    public void CodeDefault_IsFalse_AbsentKeyReadsFalse()
    {
        new DecoderConfig().CoherentFallbackPrimaryUngated.Should().BeTrue();
        JsonSerializer.Deserialize("""{"decoder":{}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!.CoherentFallbackPrimaryUngated.Should().BeTrue();
        JsonSerializer.Deserialize("""{}""", ConfigJsonContext.Default.AppConfig)!.Decoder.Should().BeNull("no decoder section: the daemon falls back to a new DecoderConfig, which is true");
        JsonSerializer.Deserialize("""{"decoder":{"coherentFallbackResidualUngated":true}}""", ConfigJsonContext.Default.AppConfig)!
            .Decoder!.CoherentFallbackPrimaryUngated.Should().BeTrue("the residual setting is a different key");
        JsonSerializer.Deserialize("""{"decoder":{"coherentFallbackPrimaryUngated":true}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!.CoherentFallbackPrimaryUngated.Should().BeTrue();
        JsonSerializer.Deserialize("""{"decoder":{"coherentFallbackPrimaryUngated":false}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!.CoherentFallbackPrimaryUngated.Should().BeFalse();

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new DecoderConfig { CoherentFallbackPrimaryUngated = true }, ConfigJsonContext.Default.DecoderConfig));
        doc.RootElement.GetProperty("coherentFallbackPrimaryUngated").GetBoolean().Should().BeTrue();
    }

    [Fact(DisplayName = "FR-152: an existing config file without the key loads true (ON on upgrade, intended); a file with no decoder section reads true; saved back it carries the key as true")]
    public async Task StoredWithoutTheKey_LoadsTrue()
    {
        using var dir = new TempDirectory();
        File.WriteAllText(ConfigPath(dir), "{\"decoder\":{\"kMinScorePass2\":10," + MarkersOnly + "}}");
        var store = new JsonConfigStore(ConfigPath(dir));
        Effective(store).Should().BeTrue();
        await store.SaveAsync(store.Current with { ShowCycleCountdown = !store.Current.ShowCycleCountdown });
        using (var written = JsonDocument.Parse(File.ReadAllText(ConfigPath(dir))))
            written.RootElement.GetProperty("decoder").GetProperty("coherentFallbackPrimaryUngated").GetBoolean().Should().BeTrue();

        File.WriteAllText(ConfigPath(dir), "{\"showCycleCountdown\":true," + MarkersOnly + "}");
        Effective(new JsonConfigStore(ConfigPath(dir))).Should().BeTrue();
    }

    [Theory(DisplayName = "FR-152: an explicit value survives a load, an unrelated save and a reload")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExplicitValue_Survives(bool expected)
    {
        using var dir = new TempDirectory();
        File.WriteAllText(ConfigPath(dir), "{\"decoder\":{\"kMinScorePass2\":10,\"coherentFallbackPrimaryUngated\":" + (expected ? "true" : "false") + "," + MarkersOnly + "}}");

        var store = new JsonConfigStore(ConfigPath(dir));
        Effective(store).Should().Be(expected);

        await store.SaveAsync(store.Current with { ShowCycleCountdown = !store.Current.ShowCycleCountdown });
        Effective(new JsonConfigStore(ConfigPath(dir))).Should().Be(expected);
    }
}
