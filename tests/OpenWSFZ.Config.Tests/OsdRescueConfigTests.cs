using System.Text.Json;
using FluentAssertions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Config;
using Xunit;

namespace OpenWSFZ.Config.Tests;

/// <summary>
/// OSD-RESCUE (FR-174): <c>decoder.osdRescue</c> defaults to <c>true</c> (an absent key and a missing decoder section read true; ON since the Captain's decision of 2026-12-13); an explicit value survives a load, an
/// unrelated save and a reload. HK-035: what an ABSENT key deserialises to is checked through the real source-generated deserialisation and the real store.
/// </summary>
public sealed class OsdRescueConfigTests
{
    [Fact(DisplayName = "FR-174: the default is true, an absent key reads true, an explicit false reads false, the wire name is camelCase")]
    public void Default_IsTrue()
    {
        new DecoderConfig().OsdRescue.Should().BeTrue();
        JsonSerializer.Deserialize("""{"decoder":{}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!.OsdRescue.Should().BeTrue();
        JsonSerializer.Deserialize("""{}""", ConfigJsonContext.Default.AppConfig)!.Decoder.Should().BeNull("no decoder section: the daemon falls back to a new DecoderConfig, which is true");
        JsonSerializer.Deserialize("""{"decoder":{"osdRescue":false}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!.OsdRescue.Should().BeFalse();
        JsonSerializer.Deserialize("""{"decoder":{"osdRescue":true}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!.OsdRescue.Should().BeTrue();

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new DecoderConfig { OsdRescue = true }, ConfigJsonContext.Default.DecoderConfig));
        doc.RootElement.GetProperty("osdRescue").GetBoolean().Should().BeTrue();
    }

    [Fact(DisplayName = "FR-174: an existing config file without the key, or without a decoder section, loads true (ON on upgrade)")]
    public void StoredWithoutTheKey_LoadsTrue()
    {
        var dir = Path.Combine(Path.GetTempPath(), "openwsfz-osd-" + Path.GetRandomFileName());
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "config.json");
            File.WriteAllText(path, "{\"decoder\":{\"kMinScorePass2\":10,\"nhard40MigrationApplied\":true}}");
            new JsonConfigStore(path).Current.Decoder!.OsdRescue.Should().BeTrue();

            File.WriteAllText(path, "{\"showCycleCountdown\":true}");
            (new JsonConfigStore(path).Current.Decoder ?? new DecoderConfig()).OsdRescue.Should().BeTrue();
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* best-effort */ }
        }
    }

    [Theory(DisplayName = "FR-174: an explicit value survives a load, an unrelated save and a reload")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExplicitValue_Survives(bool expected)
    {
        var dir = Path.Combine(Path.GetTempPath(), "openwsfz-osd-" + Path.GetRandomFileName());
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "config.json");
            File.WriteAllText(path, "{\"decoder\":{\"kMinScorePass2\":10,\"osdRescue\":" + (expected ? "true" : "false") + ",\"nhard40MigrationApplied\":true}}");
            var store = new JsonConfigStore(path);
            store.Current.Decoder!.OsdRescue.Should().Be(expected);

            await store.SaveAsync(store.Current with { ShowCycleCountdown = !store.Current.ShowCycleCountdown });
            new JsonConfigStore(path).Current.Decoder!.OsdRescue.Should().Be(expected);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* best-effort */ }
        }
    }
}
