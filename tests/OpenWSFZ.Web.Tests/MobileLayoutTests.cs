using System.Net;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace OpenWSFZ.Web.Tests;

/// <summary>
/// The phone layout as served (issue #309, FR-127 to FR-129). The layout and the touch behaviour are
/// checked by QA's Playwright run and by the pure-logic <c>node --test</c> suites; these tests fix what
/// can be fixed statically: the two queries, that no new rule can touch the desktop, and that zoom
/// stays allowed.
/// </summary>
[Trait("Category", "Integration")]
public sealed class MobileLayoutTests : IClassFixture<WebTestFactory>
{
    private const string Portrait  = "(max-width: 600px)";
    private const string Landscape = "(max-height: 500px) and (orientation: landscape) and (pointer: coarse)";
    private const string Marker    = "Issue #309: a phone layout and touch controls";

    private readonly HttpClient _client;

    public MobileLayoutTests(WebTestFactory factory)
        => _client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://127.0.0.1") });

    private async Task<string> GetAsync(string path)
    {
        var r = await _client.GetAsync(path);
        r.StatusCode.Should().Be(HttpStatusCode.OK, path);
        return await r.Content.ReadAsStringAsync();
    }

    /// <summary>The css after the marker, with comments removed.</summary>
    private async Task<string> PhoneCssAsync()
    {
        var css = await GetAsync("/css/app.css");
        var i = css.IndexOf(Marker, StringComparison.Ordinal);
        i.Should().BeGreaterThan(0, "the phone layout section exists");
        var start = css.LastIndexOf("/*", i, StringComparison.Ordinal);   // the comment that carries the marker
        return Regex.Replace(css[start..], @"/\*.*?\*/", "", RegexOptions.Singleline);
    }

    [Fact(DisplayName = "FR-127: the phone layout uses exactly the two queries: portrait by width, landscape by height AND a coarse pointer (a short desktop window stays desktop)")]
    public async Task Css_UsesTheTwoQueries()
    {
        var css = await PhoneCssAsync();

        css.Should().Contain($"@media {Portrait}");
        css.Should().Contain($"@media {Portrait}, {Landscape}");
        css.Should().Contain($"@media {Landscape}");
        Regex.Matches(css, @"@media[^{]*\{").Select(m => m.Value).Should().OnlyContain(
            q => q.Contains("max-width: 600px") || q.Contains("pointer: coarse"),
            "no other query: every new rule is portrait or coarse-pointer landscape");
    }

    [Fact(DisplayName = "FR-127: the desktop does not change: no new rule sits outside a phone query, except the touch sheet that only a touch pointer creates")]
    public async Task Css_NoNewRuleOutsideAPhoneQuery()
    {
        var css = await PhoneCssAsync();

        var depth = 0;
        var selectorStart = 0;
        var outside = new List<string>();
        for (var i = 0; i < css.Length; i++)
        {
            if (css[i] == '{')
            {
                if (depth == 0)
                {
                    var selector = css[selectorStart..i].Trim();
                    if (selector.Length > 0 && !selector.StartsWith("@media", StringComparison.Ordinal)) outside.Add(selector);
                }
                depth++;
            }
            else if (css[i] == '}')
            {
                depth--;
                if (depth == 0) selectorStart = i + 1;
            }
        }

        outside.Should().OnlyContain(s => s.StartsWith(".touch-sheet", StringComparison.Ordinal),
            "only the sheet, whose elements exist only for a touch pointer, is styled outside the queries");
    }

    [Fact(DisplayName = "FR-127: the new colours are custom properties beside the existing ones and the phone rules use no literal colour")]
    public async Task Css_NewColoursAreTokens()
    {
        var css = await GetAsync("/css/app.css");
        foreach (var token in new[] { "--color-sheet-bg", "--color-sheet-backdrop", "--color-sticky-bar-bg", "--color-bar-toggle-bg", "--color-abort-bg", "--color-abort-text" })
            css.Should().Contain($"{token}:");

        var phone = await PhoneCssAsync();
        Regex.IsMatch(phone, @"#[0-9a-fA-F]{3,8}\b|rgba?\(").Should().BeFalse("a new rule uses var(--color-...) only");
    }

    [Fact(DisplayName = "FR-127: every page keeps zoom allowed (no user-scalable=no)")]
    public async Task Pages_AllowZoom()
    {
        foreach (var page in new[] { "/index.html", "/settings.html", "/radio.html", "/logs.html", "/login.html" })
        {
            var html = await GetAsync(page);
            html.Should().Contain("name=\"viewport\"", page);
            html.Should().NotContainEquivalentOf("user-scalable", page);
            html.Should().NotContainEquivalentOf("maximum-scale", page);
        }
    }

    [Fact(DisplayName = "FR-127: Settings and Radio in the header keep their visible text and gain a label for screen readers")]
    public async Task Index_NavLinks_KeepTextAndLabel()
    {
        var html = await GetAsync("/index.html");

        html.Should().Contain("<span class=\"nav-label\"> Settings</span>");
        html.Should().Contain("<span class=\"nav-label\"> Radio</span>");
        html.Should().Contain("href=\"/settings.html\"");
    }

    [Fact(DisplayName = "FR-128: on a phone Settings, Radio, the log-QSO dialog and the filter popup are full screen, the tab rows scroll sideways and the Settings save bar sticks to the bottom")]
    public async Task Css_WindowsAreFullScreenOnAPhone()
    {
        var css = await PhoneCssAsync();

        css.Should().MatchRegex(@"#settings-dialog,\s*#radio-dialog,\s*#qso-log-dialog\s*\{[^}]*width:\s*100vw");
        css.Should().MatchRegex(@"#settings-dialog,\s*#radio-dialog,\s*#qso-log-dialog\s*\{[^}]*height:\s*100dvh");
        css.Should().MatchRegex(@"\.decode-filter-popup\s*\{[^}]*position:\s*fixed;[^}]*inset:\s*0");
        css.Should().MatchRegex(@"\.settings-tabs\s*\{[^}]*flex-wrap:\s*nowrap;[^}]*overflow-x:\s*auto");
        css.Should().MatchRegex(@"\.form-footer\s*\{[^}]*position:\s*sticky;[^}]*bottom:\s*0");
        css.Should().MatchRegex(@"#radio-main input\[type=""range""\]::-webkit-slider-thumb\s*\{[^}]*width:\s*44px");
        css.Should().Contain("#settings-dialog-close, #radio-dialog-close { min-width: 44px; min-height: 44px; }");
    }

    [Fact(DisplayName = "FR-129: the logs lines wrap on a phone and the login page carries its own phone query with a 16 px gutter")]
    public async Task LogsAndLogin_FitAPhone()
    {
        var css = await PhoneCssAsync();
        css.Should().MatchRegex(@"\.logs-full-page[^{]*\{[^}]*white-space:\s*pre-wrap");

        var login = await GetAsync("/login.html");
        login.Should().Contain($"@media {Portrait}, {Landscape}");
        login.Should().Contain("body { padding: 16px; }");
    }
}
