using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace OpenWSFZ.Web.Tests;

/// <summary>
/// The main page as served (issues #313 and #314): the Resend last button, the "n new" badge of the
/// decode list hold and the duplicate question of the log dialog. The behaviour itself is the pure logic
/// of <c>decodeHold.js</c> and <c>qsoControls.js</c>, tested with <c>node --test</c>.
/// </summary>
[Trait("Category", "Integration")]
public sealed class QsoRepeatPageTests : IClassFixture<WebTestFactory>
{
    private readonly HttpClient _client;

    public QsoRepeatPageTests(WebTestFactory factory)
        => _client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://127.0.0.1") });

    private async Task<string> IndexAsync()
    {
        var r = await _client.GetAsync("/index.html");
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        return await r.Content.ReadAsStringAsync();
    }

    [Fact(DisplayName = "FR-125: the QSO block has a Resend last button, disabled until the page enables it, and no Retry button")]
    public async Task Page_HasResendButton_NoRetryButton()
    {
        var html = await IndexAsync();

        html.Should().MatchRegex("""<button[^>]*id="tx-resend-btn"[^>]*disabled""");
        html.Should().NotContain("id=\"tx-retry-btn\"");
        html.Should().NotMatchRegex("""<div id="tx-msg-[123]"[^>]*(onclick|role="button")""");   // the TX 1-3 rows stay non-clickable
    }

    [Fact(DisplayName = "FR-126: the decode list has a hidden hold badge")]
    public async Task Page_HasDecodeHoldBadge()
    {
        var html = await IndexAsync();

        html.Should().MatchRegex("""<div[^>]*id="decode-hold-badge"[^>]*hidden""");
        html.IndexOf("id=\"decode-hold-badge\"", StringComparison.Ordinal)
            .Should().BeLessThan(html.IndexOf("id=\"decodes-table\"", StringComparison.Ordinal), "the badge sits at the top of the list");
    }

    [Fact(DisplayName = "FR-124: the log dialog has a hidden duplicate question with Save anyway and Cancel")]
    public async Task Page_HasDuplicateQuestion()
    {
        var html = await IndexAsync();

        html.Should().MatchRegex("""<div[^>]*id="dlg-duplicate"[^>]*hidden""");
        html.Should().Contain("id=\"dlg-dup-save\"").And.Contain("Save anyway");
        html.Should().Contain("id=\"dlg-dup-cancel\"");
    }
}
