using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace OpenWSFZ.Web.Tests;

/// <summary>
/// The main page as served (FR-165, the callsign text filter): the box with its clear button in the waterfall bar and the
/// chip for a collapsed bar. The matching and storage logic is the pure module <c>callsignFilter.js</c>, tested with
/// <c>node --test</c> (<c>callsignFilter.test.js</c>, test names prefixed <c>FR-165:</c>). This class exists so the
/// traceability gate (G3) sees the requirement covered by a served-page check as well.
/// </summary>
[Trait("Category", "Integration")]
public sealed class CallsignFilterPageTests : IClassFixture<WebTestFactory>
{
    private readonly HttpClient _client;

    public CallsignFilterPageTests(WebTestFactory factory)
        => _client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://127.0.0.1") });

    private async Task<string> GetAsync(string path)
    {
        var r = await _client.GetAsync(path);
        r.StatusCode.Should().Be(HttpStatusCode.OK, path);
        return await r.Content.ReadAsStringAsync();
    }

    [Fact(DisplayName = "FR-165: the waterfall bar has the callsign box and a hidden clear button, after the time scale and before the hint")]
    public async Task Page_HasCallsignBox_InTheWaterfallBar()
    {
        var html = await GetAsync("/index.html");

        html.Should().MatchRegex("""<input[^>]*id="callsign-filter"[^>]*>""");
        html.Should().Contain("type=\"search\"");
        html.Should().MatchRegex("""<button[^>]*id="callsign-filter-clear"[^>]*hidden""");

        var scale = html.IndexOf("id=\"waterfall-scale\"", StringComparison.Ordinal);
        var box   = html.IndexOf("id=\"callsign-filter\"", StringComparison.Ordinal);
        var hint  = html.IndexOf("freq-readout-hint", StringComparison.Ordinal);
        scale.Should().BeGreaterThan(0);
        box.Should().BeGreaterThan(scale, "the box follows the Time scale select");
        hint.Should().BeGreaterThan(box, "the box sits before the click hint");
    }

    [Fact(DisplayName = "FR-165: a hidden filter chip sits above the decode table and the filter module is served")]
    public async Task Page_HasFilterChip_AndModuleIsServed()
    {
        var html = await GetAsync("/index.html");

        html.Should().MatchRegex("""<div[^>]*id="callsign-filter-chip"[^>]*hidden""");
        html.IndexOf("id=\"callsign-filter-chip\"", StringComparison.Ordinal)
            .Should().BeLessThan(html.IndexOf("id=\"decodes-table\"", StringComparison.Ordinal), "the chip sits above the list");

        (await GetAsync("/js/callsignFilter.js")).Should().Contain("callsignFilterMatches");
    }
}
