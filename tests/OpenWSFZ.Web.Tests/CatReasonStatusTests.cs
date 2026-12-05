using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using OpenWSFZ.Abstractions;
using Xunit;

namespace OpenWSFZ.Web.Tests;

/// <summary>The CAT reason and PTT note travel to the pages (FR-135, FR-136; spec C2).</summary>
[Trait("Category", "Integration")]
public sealed class CatReasonStatusTests
{
    private sealed class ReasonCatState : ICatState
    {
        public double? DialFrequencyMHz => null;
        public CatConnectionStatus Status => CatConnectionStatus.Error;
        public string? Reason => "The radio does not answer.";
        public string? PttNote => "a note";
    }

    [Fact(DisplayName = "FR-136: GET /api/v1/status carries catReason and catPttNote")]
    public async Task Status_CarriesReason()
    {
        await using var app = WebApp.Create(port: 0, configStore: new TestConfigStore(), catState: new ReasonCatState());
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{new Uri(address).Port}") };

        using var doc = JsonDocument.Parse(await client.GetStringAsync("/api/v1/status"));

        doc.RootElement.GetProperty("catReason").GetString().Should().Be("The radio does not answer.");
        doc.RootElement.GetProperty("catPttNote").GetString().Should().Be("a note");
        await app.StopAsync();
    }

    [Fact(DisplayName = "FR-136: the cat_status payload has reason and pttNote")]
    public void CatStatusPayload_Fields()
    {
        var json = JsonSerializer.Serialize(
            new WsCatStatusMessage("cat_status", new CatStatusPayload("Error", null, Reason: "why", PttNote: "note")),
            AppJsonContext.Default.WsCatStatusMessage);

        using var doc = JsonDocument.Parse(json);
        var payload = doc.RootElement.GetProperty("payload");
        payload.GetProperty("reason").GetString().Should().Be("why");
        payload.GetProperty("pttNote").GetString().Should().Be("note");
    }
}
