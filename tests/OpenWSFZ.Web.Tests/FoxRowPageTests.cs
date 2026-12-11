using System.Net;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace OpenWSFZ.Web.Tests;

/// <summary>
/// FR-160 (Fox rows are always marked): the parts the server ships. The classification itself is the pure module
/// <c>decodeRowClasses.js</c> (<c>isFoxRowTokens</c>, mirroring <c>QsoMessageParsing.TrySplitDxpedition</c>), tested with
/// <c>node --test</c> (<c>houndUi.test.js</c>, names prefixed <c>FR-160:</c>); this class makes the traceability gate (G3) see the
/// requirement covered by a .NET check as well, and checks that the Fox row colour tokens exist in the token list and in all four
/// shipped palettes, so a palette can never miss the Fox row colour.
/// </summary>
[Trait("Category", "Integration")]
public sealed class FoxRowPageTests : IClassFixture<WebTestFactory>
{
    private static readonly string[] FoxTokens = ["--color-row-fox-bg", "--color-row-fox-hover-bg"];
    private static readonly string[] ShippedPalettes = ["Crimson red.json", "Navy blue.json", "Neon.json", "Pastel.json"];

    private readonly HttpClient _client;

    public FoxRowPageTests(WebTestFactory factory)
        => _client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://127.0.0.1") });

    [Fact(DisplayName = "FR-160: the Fox row colour tokens are in the token list and in all four shipped palettes")]
    public void FoxRowTokens_AreInTheTokenListAndEveryShippedPalette()
    {
        var web = Path.Combine(AppContext.BaseDirectory, "web");

        var list = JsonNode.Parse(File.ReadAllText(Path.Combine(web, "palette-tokens.json")))!["tokens"]!.AsArray()
            .Select(t => t!["token"]!.GetValue<string>()).ToList();
        list.Should().Contain(FoxTokens);

        foreach (var file in ShippedPalettes)
        {
            var tokens = JsonNode.Parse(File.ReadAllText(Path.Combine(web, "palettes", file)))!["tokens"]!.AsObject();
            foreach (var token in FoxTokens)
                tokens.ContainsKey(token).Should().BeTrue($"{file} must define {token}");
        }
    }

    [Fact(DisplayName = "FR-160: the page serves the Fox row classification and the stylesheet styles a Fox row")]
    public async Task Page_ServesFoxClassification_AndStylesheetHasTheFoxRow()
    {
        var module = await _client.GetAsync("/js/decodeRowClasses.js");
        module.StatusCode.Should().Be(HttpStatusCode.OK);
        (await module.Content.ReadAsStringAsync()).Should().Contain("isFoxRowTokens");

        var css = await _client.GetAsync("/css/app.css");
        css.StatusCode.Should().Be(HttpStatusCode.OK);
        var text = await css.Content.ReadAsStringAsync();
        text.Should().Contain(".decode-fox").And.Contain("var(--color-row-fox-bg)");
    }
}
