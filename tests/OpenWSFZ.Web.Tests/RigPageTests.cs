using System.Net;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace OpenWSFZ.Web.Tests;

/// <summary>
/// FR-117 (issue #252): the pages as served. The main page shows the rig's power and mode read-only
/// next to the dial and has no control for them; Settings carries the launch fields, the cap and the
/// interlock. There is no control window and no new button (step 2).
/// </summary>
[Trait("Category", "Integration")]
public sealed class RigPageTests : IClassFixture<WebTestFactory>
{
    private readonly HttpClient _client;

    public RigPageTests(WebTestFactory factory)
        => _client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://127.0.0.1") });

    private async Task<string> GetAsync(string path)
    {
        var response = await _client.GetAsync(path);
        response.StatusCode.Should().Be(HttpStatusCode.OK, path);
        return await response.Content.ReadAsStringAsync();
    }

    [Fact(DisplayName = "FR-117: the main page has a hidden, read-only rig readout beside the dial, a rig hint in the log dialog, and no rig button or input")]
    public async Task MainPage_RigReadout_IsReadOnly()
    {
        var html = await GetAsync("/index.html");

        html.Should().MatchRegex("""<span[^>]*id="rig-readout"[^>]*hidden""", "hidden until a value is known");
        html.Should().Contain("id=\"dlg-rig-power-hint\"");
        html.IndexOf("id=\"rig-readout\"", StringComparison.Ordinal)
            .Should().BeGreaterThan(html.IndexOf("id=\"dial-freq\"", StringComparison.Ordinal),
                "the readout sits after the dial");
        Regex.IsMatch(html, """<(button|input|select)[^>]*id="[^"]*rig-(power|mode|readout)""", RegexOptions.IgnoreCase)
            .Should().BeFalse("there is no control for rig power or mode (no new button, step 2)");
    }

    [Fact(DisplayName = "FR-117: Settings has the launch fields, the power cap and the interlock, in the Radio Hardware (CAT) block")]
    public async Task SettingsPage_HasLaunchCapAndInterlock()
    {
        var html = await GetAsync("/settings.html");

        foreach (var id in new[]
                 {
                     "cat-launch-enabled", "cat-launch-path", "cat-launch-model", "cat-launch-rigport",
                     "cat-launch-baud", "cat-launch-extra", "cat-launch-state", "cat-max-power",
                     "tx-interlock-enabled", "tx-interlock-mode",
                 })
            html.Should().Contain($"id=\"{id}\"");
    }

    [Fact(DisplayName = "FR-122: the main page has a Radio link beside Settings and its own modal dialog, and the Radio page has role=tab Transmit and Receiver tabs")]
    public async Task RadioWindow_LinkDialogAndTabs()
    {
        var index = await GetAsync("/index.html");
        index.Should().MatchRegex("""<a[^>]*id="radio-link"[^>]*href="/radio.html"|<a[^>]*href="/radio.html"[^>]*id="radio-link""");
        index.IndexOf("id=\"radio-link\"", StringComparison.Ordinal)
            .Should().BeLessThan(index.IndexOf("href=\"/settings.html\"", StringComparison.Ordinal), "the Radio link sits beside Settings");
        index.Should().Contain("<dialog id=\"radio-dialog\"");
        index.Should().Contain("id=\"radio-dialog-close\"");

        var radio = await GetAsync("/radio.html");
        radio.Should().MatchRegex("""<button[^>]*role="tab"[^>]*id="radio-tab-btn-transmit""");
        radio.Should().MatchRegex("""<button[^>]*role="tab"[^>]*id="radio-tab-btn-receiver""");
        radio.Should().Contain("id=\"radio-banner\"");
        radio.Should().Contain("src=\"js/radio.js\"");
    }
}
