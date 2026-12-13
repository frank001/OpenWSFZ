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

/// <summary>Scriptable <see cref="IRigController"/> for the endpoint tests.</summary>
internal sealed class StubRigController : IRigController
{
    public RigSetResult PowerResult { get; set; } = new(RigSetOutcome.Ok, null, 30, 30.0, 0.3);
    public RigSetResult ModeResult  { get; set; } = new(RigSetOutcome.Ok, ReadBackMode: "USB");
    public double? LastWatts { get; private set; }
    public string? LastMode  { get; private set; }

    public Task<RigSetResult> SetPowerWattsAsync(double watts, CancellationToken ct = default)
    {
        LastWatts = watts;
        return Task.FromResult(PowerResult);
    }

    public Task<RigSetResult> SetModeAsync(string mode, CancellationToken ct = default)
    {
        LastMode = mode;
        return Task.FromResult(ModeResult);
    }

    public RigSetResult LevelResult { get; set; } = new(RigSetOutcome.Ok, ReadBackLevel: 10);
    public RigSetResult FuncResult  { get; set; } = new(RigSetOutcome.Ok, ReadBackFunc: true);
    public (string Name, double Value)? LastLevel { get; private set; }
    public (string Name, bool On)?      LastFunc  { get; private set; }

    public Task<RigSetResult> SetLevelAsync(string name, double value, CancellationToken ct = default)
    {
        LastLevel = (name, value);
        return Task.FromResult(LevelResult);
    }

    public Task<RigSetResult> SetFuncAsync(string name, bool on, CancellationToken ct = default)
    {
        LastFunc = (name, on);
        return Task.FromResult(FuncResult);
    }
}

/// <summary>Fixed <see cref="IRigControlsView"/> that counts its calls (each one renews the lease).</summary>
internal sealed class StubRigControlsView : IRigControlsView
{
    public int Calls;
    public RigControlsSnapshot Snapshot { get; set; } = new() { Connected = true, CanReport = false };
    public RigControlsSnapshot GetControls() { Interlocked.Increment(ref Calls); return Snapshot; }
}

/// <summary>Fixed <see cref="IRigState"/>.</summary>
internal sealed class StubRigState : IRigState
{
    public RigReading? Reading { get; set; }
    public bool CanReport { get; set; } = true;
    public RigCapabilities? Capabilities => null;
    public long? AgeMs => Reading is null ? null : (long)(DateTimeOffset.UtcNow - Reading.AtUtc).TotalMilliseconds;
}

/// <summary>Live Kestrel with stub rig services, a spy ADIF writer and a stub PTT controller.</summary>
public sealed class RigApiFixture : IAsyncLifetime
{
    internal readonly TestConfigStore      ConfigStore = new();
    internal readonly StubRigController    Controller  = new();
    internal readonly StubRigState         RigState    = new();
    internal readonly StubRigControlsView  Controls    = new();
    internal readonly SpyAdifLogWriter     AdifSpy     = new();
    internal readonly TestPttController    Ptt         = new();
    internal readonly TestKeyingQsoController Qso      = new();

    private Microsoft.AspNetCore.Builder.WebApplication? _app;
    public HttpClient Client { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        _app = WebApp.Create(
            port:              0,
            configStore:       ConfigStore,
            adifLogWriter:     AdifSpy,
            configureServices: services => services
                .AddSingleton<IRigController>(Controller)
                .AddSingleton<IRigState>(RigState)
                .AddSingleton<IRigControlsView>(Controls)
                .AddSingleton<IQsoController>(Qso)
                .AddSingleton<IPttController>(Ptt));
        await _app.StartAsync();
        var addr = _app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.First();
        Client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{new Uri(addr).Port}") };
    }

    public async Task DisposeAsync()
    {
        Client.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}

/// <summary>
/// The rig HTTP surface (issue #252): the set endpoints, the status members, the PTT-test refusal
/// and the ADIF <c>TX_PWR</c> fallback. The validation and the cap are tested where they live
/// (<c>RigControlTests</c>); here the mapping to HTTP is the subject.
/// </summary>
[Trait("Category", "Integration")]
public sealed class RigEndpointTests : IClassFixture<RigApiFixture>
{
    private readonly RigApiFixture _f;
    public RigEndpointTests(RigApiFixture fixture) => _f = fixture;

    private static StringContent Json(string s) => new(s, Encoding.UTF8, "application/json");

    private async Task<(HttpStatusCode Status, JsonElement Body)> PostAsync(string url, string json)
    {
        var r = await _f.Client.PostAsync(url, Json(json));
        var text = await r.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) || text[0] != '{' ? "{}" : text);
        return (r.StatusCode, doc.RootElement.Clone());
    }

    [Fact(DisplayName = "FR-114: T8: POST /api/v1/rig/power answers 200 with the request and the read-back")]
    public async Task Power_Ok()
    {
        _f.Controller.PowerResult = new(RigSetOutcome.Ok, null, 30, 29.9, 0.299);

        var (status, body) = await PostAsync("/api/v1/rig/power", """{"watts":30}""");

        status.Should().Be(HttpStatusCode.OK);
        body.GetProperty("requestedWatts").GetDouble().Should().Be(30);
        body.GetProperty("readBackWatts").GetDouble().Should().Be(29.9);
        body.GetProperty("readBackFraction").GetDouble().Should().Be(0.299);
        _f.Controller.LastWatts.Should().Be(30);
    }

    [Theory(DisplayName = "FR-114: T8: the controller's outcome maps to 409, 422 and 502 with its reason")]
    [InlineData(RigSetOutcome.Conflict, "power-not-settable", 409)]
    [InlineData(RigSetOutcome.Unprocessable, "over-cap", 422)]
    [InlineData(RigSetOutcome.Failed, "rig-error", 502)]
    public async Task Power_ErrorsMapToStatus(RigSetOutcome outcome, string reason, int expected)
    {
        _f.Controller.PowerResult = new(outcome, reason, 60);

        var (status, body) = await PostAsync("/api/v1/rig/power", """{"watts":60}""");

        ((int)status).Should().Be(expected);
        body.GetProperty("reason").GetString().Should().Be(reason);
    }

    [Theory(DisplayName = "FR-114: T8: a malformed body answers 400")]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"watts":"lots"}""")]
    public async Task Power_Malformed_400(string json)
    {
        var (status, _) = await PostAsync("/api/v1/rig/power", json);
        status.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact(DisplayName = "FR-114: T15: POST /api/v1/rig/mode while keyed answers 409 with the reason 'transmitting'")]
    public async Task Mode_WhileKeyed_409Transmitting()
    {
        _f.Controller.ModeResult = new(RigSetOutcome.Conflict, "transmitting");

        var (status, body) = await PostAsync("/api/v1/rig/mode", """{"mode":"USB"}""");

        status.Should().Be(HttpStatusCode.Conflict);
        body.GetProperty("reason").GetString().Should().Be("transmitting");
    }

    [Fact(DisplayName = "FR-114: T9: POST /api/v1/rig/mode answers 200 with the read-back and 422 for an unknown token")]
    public async Task Mode_OkAnd422()
    {
        _f.Controller.ModeResult = new(RigSetOutcome.Ok, ReadBackMode: "USB");
        var (ok, body) = await PostAsync("/api/v1/rig/mode", """{"mode":"usb"}""");
        ok.Should().Be(HttpStatusCode.OK);
        body.GetProperty("readBackMode").GetString().Should().Be("USB");

        _f.Controller.ModeResult = new(RigSetOutcome.Unprocessable, "not-in-mode-list");
        var (bad, _) = await PostAsync("/api/v1/rig/mode", """{"mode":"BOGUS"}""");
        bad.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact(DisplayName = "FR-113: GET /api/v1/status carries the rig fields, and they are null when the link cannot report")]
    public async Task Status_CarriesRigFields()
    {
        _f.RigState.CanReport = true;
        _f.RigState.Reading = new RigReading(0.5, 49.6, "PKTUSB", DateTimeOffset.UtcNow);

        using var withRig = JsonDocument.Parse(await _f.Client.GetStringAsync("/api/v1/status"));
        withRig.RootElement.GetProperty("rigRfPowerWatts").GetDouble().Should().Be(49.6);
        withRig.RootElement.GetProperty("rigRfPowerFraction").GetDouble().Should().Be(0.5);
        withRig.RootElement.GetProperty("rigMode").GetString().Should().Be("PKTUSB");
        withRig.RootElement.GetProperty("rigStateAgeMs").GetInt64().Should().BeGreaterThanOrEqualTo(0);

        _f.RigState.CanReport = false;
        using var without = JsonDocument.Parse(await _f.Client.GetStringAsync("/api/v1/status"));
        without.RootElement.GetProperty("rigRfPowerWatts").ValueKind.Should().Be(JsonValueKind.Null);
        without.RootElement.GetProperty("rigMode").ValueKind.Should().Be(JsonValueKind.Null);
        without.RootElement.GetProperty("rigStateAgeMs").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact(DisplayName = "FR-116: T17: POST /api/v1/ptt/test is refused with the interlock reason when key-down is refused")]
    public async Task PttTest_InterlockRefusal_409WithReason()
    {
        await _f.ConfigStore.SaveAsync(new AppConfig { Ptt = new PttConfig { Method = "CatCommand" } });
        _f.Ptt.ThrowOnKeyDown = new PttRefusedException("mode-mismatch");

        var r = await _f.Client.PostAsync("/api/v1/ptt/test", content: null);

        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        doc.RootElement.GetProperty("result").GetString().Should().Be("refused");
        doc.RootElement.GetProperty("message").GetString().Should().Be("mode-mismatch");
        _f.Ptt.ThrowOnKeyDown = null;
    }

    // ── ADIF TX_PWR (D2 = b), T16 ────────────────────────────────────────────

    private static string LogBody(string? txPower) => JsonSerializer.Serialize(new
    {
        callsign = "Q1TST", grid = "JO22", rstSent = "+00", rstRcvd = "+05",
        startUtc = "2026-06-27T14:29:15Z", endUtc = "2026-06-27T14:30:00Z", freqMHz = 14.074,
        operatorCallsign = "Q1OFZ", name = (string?)null, txPower, comment = (string?)null,
        propMode = (string?)null, exchSent = (string?)null, exchRcvd = (string?)null,
        retainTxPower = false, retainComment = false, retainPropMode = false,
    });

    private async Task<string?> LoggedTxPowerAsync(string? typed)
    {
        var before = _f.AdifSpy.Records.Count;
        var r = await _f.Client.PostAsync("/api/v1/tx/log-qso", Json(LogBody(typed)));
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        return _f.AdifSpy.Records[before].TxPower;
    }

    [Fact(DisplayName = "FR-118: T16: a typed power wins over the rig; blank with a fresh 49.6 W reading logs 50; blank with a stale or absent reading stays empty")]
    public async Task LogQso_TxPower_FourCases()
    {
        _f.RigState.CanReport = true;
        _f.RigState.Reading = new RigReading(0.496, 49.6, "PKTUSB", DateTimeOffset.UtcNow);
        (await LoggedTxPowerAsync("25")).Should().Be("25");
        (await LoggedTxPowerAsync(null)).Should().Be("50");
        (await LoggedTxPowerAsync("  ")).Should().Be("50");

        _f.RigState.Reading = new RigReading(0.496, 49.6, "PKTUSB", DateTimeOffset.UtcNow - TimeSpan.FromSeconds(6));
        (await LoggedTxPowerAsync(null)).Should().BeNull("a state 6 s old is not used");

        _f.RigState.CanReport = false;   // SerialCat: the record is exactly today's
        _f.RigState.Reading = null;
        (await LoggedTxPowerAsync(null)).Should().BeNull();
    }
}

/// <summary>The ADIF fallback as a pure function (T16): no wire, no server.</summary>
[Trait("Category", "Unit")]
public sealed class TxPowerFallbackTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    [Theory(DisplayName = "FR-118: T16: TxPowerFallback rounds to whole watts, honours the 5 s age limit and lets a typed value win")]
    [InlineData("25", 50.0, 0, "25", false)]
    [InlineData(null, 49.6, 1, "50", true)]
    [InlineData("", 49.4, 5, "49", true)]
    [InlineData(null, 49.6, 6, null, false)]
    public void Resolve_Cases(string? typed, double watts, int ageSeconds, string? expected, bool fromRig)
    {
        var reading = new RigReading(watts / 100, watts, "PKTUSB", Now - TimeSpan.FromSeconds(ageSeconds));

        var (value, rig) = TxPowerFallback.Resolve(typed, reading, Now);

        value.Should().Be(expected);
        rig.Should().Be(fromRig);
    }

    [Fact(DisplayName = "FR-118: T16: no reading or unknown watts leaves the field as typed")]
    public void Resolve_NoReading_Unchanged()
    {
        TxPowerFallback.Resolve(null, null, Now).Should().Be((null, false));
        TxPowerFallback.Resolve(null, new RigReading(0.5, null, "USB", Now), Now).Should().Be((null, false));
    }
}

/// <summary>The configuration POST is an overlay: it must not reset the rig-control blocks (T19).</summary>
[Trait("Category", "Unit")]
public sealed class RigConfigOverlayTests
{
    [Fact(DisplayName = "FR-111: T19: a config post without the rig blocks leaves them unchanged")]
    public void Overlay_WithoutRigBlocks_KeepsThem()
    {
        var current = new AppConfig() with
        {
            Cat = new CatConfig
            {
                Enabled = true, MaxRfPowerWatts = 40,
                RigctldLaunch = new RigctldLaunchConfig { Enabled = true, ModelNumber = 5, ExtraArguments = new[] { "-v" } },
            },
            Tx = new TxConfig { RigInterlock = new RigInterlockConfig(true, "PKTUSB", 7) },
        };

        var body = System.Text.Json.Nodes.JsonNode.Parse("""{"cat":{"pollIntervalSeconds":2},"tx":{"grid":"JO22"}}""")!
            .AsObject();
        var merged = ConfigOverlay.Apply(current, body);

        merged.Cat!.PollIntervalSeconds.Should().Be(2);
        merged.Cat.MaxRfPowerWatts.Should().Be(40);
        merged.Cat.RigctldLaunch.Enabled.Should().BeTrue();
        merged.Cat.RigctldLaunch.ModelNumber.Should().Be(5);
        merged.Cat.RigctldLaunch.ExtraArguments.Should().Equal("-v");
        merged.Tx!.RigInterlock.Should().Be(new RigInterlockConfig(true, "PKTUSB", 7));
    }
}

/// <summary>The Radio window's HTTP surface (issue #252 step 2, FR-121).</summary>
[Trait("Category", "Integration")]
public sealed class RigWindowEndpointTests : IClassFixture<RigApiFixture>
{
    private readonly RigApiFixture _f;
    public RigWindowEndpointTests(RigApiFixture fixture) => _f = fixture;

    private async Task<(HttpStatusCode Status, JsonElement Body)> PostAsync(string url, string json)
    {
        var r = await _f.Client.PostAsync(url, new StringContent(json, Encoding.UTF8, "application/json"));
        var text = await r.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) || text[0] != '{' ? "{}" : text);
        return (r.StatusCode, doc.RootElement.Clone());
    }

    [Fact(DisplayName = "FR-121: GET /api/v1/rig/controls serves the last readings (one view call = one lease renewal) with the documented members")]
    public async Task Controls_ServesSnapshot()
    {
        _f.Controls.Snapshot = new RigControlsSnapshot
        {
            Connected = true, CanReport = true, Keyed = false, StateAgeMs = 120, CapWatts = 50,
            Power = new RigPowerView(30, 0.3, 5, 100), Mode = "PKTUSB", Modes = new[] { "USB", "PKTUSB" },
            Meters = new RigMetersView(null, null, null, null, -12),
            Receiver = new RigReceiverView(10, new[] { 10, 20 }, 0, new[] { 12 }, true, false,
                0.5, new RigRangeView(0, 1), 1.0, new RigRangeView(0, 1)),
        };
        var before = _f.Controls.Calls;

        using var doc = JsonDocument.Parse(await _f.Client.GetStringAsync("/api/v1/rig/controls"));
        var root = doc.RootElement;

        _f.Controls.Calls.Should().Be(before + 1);
        root.GetProperty("canReport").GetBoolean().Should().BeTrue();
        root.GetProperty("capWatts").GetDouble().Should().Be(50);
        root.GetProperty("power").GetProperty("maxWatts").GetDouble().Should().Be(100);
        root.GetProperty("meters").GetProperty("strengthDb").GetDouble().Should().Be(-12);
        root.GetProperty("receiver").GetProperty("preampOptions").GetArrayLength().Should().Be(2);
        root.GetProperty("receiver").GetProperty("afRange").GetProperty("max").GetDouble().Should().Be(1);
        root.GetProperty("modes").GetArrayLength().Should().Be(2);
    }

    [Fact(DisplayName = "FR-121: a link that cannot report answers canReport false and no other member except connected")]
    public async Task Controls_CannotReport_NothingElse()
    {
        _f.Controls.Snapshot = new RigControlsSnapshot { Connected = true, CanReport = false };

        using var doc = JsonDocument.Parse(await _f.Client.GetStringAsync("/api/v1/rig/controls"));

        doc.RootElement.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo("connected", "canReport");
        doc.RootElement.GetProperty("canReport").GetBoolean().Should().BeFalse();
    }

    [Fact(DisplayName = "FR-121: POST /api/v1/rig/level answers 200 with the read-back, 422 not-allowed for a name off the allow-list, 400 for a malformed body")]
    public async Task Level_Mapping()
    {
        _f.Controller.LevelResult = new(RigSetOutcome.Ok, ReadBackLevel: 10);
        var (ok, body) = await PostAsync("/api/v1/rig/level", """{"name":"PREAMP","value":10}""");
        ok.Should().Be(HttpStatusCode.OK);
        body.GetProperty("name").GetString().Should().Be("PREAMP");
        body.GetProperty("readBack").GetDouble().Should().Be(10);

        _f.Controller.LevelResult = new(RigSetOutcome.Unprocessable, "not-allowed");
        var (denied, err) = await PostAsync("/api/v1/rig/level", """{"name":"MICGAIN","value":0.5}""");
        denied.Should().Be(HttpStatusCode.UnprocessableEntity);
        err.GetProperty("reason").GetString().Should().Be("not-allowed");

        _f.Controller.LevelResult = new(RigSetOutcome.Unprocessable, "not-a-step");
        (await PostAsync("/api/v1/rig/level", """{"name":"PREAMP","value":15}""")).Status
            .Should().Be(HttpStatusCode.UnprocessableEntity);

        (await PostAsync("/api/v1/rig/level", "{}")).Status.Should().Be(HttpStatusCode.BadRequest);
        (await PostAsync("/api/v1/rig/level", "nope")).Status.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact(DisplayName = "FR-121: POST /api/v1/rig/func answers 200 with the read-back; a non-boolean on is 400")]
    public async Task Func_Mapping()
    {
        _f.Controller.FuncResult = new(RigSetOutcome.Ok, ReadBackFunc: true);
        var (ok, body) = await PostAsync("/api/v1/rig/func", """{"name":"NB","on":true}""");
        ok.Should().Be(HttpStatusCode.OK);
        body.GetProperty("readBack").GetBoolean().Should().BeTrue();

        (await PostAsync("/api/v1/rig/func", """{"name":"NB","on":"yes"}""")).Status.Should().Be(HttpStatusCode.BadRequest);
        (await PostAsync("/api/v1/rig/func", """{"name":"NB"}""")).Status.Should().Be(HttpStatusCode.BadRequest);
    }
}
