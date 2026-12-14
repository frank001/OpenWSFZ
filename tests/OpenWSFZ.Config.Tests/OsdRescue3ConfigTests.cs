using System.Text.Json;
using FluentAssertions;
using OpenWSFZ.Abstractions;
using Xunit;

namespace OpenWSFZ.Config.Tests;

/// <summary>OSD-RESCUE3 (FR-185): <c>decoder.osdRescueOrder3</c> defaults to <c>false</c>, an explicit value survives a load, a save and a reload.</summary>
public sealed class OsdRescue3ConfigTests
{
    [Fact(DisplayName = "FR-185: the default is false, an absent key reads false, explicit values are read, the wire name is osdRescueOrder3")]
    public void DefaultAndWireName()
    {
        new DecoderConfig().OsdRescueOrder3.Should().BeFalse();
        JsonSerializer.Deserialize("""{"decoder":{}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!.OsdRescueOrder3.Should().BeFalse();
        JsonSerializer.Deserialize("""{"decoder":{"osdRescueOrder3":true}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!.OsdRescueOrder3.Should().BeTrue();

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new DecoderConfig { OsdRescueOrder3 = true }, ConfigJsonContext.Default.DecoderConfig));
        doc.RootElement.GetProperty("osdRescueOrder3").GetBoolean().Should().BeTrue();
    }

    [Theory(DisplayName = "FR-185: an explicit value survives a load, an unrelated save and a reload")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExplicitValue_Survives(bool expected)
    {
        var dir = Path.Combine(Path.GetTempPath(), "openwsfz-osd3-" + Path.GetRandomFileName());
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "config.json");
            File.WriteAllText(path, "{\"decoder\":{\"kMinScorePass2\":10,\"osdRescueOrder3\":" + (expected ? "true" : "false") + ",\"nhard40MigrationApplied\":true}}");
            var store = new JsonConfigStore(path);
            store.Current.Decoder!.OsdRescueOrder3.Should().Be(expected);

            await store.SaveAsync(store.Current with { ShowCycleCountdown = !store.Current.ShowCycleCountdown });
            new JsonConfigStore(path).Current.Decoder!.OsdRescueOrder3.Should().Be(expected);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* best-effort */ }
        }
    }
}
