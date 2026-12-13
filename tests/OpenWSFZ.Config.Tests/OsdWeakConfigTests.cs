using System.Text.Json;
using FluentAssertions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Config;
using Xunit;

namespace OpenWSFZ.Config.Tests;

/// <summary>
/// OSD-WEAK (FR-177): <c>decoder.osdWeak</c> defaults to <c>false</c> (an absent key and a missing decoder section read false) and is independent of <c>decoder.osdRescue</c>.
/// HK-035: what an ABSENT key deserialises to is checked through the real source-generated deserialisation and the real store.
/// </summary>
public sealed class OsdWeakConfigTests
{
    [Fact(DisplayName = "FR-177: the default is false, an absent key reads false whatever osdRescue says, explicit values are read, the wire name is camelCase")]
    public void Default_IsFalse()
    {
        new DecoderConfig().OsdWeak.Should().BeFalse();
        JsonSerializer.Deserialize("""{"decoder":{}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!.OsdWeak.Should().BeFalse();
        JsonSerializer.Deserialize("""{"decoder":{"osdRescue":true}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!.OsdWeak.Should().BeFalse();
        var on = JsonSerializer.Deserialize("""{"decoder":{"osdRescue":false,"osdWeak":true}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!;
        on.OsdWeak.Should().BeTrue();
        on.OsdRescue.Should().BeFalse();

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new DecoderConfig { OsdWeak = true }, ConfigJsonContext.Default.DecoderConfig));
        doc.RootElement.GetProperty("osdWeak").GetBoolean().Should().BeTrue();
    }

    [Theory(DisplayName = "FR-177: a stored file without the key loads false; an explicit value survives an unrelated save and a reload")]
    [InlineData("", false)]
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
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* best-effort */ }
        }
    }
}
