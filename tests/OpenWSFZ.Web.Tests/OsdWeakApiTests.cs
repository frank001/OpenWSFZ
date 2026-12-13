using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using OpenWSFZ.Abstractions;
using Xunit;

namespace OpenWSFZ.Web.Tests;

/// <summary>OSD-WEAK (FR-177): <c>decoder.osdWeak</c> through the config API. HK-035: the POST is an overlay.</summary>
[Trait("Category", "Integration")]
public sealed class OsdWeakApiTests : IClassFixture<WebTestFactory>
{
    private readonly WebTestFactory _factory;

    public OsdWeakApiTests(WebTestFactory factory) => _factory = factory;

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    [Fact(DisplayName = "FR-177: POST /api/v1/config sets decoder.osdWeak alone, and a body without the key keeps it")]
    public async Task PostConfig_Overlay()
    {
        var store = _factory.Services.GetRequiredService<IConfigStore>();
        await store.SaveAsync(new AppConfig() with { Decoder = new DecoderConfig { KMinScorePass2 = 11, OsdRescue = false, OsdWeak = false } });
        var client = _factory.CreateClient();

        var r1 = await client.PostAsync("/api/v1/config", Json("""{"decoder":{"osdWeak":true}}"""));
        r1.StatusCode.Should().Be(HttpStatusCode.OK);
        store.Current.Decoder!.OsdWeak.Should().BeTrue();
        store.Current.Decoder.OsdRescue.Should().BeFalse();
        store.Current.Decoder.KMinScorePass2.Should().Be(11);

        var r2 = await client.PostAsync("/api/v1/config", Json("""{"decoder":{"kMinScorePass2":12}}"""));
        r2.StatusCode.Should().Be(HttpStatusCode.OK);
        store.Current.Decoder!.OsdWeak.Should().BeTrue("an overlay without the key keeps it");

        // default ON: an overlay that does not mention the key must keep an explicit false, not reset it to the default.
        var r3 = await client.PostAsync("/api/v1/config", Json("""{"decoder":{"osdWeak":false}}"""));
        r3.StatusCode.Should().Be(HttpStatusCode.OK);
        var r4 = await client.PostAsync("/api/v1/config", Json("""{"decoder":{"kMinScorePass2":13}}"""));
        r4.StatusCode.Should().Be(HttpStatusCode.OK);
        store.Current.Decoder!.OsdWeak.Should().BeFalse("an explicit false stays off");
    }
}
