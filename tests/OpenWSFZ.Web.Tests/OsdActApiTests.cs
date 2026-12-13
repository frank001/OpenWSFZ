using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using OpenWSFZ.Abstractions;
using Xunit;

namespace OpenWSFZ.Web.Tests;

/// <summary>OSD-ACT (FR-181): the setting through the config API (an overlay, HK-035), the mark on the wire, and the page that acts on it.</summary>
[Trait("Category", "Integration")]
public sealed class OsdActApiTests : IClassFixture<WebTestFactory>
{
    private readonly WebTestFactory _factory;

    public OsdActApiTests(WebTestFactory factory) => _factory = factory;

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    [Fact(DisplayName = "FR-181: POST /api/v1/config sets decoder.osdShowUnconfirmed, and a body without the key keeps it")]
    public async Task PostConfig_Overlay()
    {
        var store = _factory.Services.GetRequiredService<IConfigStore>();
        await store.SaveAsync(new AppConfig() with { Decoder = new DecoderConfig() });
        var client = _factory.CreateClient();

        var r1 = await client.PostAsync("/api/v1/config", Json("""{"decoder":{"osdShowUnconfirmed":true}}"""));
        r1.StatusCode.Should().Be(HttpStatusCode.OK);
        store.Current.Decoder!.OsdShowUnconfirmed.Should().BeTrue();

        var r2 = await client.PostAsync("/api/v1/config", Json("""{"decoder":{"kMinScorePass2":12}}"""));
        r2.StatusCode.Should().Be(HttpStatusCode.OK);
        store.Current.Decoder!.OsdShowUnconfirmed.Should().BeTrue("an overlay without the key keeps it");
    }

    [Fact(DisplayName = "FR-181: the decode sent to the page carries osdUnconfirmed only when true")]
    public void Wire_Name()
    {
        var row = new DecodeResult("12:00:00", -18, 0.2, 1500, "CQ Q1ABC JO22") { OsdRescued = true };
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

        JsonSerializer.Serialize(row, options).Should().NotContain("osd", "the other OSD flags stay server side");
        JsonSerializer.Serialize(row with { OsdUnconfirmed = true }, options).Should().Contain("\"osdUnconfirmed\":true");
    }

    [Fact(DisplayName = "FR-181: the page serves the mark and the script that reads it")]
    public async Task Page_ServesTheMark()
    {
        var client = _factory.CreateClient();
        (await client.GetStringAsync("/js/decodeRowClasses.js")).Should().Contain("osdUnconfirmed");
        (await client.GetStringAsync("/css/app.css")).Should().Contain(".unconfirmed-badge");
    }
}
