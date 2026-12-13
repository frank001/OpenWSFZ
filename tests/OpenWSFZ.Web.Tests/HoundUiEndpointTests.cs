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

/// <summary>A Hound switch that records what it is asked (houndPick included) and answers with a scripted result.</summary>
internal sealed class FakeHoundUiMode(TrackingMockQsoController qso) : IHoundModeController
{
    public bool IsHoundMode { get; set; }
    public bool IsClickStarted { get; set; }
    public HoundEngageResult Result { get; set; } = new(true);
    public List<(string Message, bool Confirmed, bool HoundPick)> Picks { get; } = [];
    public int EngageFoxCalls { get; private set; }

    public Task<bool> SetHoundModeAsync(bool enabled, CancellationToken ct = default)
    {
        IsHoundMode = enabled;
        if (!enabled) IsClickStarted = false;
        qso.Role = enabled ? QsoRole.Hound : QsoRole.Answerer;
        return Task.FromResult(true);
    }

    public Task<HoundEngageResult> EngageFoxAsync(string message, DateTimeOffset cycleStart, bool confirmed, CancellationToken ct = default)
    {
        EngageFoxCalls++;
        return PickAsync(message, cycleStart, confirmed, houndPick: false, ct);
    }

    public Task<HoundEngageResult> PickAsync(string message, DateTimeOffset cycleStart, bool confirmed, bool houndPick, CancellationToken ct = default)
    {
        Picks.Add((message, confirmed, houndPick));
        if (Result.Accepted && houndPick && !IsHoundMode)
        {
            IsHoundMode    = true;
            IsClickStarted = true;
            qso.Role       = QsoRole.Hound;
        }
        return Task.FromResult(Result);
    }
}

/// <summary>The web surface of the Hound mode UI (FR-161, FR-164): houndPick on engage-decode and houndClickStarted in the status. NFR-021: Q-prefix calls only.</summary>
public sealed class HoundUiEndpointTests : IAsyncLifetime
{
    private const string FoxRow = "Q9ABC RR73; Q9XYZ <Q3FOX> -12";

    private readonly TrackingMockQsoController _qso = new();
    private readonly TestConfigStore _config = new();
    private FakeHoundUiMode _hound = null!;
    private Microsoft.AspNetCore.Builder.WebApplication _app = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _hound = new FakeHoundUiMode(_qso);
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

    private Task<HttpResponseMessage> PickAsync(string message, bool houndPick = false, bool confirm = false)
    {
        var pick = houndPick ? ",\"houndPick\":true" : "";
        return _client.PostAsync("/api/v1/tx/engage-decode", Json(
            $$"""{"message":"{{message}}","frequencyHz":360,"cycleStartUtc":"2026-06-27T14:30:00Z","confirm":{{(confirm ? "true" : "false")}},"snr":-7{{pick}}}"""));
    }

    [Fact(DisplayName = "FR-161: houndPick with Hound mode off goes to the Hound, which starts the mode; the status says click-started")]
    public async Task HoundPick_ModeOff_GoesToTheHound()
    {
        var response = await PickAsync(FoxRow, houndPick: true);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        _hound.Picks.Should().Equal((FoxRow, false, true));
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("role").GetString().Should().Be("hound");
        body.GetProperty("houndClickStarted").GetBoolean().Should().BeTrue();
        _qso.LastEngageAtCall.Should().BeNull();
        _qso.AbortCallCount.Should().Be(0);
        (await _client.GetFromJsonAsync<JsonElement>("/api/v1/tx/status")).GetProperty("houndClickStarted").GetBoolean().Should().BeTrue();
    }

    [Fact(DisplayName = "FR-161: houndPick absent with Hound mode off means today's behaviour: the Hound is not asked")]
    public async Task NoHoundPick_ModeOff_IsTheOldPath()
    {
        var response = await PickAsync("Q1OFZ Q3FOX -12");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        _hound.Picks.Should().BeEmpty();
        _hound.EngageFoxCalls.Should().Be(0);
        _qso.LastEngageAtCall!.Value.Point.Should().Be(EngagePoint.SendReport);
        (await _client.GetFromJsonAsync<JsonElement>("/api/v1/tx/status")).GetProperty("houndClickStarted").GetBoolean().Should().BeFalse();
    }

    [Fact(DisplayName = "FR-161: scenario Refused click - 409 with the reason code, Hound mode stays off, and the refusal is not offered for confirmation")]
    public async Task HoundPick_Refused_IsReportedAndModeStaysOff()
    {
        _hound.Result = new HoundEngageResult(false, "offset-below-1000-hz");

        var response = await PickAsync(FoxRow, houndPick: true);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("houndRefusal").GetString().Should().Be("offset-below-1000-hz");
        body.TryGetProperty("requiresConfirmation", out _).Should().BeFalse();
        _hound.IsHoundMode.Should().BeFalse();
    }

    [Fact(DisplayName = "FR-161/FR-163: a click that needs confirmation is 409 requiresConfirmation; the confirmed retry carries confirm AND houndPick")]
    public async Task HoundPick_NeedsConfirmation_RetryCarriesBothFlags()
    {
        _hound.Result = new HoundEngageResult(false, "Q3FOX is already in your log on this band.", RequiresConfirmation: true);

        var first = await PickAsync(FoxRow, houndPick: true);

        first.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var body = await first.Content.ReadFromJsonAsync<JsonElement>();
        body.GetProperty("requiresConfirmation").GetBoolean().Should().BeTrue();
        body.GetProperty("reason").GetString().Should().Contain("already in your log");
        _hound.IsHoundMode.Should().BeFalse();

        _hound.Result = new HoundEngageResult(true);
        (await PickAsync(FoxRow, houndPick: true, confirm: true)).StatusCode.Should().Be(HttpStatusCode.OK);

        _hound.Picks.Last().Should().Be((FoxRow, true, true));
        _hound.IsClickStarted.Should().BeTrue();
    }

    [Fact(DisplayName = "FR-164: M2 - a fall-through result sends the request down the normal path as with Hound mode off")]
    public async Task FallThrough_GoesDownTheNormalPath()
    {
        _hound.IsHoundMode    = true;
        _hound.IsClickStarted = true;
        _hound.Result         = new HoundEngageResult(false, FallThrough: true);

        var response = await PickAsync("CQ Q9XYZ AB12");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        _hound.Picks.Should().Equal(("CQ Q9XYZ AB12", false, false));
        _qso.LastAnswerCqCallsign.Should().Be("Q9XYZ", "the configured role answers the CQ as it would with Hound mode off");
    }

    [Fact(DisplayName = "FR-164: M1 - the report-phase question is a 409 requiresConfirmation with its reason, and the pick is sent again with confirm")]
    public async Task M1_Question_IsAConfirmationRequest()
    {
        _hound.IsHoundMode = true;
        _hound.Result = new HoundEngageResult(false, "Q3FOX has sent you its report and its RR73 may still come. Leave this QSO? It will not be in your log.",
            RequiresConfirmation: true);

        var response = await PickAsync("Q9ABC RR73; Q9XYZ <Q4OTH> -12", houndPick: true);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reason").GetString().Should().Contain("may still come");
    }

    [Fact(DisplayName = "FR-161: the status reports houndClickStarted, false in a Hound mode ticked by hand")]
    public async Task Status_ReportsTheMark()
    {
        _hound.IsHoundMode = true;   // by hand

        var status = await _client.GetFromJsonAsync<JsonElement>("/api/v1/tx/status");

        status.GetProperty("role").GetString().Should().Be("answerer");
        status.GetProperty("houndClickStarted").GetBoolean().Should().BeFalse();
    }
}
