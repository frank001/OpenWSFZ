using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using OpenWSFZ.Abstractions;
using Xunit;

namespace OpenWSFZ.Web.Tests;

/// <summary>OSD-RESCUE3 (FR-185): <c>decoder.osdRescueOrder3</c> through the config API. HK-035: the POST is an overlay.</summary>
public sealed class OsdRescue3ApiTests : IClassFixture<WebTestFactory>
{
    private readonly WebTestFactory _factory;

    public OsdRescue3ApiTests(WebTestFactory factory) => _factory = factory;

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    [Fact(DisplayName = "FR-185: a stored false is kept by a save of the decoder section without the key, as the Settings page sends it")]
    public async Task PostConfig_Overlay()
    {
        var store = _factory.Services.GetRequiredService<IConfigStore>();
        await store.SaveAsync(new AppConfig() with { Decoder = new DecoderConfig { KMinScorePass2 = 11 } });
        var client = _factory.CreateClient();
        store.Current.Decoder!.OsdRescueOrder3.Should().BeTrue();

        var r1 = await client.PostAsync("/api/v1/config", Json("""{"decoder":{"osdRescueOrder3":false}}"""));
        r1.StatusCode.Should().Be(HttpStatusCode.OK);
        store.Current.Decoder!.OsdRescueOrder3.Should().BeFalse();

        var r2 = await client.PostAsync("/api/v1/config", Json("""{"decoder":{"kMinScorePass2":12,"osdCorrThreshold":0.1,"osdNhardMax":24}}"""));
        r2.StatusCode.Should().Be(HttpStatusCode.OK);
        store.Current.Decoder!.OsdRescueOrder3.Should().BeFalse("an overlay without the key keeps an explicit false");
        store.Current.Decoder.KMinScorePass2.Should().Be(12);
    }
}
