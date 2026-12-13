using System.Text.Json;
using FluentAssertions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Config;
using Xunit;

namespace OpenWSFZ.Config.Tests;

/// <summary>
/// OSD-WEAK (FR-177): <c>decoder.osdWeak</c> defaults to <c>true</c> (an absent key and a missing decoder section read true; ON since the Captain's decision of 2026-12-13) and is independent of <c>decoder.osdRescue</c>.
/// HK-035: what an ABSENT key deserialises to is checked through the real source-generated deserialisation and the real store.
/// </summary>
public sealed class OsdWeakConfigTests
{
    [Fact(DisplayName = "FR-177: the default is true, an absent key reads true whatever osdRescue says, explicit values are read, the wire name is camelCase")]
    public void Default_IsTrue()
    {
        new DecoderConfig().OsdWeak.Should().BeTrue();
        JsonSerializer.Deserialize("""{"decoder":{}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!.OsdWeak.Should().BeTrue();
        JsonSerializer.Deserialize("""{"decoder":{"osdRescue":false}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!.OsdWeak.Should().BeTrue();
        JsonSerializer.Deserialize("""{}""", ConfigJsonContext.Default.AppConfig)!.Decoder.Should().BeNull("no decoder section: the daemon falls back to a new DecoderConfig, which is true");
        JsonSerializer.Deserialize("""{"decoder":{"osdWeak":false}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!.OsdWeak.Should().BeFalse();
        var on = JsonSerializer.Deserialize("""{"decoder":{"osdRescue":false,"osdWeak":true}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!;
        on.OsdWeak.Should().BeTrue();
        on.OsdRescue.Should().BeFalse();

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new DecoderConfig { OsdWeak = true }, ConfigJsonContext.Default.DecoderConfig));
        doc.RootElement.GetProperty("osdWeak").GetBoolean().Should().BeTrue();
    }

    [Theory(DisplayName = "FR-177: a stored file without the key loads true (ON on upgrade); an explicit value survives an unrelated save and a reload")]
    [InlineData("", true)]
    [InlineData("\"osdWeak\":true,", true)]
    [InlineData("\"osdWeak\":false,", false)]
    public async Task Stored_Value_Survives(string key, bool expected)
    {
        var dir = Path.Combine(Path.GetTempPath(), "openwsfz-osdw-" + Path.GetRandomFileName());
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "config.json");
            File.WriteAllText(path, "{\"decoder\":{\"kMinScorePass2\":10," + key + "\"nhard40MigrationApplied\":true}}");
            var store = new JsonConfigStore(path);
            store.Current.Decoder!.OsdWeak.Should().Be(expected);

            await store.SaveAsync(store.Current with { ShowCycleCountdown = !store.Current.ShowCycleCountdown });
            new JsonConfigStore(path).Current.Decoder!.OsdWeak.Should().Be(expected);

            File.WriteAllText(path, "{\"showCycleCountdown\":true}");
            (new JsonConfigStore(path).Current.Decoder ?? new DecoderConfig()).OsdWeak.Should().BeTrue("no decoder section");
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* best-effort */ }
        }
    }
}
