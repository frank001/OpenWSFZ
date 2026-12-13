using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using OpenWSFZ.Abstractions;
using Xunit;

namespace OpenWSFZ.Web.Tests;

/// <summary>PATH-LOG (FR-183): a settings save keeps an explicit <c>decodeLog.pathLog</c> false. The POST is an overlay at every depth.</summary>
[Trait("Category", "Integration")]
public sealed class PathLogApiTests : IClassFixture<WebTestFactory>
{
    private readonly WebTestFactory _factory;

    public PathLogApiTests(WebTestFactory factory) => _factory = factory;

    [Fact(DisplayName = "FR-183: the settings page's decodeLog payload, which has no pathLog key, keeps an explicit false")]
    public async Task SettingsPayload_KeepsFalse()
    {
        var store = _factory.Services.GetRequiredService<IConfigStore>();
        await store.SaveAsync(new AppConfig() with { DecodeLog = new DecodeLogConfig(enabled: true, pathLog: false) });
        var client = _factory.CreateClient();

        var response = await client.PostAsync("/api/v1/config", new StringContent(
            """{"decodeLog":{"enabled":true,"path":"ALL.TXT","dialFrequencyMHz":7.074}}""", Encoding.UTF8, "application/json"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        store.Current.DecodeLog.DialFrequencyMHz.Should().Be(7.074);
        store.Current.DecodeLog.PathLog.Should().BeFalse();
    }
}
