using FluentAssertions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Config;
using System.Text.Json;
using Xunit;

namespace OpenWSFZ.Config.Tests;

/// <summary>
/// T1-ROUND0 (FR-152): <c>decoder.coherentFallbackPrimaryUngated</c> defaults to <c>false</c> (an absent key and a missing decoder section read false); an explicit value survives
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

    [Fact(DisplayName = "FR-152: the code default is false, an absent key reads false, explicit values are read, the wire name is camelCase")]
    public void CodeDefault_IsFalse_AbsentKeyReadsFalse()
    {
        new DecoderConfig().CoherentFallbackPrimaryUngated.Should().BeFalse();
        JsonSerializer.Deserialize("""{"decoder":{}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!.CoherentFallbackPrimaryUngated.Should().BeFalse();
        JsonSerializer.Deserialize("""{}""", ConfigJsonContext.Default.AppConfig)!.Decoder.Should().BeNull("no decoder section: the daemon falls back to a new DecoderConfig, which is false");
        JsonSerializer.Deserialize("""{"decoder":{"coherentFallbackResidualUngated":true}}""", ConfigJsonContext.Default.AppConfig)!
            .Decoder!.CoherentFallbackPrimaryUngated.Should().BeFalse("the residual setting is a different key");
        JsonSerializer.Deserialize("""{"decoder":{"coherentFallbackPrimaryUngated":true}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!.CoherentFallbackPrimaryUngated.Should().BeTrue();
        JsonSerializer.Deserialize("""{"decoder":{"coherentFallbackPrimaryUngated":false}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!.CoherentFallbackPrimaryUngated.Should().BeFalse();

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new DecoderConfig { CoherentFallbackPrimaryUngated = true }, ConfigJsonContext.Default.DecoderConfig));
        doc.RootElement.GetProperty("coherentFallbackPrimaryUngated").GetBoolean().Should().BeTrue();
    }

    [Fact(DisplayName = "FR-152: a stored decoder section without the key loads false; a file with no decoder section reads false")]
    public void StoredWithoutTheKey_LoadsFalse()
    {
        using var dir = new TempDirectory();
        File.WriteAllText(ConfigPath(dir), "{\"decoder\":{\"kMinScorePass2\":10," + MarkersOnly + "}}");
        Effective(new JsonConfigStore(ConfigPath(dir))).Should().BeFalse();

        File.WriteAllText(ConfigPath(dir), "{\"showCycleCountdown\":true," + MarkersOnly + "}");
        Effective(new JsonConfigStore(ConfigPath(dir))).Should().BeFalse();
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
