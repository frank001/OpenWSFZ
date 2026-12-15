using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using OpenWSFZ.Abstractions;
using Xunit;

namespace OpenWSFZ.Web.Tests;

/// <summary>
/// NOISE-HUM (FR-187, FR-188): a settings save keeps an explicit <c>decodeLog.noiseLog</c> false (the POST is an overlay at every depth, so the page's own payload,
/// which has no <c>noiseLog</c> key, cannot undo it), and the history endpoint serves the daemon's rows, oldest first, as numbers.
/// </summary>
[Trait("Category", "Integration")]
public sealed class NoiseHumApiTests : IClassFixture<WebTestFactory>
{
    private readonly WebTestFactory _factory;

    public NoiseHumApiTests(WebTestFactory factory) => _factory = factory;

    [Fact(DisplayName = "FR-188: the settings page's decodeLog payload, which has no noiseLog key, keeps an explicit false")]
    public async Task SettingsPayload_KeepsNoiseLogFalse()
    {
        var store = _factory.Services.GetRequiredService<IConfigStore>();
        await store.SaveAsync(new AppConfig() with { DecodeLog = new DecodeLogConfig(enabled: true, noiseLog: false) });
        var client = _factory.CreateClient();

        var response = await client.PostAsync("/api/v1/config", new StringContent(
            """{"decodeLog":{"enabled":true,"path":"ALL.TXT","dialFrequencyMHz":7.074}}""", Encoding.UTF8, "application/json"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        store.Current.DecodeLog!.DialFrequencyMHz.Should().Be(7.074);
        store.Current.DecodeLog.NoiseLog.Should().BeFalse();
    }

    [Fact(DisplayName = "FR-187: GET /api/v1/noise/history serves the rows in order, numbers and flags only, with the larger hum")]
    public async Task History_ServesRows()
    {
        var history = (FakeHistory)_factory.Services.GetRequiredService<INoiseHistory>();
        history.Rows =
        [
            new NoiseLevelRow("261215_201500", 7.074, -46.3, 12.4, 41.0, 9.8, 18.2, false, false, null),
            new NoiseLevelRow("261215_201515", null, -999.0, -90.0, -90.0, 0.0, 0.0, true, true, 5.5),
        ];

        var response = await _factory.CreateClient().GetAsync("/api/v1/noise/history");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var rows = doc.RootElement.EnumerateArray().ToList();
        rows.Should().HaveCount(2);
        rows[0].GetProperty("utc").GetString().Should().Be("261215_201500");
        rows[0].GetProperty("levelDbfs").GetDouble().Should().Be(-46.3);
        rows[0].GetProperty("humDb").GetDouble().Should().Be(18.2, "the screen shows the larger of the two");
        rows[0].GetProperty("baseline").ValueKind.Should().Be(JsonValueKind.Null);
        rows[1].GetProperty("tx").GetBoolean().Should().BeTrue();
        rows[1].GetProperty("alert").GetBoolean().Should().BeTrue();
        rows[1].GetProperty("baseline").GetDouble().Should().Be(5.5);
        rows[1].GetProperty("dialMhz").ValueKind.Should().Be(JsonValueKind.Null);
    }

    /// <summary>The factory's <see cref="INoiseHistory"/>: a list the test sets.</summary>
    internal sealed class FakeHistory : INoiseHistory
    {
        public IReadOnlyList<NoiseLevelRow> Rows { get; set; } = [];
        public IReadOnlyList<NoiseLevelRow> Snapshot() => Rows;
    }
}
