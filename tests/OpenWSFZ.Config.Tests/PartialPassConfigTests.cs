using System.Text.Json;
using FluentAssertions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Config;
using Xunit;

namespace OpenWSFZ.Config.Tests;

/// <summary>
/// decodes-before-slot-end (FR-127): <c>decoder.partialPassEnabled</c> (default true) and <c>decoder.partialPassAtSeconds</c> (default 13.0, 12.0 to
/// 14.5), and the removed early-decode keys switching nothing on.
/// </summary>
/// <remarks>In the <c>ConsoleError</c> collection: loading a file with a removed key writes to <c>Console.Error</c>, which another class there captures.</remarks>
[Collection("ConsoleError")]
public sealed class PartialPassConfigTests
{
    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "openwsfz-partialpass-" + System.IO.Path.GetRandomFileName());
        public TempDirectory() => Directory.CreateDirectory(Path);
        public void Dispose() { try { Directory.Delete(Path, recursive: true); } catch { /* best-effort */ } }
    }

    private static DecoderConfig Effective(JsonConfigStore store) => store.Current.Decoder ?? new DecoderConfig();

    private static JsonConfigStore StoreWith(TempDirectory dir, string json)
    {
        var path = System.IO.Path.Combine(dir.Path, "config.json");
        File.WriteAllText(path, json);
        return new JsonConfigStore(path);
    }

    [Fact(DisplayName = "FR-127: the defaults are on and 13.0 s, for a new config, an absent key and a missing decoder section; the wire names are camelCase")]
    public void Defaults()
    {
        (new DecoderConfig().PartialPassEnabled, new DecoderConfig().PartialPassAtSeconds).Should().Be((true, 13.0));
        var decoder = JsonSerializer.Deserialize("""{"decoder":{}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!;
        (decoder.PartialPassEnabled, decoder.PartialPassAtSeconds).Should().Be((true, 13.0));

        using var dir = new TempDirectory();
        var effective = Effective(StoreWith(dir, "{}"));
        (effective.PartialPassEnabled, effective.PartialPassAtSeconds).Should().Be((true, 13.0));

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new DecoderConfig(), ConfigJsonContext.Default.DecoderConfig));
        doc.RootElement.GetProperty("partialPassEnabled").GetBoolean().Should().BeTrue();
        doc.RootElement.GetProperty("partialPassAtSeconds").GetDouble().Should().Be(13.0);
    }

    [Fact(DisplayName = "FR-127: explicit values survive a load, an unrelated save and a reload")]
    public async Task ExplicitValues_Survive()
    {
        using var dir = new TempDirectory();
        var store = StoreWith(dir, """{"decoder":{"partialPassEnabled":false,"partialPassAtSeconds":12.5,"nhard40MigrationApplied":true}}""");

        await store.SaveAsync(store.Current with { ShowCycleCountdown = !store.Current.ShowCycleCountdown });
        var reloaded = Effective(new JsonConfigStore(System.IO.Path.Combine(dir.Path, "config.json")));

        (reloaded.PartialPassEnabled, reloaded.PartialPassAtSeconds).Should().Be((false, 12.5));
    }

    [Theory(DisplayName = "FR-127: the cut is clamped to 12.0 to 14.5 s; not a number reads as 13.0")]
    [InlineData(13.0, 13.0)]
    [InlineData(11.9, 12.0)]
    [InlineData(0.0, 12.0)]
    [InlineData(14.6, 14.5)]
    [InlineData(99.0, 14.5)]
    [InlineData(double.NaN, 13.0)]
    public void Clamp(double stored, double expected)
    {
        DecoderConfig.ClampPartialPassAtSeconds(stored).Should().Be(expected);
        new DecoderConfig { PartialPassAtSeconds = stored }.PartialPassAtSeconds.Should().Be(expected, "the setting never holds a value out of range");
    }

    [Fact(DisplayName = "FR-127: a stored earlyDecodeEnabled or earlyDecodeCutSeconds switches nothing on and changes no cut")]
    public void RemovedEarlyDecodeKeys_SwitchNothingOn()
    {
        using var dir = new TempDirectory();
        var effective = Effective(StoreWith(dir,
            """{"decoder":{"partialPassEnabled":false,"earlyDecodeEnabled":true,"earlyDecodeCutSeconds":2.0,"nhard40MigrationApplied":true}}"""));

        (effective.PartialPassEnabled, effective.PartialPassAtSeconds).Should().Be((false, 13.0));
    }
}
