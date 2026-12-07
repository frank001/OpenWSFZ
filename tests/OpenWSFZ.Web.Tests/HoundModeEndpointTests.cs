using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using OpenWSFZ.Abstractions;
using Xunit;

namespace OpenWSFZ.Web.Tests;

/// <summary>A Hound switch that records the picks it is given and answers with a scripted result.</summary>
internal sealed class FakeHoundMode(TrackingMockQsoController qso) : IHoundModeController
{
    public bool IsHoundMode { get; set; }
    public HoundEngageResult Result { get; set; } = new(true);
    public List<(string Message, bool Confirmed)> Picks { get; } = [];

    public Task<bool> SetHoundModeAsync(bool enabled, CancellationToken ct = default)
    {
        IsHoundMode = enabled;
        qso.Role    = enabled ? QsoRole.Hound : QsoRole.Answerer;
        return Task.FromResult(true);
    }

    public Task<HoundEngageResult> EngageFoxAsync(string message, DateTimeOffset cycleStart, bool confirmed, CancellationToken ct = default)
    {
        Picks.Add((message, confirmed));
        return Task.FromResult(Result);
    }
}

/// <summary>The web surface of Hound mode (FR-154, FR-155). NFR-021: Q-prefix calls only.</summary>
public sealed class HoundModeEndpointTests : IAsyncLifetime
{
    private readonly TrackingMockQsoController _qso = new();
    private readonly TestConfigStore _config = new();
    private FakeHoundMode _hound = null!;
    private Microsoft.AspNetCore.Builder.WebApplication _app = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _hound = new FakeHoundMode(_qso);
        await _config.SaveAsync(new AppConfig { Tx = new TxConfig(callsign: "Q1OFZ") });
        _app = WebApp.Create(port: 0, configStore: _config, configureServices: services =>
        {
            services.AddSingleton<IQsoController>(_qso);
            services.AddSingleton<IHoundModeController>(_hound);
        });
        await _app.StartAsync();
        var address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        _client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{new Uri(address).Port}") };
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private Task<HttpResponseMessage> PickAsync(string message, bool confirm = false)
        => _client.PostAsync("/api/v1/tx/engage-decode", Json(
            $$"""{"message":"{{message}}","frequencyHz":360,"cycleStartUtc":"2026-06-27T14:30:00Z","confirm":{{(confirm ? "true" : "false")}},"snr":-7}"""));

    [Fact(DisplayName = "FR-154: POST /api/v1/tx/hound-mode switches Hound mode and reports role 'hound'")]
    public async Task Switch_OnAndOff()
    {
        var on = await _client.PostAsync("/api/v1/tx/hound-mode", Json("""{"enabled":true}"""));

        on.StatusCode.Should().Be(HttpStatusCode.OK);
        (await on.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("role").GetString().Should().Be("hound");
        (await _client.GetFromJsonAsync<JsonElement>("/api/v1/tx/status")).GetProperty("role").GetString().Should().Be("hound");

        await _client.PostAsync("/api/v1/tx/hound-mode", Json("""{"enabled":false}"""));
        _hound.IsHoundMode.Should().BeFalse();
    }

    [Theory(DisplayName = "FR-154: a hound-mode request without a boolean 'enabled' is a bad request")]
    [InlineData("{}")]
    [InlineData("not json")]
    public async Task Switch_BadBody(string body)
    {
        var response = await _client.PostAsync("/api/v1/tx/hound-mode", Json(body));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        _hound.IsHoundMode.Should().BeFalse();
    }

    [Fact(DisplayName = "FR-154: in Hound mode Call CQ and answer-cq are refused")]
    public async Task On_CallCqAndAnswerCqRefused()
    {
        _hound.IsHoundMode = true;

        (await _client.PostAsync("/api/v1/tx/call-cq", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await _client.PostAsync("/api/v1/tx/answer-cq", Json(
            """{"callsign":"Q3FOX","frequencyHz":900,"cqCycleStartUtc":"2026-06-27T14:30:00Z"}""")))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        _qso.LastAnswerCqCallsign.Should().BeNull();
        _config.Current.Tx!.AutoAnswer.Should().BeFalse();
    }

    [Fact(DisplayName = "FR-158: while an engagement runs, the TX status says armed although tx.autoAnswer is not saved; Disable TX does not change that")]
    public async Task SessionArmed_IsReported()
    {
        _hound.IsHoundMode = true;
        _qso.SessionArmed  = true;

        async Task<bool> Armed(HttpResponseMessage r)
            => (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("autoAnswerEnabled").GetBoolean();

        (await Armed(await _client.GetAsync("/api/v1/tx/status"))).Should().BeTrue();
        (await Armed(await PickAsync("CQ Q3FOX JO11"))).Should().BeTrue();
        (await Armed(await _client.PostAsync("/api/v1/tx/disable", null))).Should().BeTrue();
        _config.Current.Tx!.AutoAnswer.Should().BeFalse();

        _qso.SessionArmed = false;
        (await Armed(await _client.GetAsync("/api/v1/tx/status"))).Should().BeFalse();
    }

    [Fact(DisplayName = "FR-155: in Hound mode a picked decode goes to the Hound, never to the answerer's engage")]
    public async Task On_PickGoesToTheHound()
    {
        _hound.IsHoundMode = true;

        var response = await PickAsync("Q9ABC RR73; Q8XYZ <Q3FOX> -12");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        _hound.Picks.Should().Equal(("Q9ABC RR73; Q8XYZ <Q3FOX> -12", false));
        _qso.LastEngageAtCall.Should().BeNull();
        _qso.AbortCallCount.Should().Be(0);
    }

    [Fact(DisplayName = "FR-155: a refused pick is 409 with the reason code, and is not offered for confirmation")]
    public async Task Refused_CarriesTheReason()
    {
        _hound.IsHoundMode = true;
        _hound.Result      = new HoundEngageResult(false, "offset-below-1000-hz");

        var response = await PickAsync("CQ Q3FOX JO11");

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("houndRefusal").GetString().Should().Be("offset-below-1000-hz");
        body.TryGetProperty("requiresConfirmation", out _).Should().BeFalse();
    }

    [Fact(DisplayName = "FR-155: a questioned target asks for confirmation as elsewhere, and the confirmed retry says so")]
    public async Task Questioned_ThenConfirmed()
    {
        _hound.IsHoundMode = true;
        _hound.Result      = new HoundEngageResult(false, "looks implausible", RequiresConfirmation: true);

        var response = await PickAsync("CQ Q3FOX JO11");
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("requiresConfirmation").GetBoolean().Should().BeTrue();

        _hound.Result = new HoundEngageResult(true);
        (await PickAsync("CQ Q3FOX JO11", confirm: true)).StatusCode.Should().Be(HttpStatusCode.OK);
        _hound.Picks.Last().Confirmed.Should().BeTrue();
    }

    [Fact(DisplayName = "FR-154: with Hound mode off, a picked decode is handled exactly as before")]
    public async Task Off_PickIsHandledAsBefore()
    {
        var response = await PickAsync("Q1OFZ Q3FOX -12");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        _hound.Picks.Should().BeEmpty();
        _qso.LastEngageAtCall!.Value.Point.Should().Be(EngagePoint.SendReport);
    }
}
