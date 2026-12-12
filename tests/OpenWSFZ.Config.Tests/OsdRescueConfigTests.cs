using System.Text.Json;
using FluentAssertions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Config;
using Xunit;

namespace OpenWSFZ.Config.Tests;

/// <summary>
/// OSD-RESCUE (FR-174): <c>decoder.osdRescue</c> defaults to <c>false</c> (an absent key and a missing decoder section read false); an explicit value survives a load, an
/// unrelated save and a reload. HK-035: what an ABSENT key deserialises to is checked through the real source-generated deserialisation and the real store.
/// </summary>
public sealed class OsdRescueConfigTests
{
    [Fact(DisplayName = "FR-174: the default is false, an absent key reads false, the wire name is camelCase")]
    public void Default_IsFalse()
    {
        new DecoderConfig().OsdRescue.Should().BeFalse();
        JsonSerializer.Deserialize("""{"decoder":{}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!.OsdRescue.Should().BeFalse();
        JsonSerializer.Deserialize("""{"decoder":{"osdRescue":true}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!.OsdRescue.Should().BeTrue();

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new DecoderConfig { OsdRescue = true }, ConfigJsonContext.Default.DecoderConfig));
        doc.RootElement.GetProperty("osdRescue").GetBoolean().Should().BeTrue();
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
