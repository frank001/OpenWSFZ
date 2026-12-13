using System.Text.Json;
using FluentAssertions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Config;
using Xunit;

namespace OpenWSFZ.Config.Tests;

/// <summary>OSD-ACT (FR-181): <c>decoder.osdShowUnconfirmed</c> defaults to <c>false</c>; an absent key reads false; the wire name is camelCase.</summary>
public sealed class OsdActConfigTests
{
    [Fact(DisplayName = "FR-181: the default is false, an absent key reads false, an explicit true reads true")]
    public void Default_IsFalse()
    {
        new DecoderConfig().OsdShowUnconfirmed.Should().BeFalse();
        JsonSerializer.Deserialize("""{"decoder":{}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!.OsdShowUnconfirmed.Should().BeFalse();
        JsonSerializer.Deserialize("""{"decoder":{"osdShowUnconfirmed":true}}""", ConfigJsonContext.Default.AppConfig)!.Decoder!.OsdShowUnconfirmed.Should().BeTrue();

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new DecoderConfig { OsdShowUnconfirmed = true }, ConfigJsonContext.Default.DecoderConfig));
        doc.RootElement.GetProperty("osdShowUnconfirmed").GetBoolean().Should().BeTrue();
    }
}
