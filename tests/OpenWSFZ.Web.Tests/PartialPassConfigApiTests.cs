using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Xunit;

namespace OpenWSFZ.Web.Tests;

/// <summary>decodes-before-slot-end (FR-131): <c>POST /api/v1/config</c> with the partial pass's settings: overlay and clamp.</summary>
[Trait("Category", "Integration")]
public sealed class PartialPassConfigApiTests : IClassFixture<WebTestFactory>
{
    private readonly WebTestFactory _factory;

    public PartialPassConfigApiTests(WebTestFactory factory) => _factory = factory;

    private async Task<(bool Enabled, double AtSeconds)> PostAsync(string json)
    {
        var client = _factory.CreateClient();
        var response = await client.PostAsync("/api/v1/config", new StringContent(json, Encoding.UTF8, "application/json"));
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        using var doc = JsonDocument.Parse(await client.GetStringAsync("/api/v1/config"));
        var decoder = doc.RootElement.GetProperty("decoder");
        return (decoder.GetProperty("partialPassEnabled").GetBoolean(), decoder.GetProperty("partialPassAtSeconds").GetDouble());
    }

    [Fact(DisplayName = "FR-131: a POST is an overlay (a body without the keys leaves them), and an out-of-range cut is stored clamped")]
    public async Task Post_OverlaysAndClamps()
    {
        (await PostAsync("""{"decoder":{"partialPassEnabled":false,"partialPassAtSeconds":12.5}}""")).Should().Be((false, 12.5));
        (await PostAsync("""{"decoder":{"kMinScorePass2":11}}""")).Should().Be((false, 12.5), "absent keys stay as stored");
        (await PostAsync("""{"decoder":{"partialPassAtSeconds":20}}""")).Should().Be((false, 14.5));
        (await PostAsync("""{"decoder":{"partialPassEnabled":true,"partialPassAtSeconds":1}}""")).Should().Be((true, 12.0));
    }
}
