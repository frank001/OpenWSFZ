using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using OpenWSFZ.Abstractions;
using Xunit;

namespace OpenWSFZ.Web.Tests;

/// <summary>Settable clock for the register behind the save endpoint.</summary>
internal sealed class EndpointClock(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;
    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>Live Kestrel with a real register on a fake clock, a spy ADIF writer and a stub QSO controller.</summary>
public sealed class QsoRepeatFixture : IAsyncLifetime
{
    internal readonly TestConfigStore         ConfigStore = new();
    internal readonly SpyAdifLogWriter        AdifSpy     = new();
    internal readonly TestKeyingQsoController Qso         = new();
    internal readonly EndpointClock           Clock       = new(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));
    internal RecentQsoRegister                Register    { get; private set; } = null!;

    private Microsoft.AspNetCore.Builder.WebApplication? _app;
    public HttpClient Client { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        Register = new RecentQsoRegister(mhz => mhz > 14 && mhz < 14.4 ? "20m" : mhz > 7 && mhz < 7.3 ? "40m" : null, Clock);
        _app = WebApp.Create(
            port: 0, configStore: ConfigStore, adifLogWriter: AdifSpy,
            configureServices: s => s.AddSingleton(Register).AddSingleton<IQsoController>(Qso));
        await _app.StartAsync();
        var addr = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        Client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{new Uri(addr).Port}") };
    }

    public async Task DisposeAsync()
    {
        Client.Dispose();
        if (_app is not null) { await _app.StopAsync(); await _app.DisposeAsync(); }
    }
}

/// <summary>
/// The save guard (T5, T5c) and the Resend last endpoint (issues #313 and #314, FR-124 and FR-125).
/// NFR-021: Q-prefix calls only.
/// </summary>
[Trait("Category", "Integration")]
public sealed class QsoRepeatEndpointTests : IClassFixture<QsoRepeatFixture>
{
    private readonly QsoRepeatFixture _f;
    public QsoRepeatEndpointTests(QsoRepeatFixture fixture) => _f = fixture;

    private async Task<(HttpStatusCode Status, JsonElement Body)> SaveAsync(string call, double mhz, bool confirm = false)
    {
        var body = JsonSerializer.Serialize(new
        {
            callsign = call, grid = "JO22", rstSent = "+00", rstRcvd = "+05",
            startUtc = "2026-11-30T12:00:00Z", endUtc = "2026-11-30T12:00:45Z", freqMHz = mhz,
            operatorCallsign = "Q1OFZ", name = (string?)null, txPower = (string?)null, comment = (string?)null,
            propMode = (string?)null, exchSent = (string?)null, exchRcvd = (string?)null,
            retainTxPower = false, retainComment = false, retainPropMode = false, confirmDuplicate = confirm,
        });
        var r = await _f.Client.PostAsync("/api/v1/tx/log-qso", new StringContent(body, Encoding.UTF8, "application/json"));
        var text = await r.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) || text[0] != '{' ? "{}" : text);
        return (r.StatusCode, doc.RootElement.Clone());
    }

    [Fact(DisplayName = "FR-124: T5 a second save of the same QSO within 10 minutes is a 409 duplicate with loggedAtUtc and writes nothing; confirmDuplicate saves it; another band and 11 minutes later are 200")]
    public async Task LogQso_DuplicateGuard()
    {
        _f.Clock.Now = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        var before = _f.AdifSpy.Records.Count;

        (await SaveAsync("QAB1", 14.074)).Status.Should().Be(HttpStatusCode.OK);
        _f.Clock.Now = _f.Clock.Now.AddMinutes(3);

        var (dup, body) = await SaveAsync("QAB1", 14.074);
        dup.Should().Be(HttpStatusCode.Conflict);
        body.GetProperty("reason").GetString().Should().Be("duplicate");
        body.GetProperty("loggedAtUtc").GetString().Should().StartWith("2026-11-30T12:00:00");
        _f.AdifSpy.Records.Count.Should().Be(before + 1, "nothing was written on the refusal");

        (await SaveAsync("QAB1", 14.074, confirm: true)).Status.Should().Be(HttpStatusCode.OK);
        _f.AdifSpy.Records.Count.Should().Be(before + 2);

        (await SaveAsync("QAB1", 7.074)).Status.Should().Be(HttpStatusCode.OK, "another band");

        _f.Clock.Now = new DateTimeOffset(2026, 11, 30, 12, 14, 0, TimeSpan.Zero);   // 11 minutes after the confirmed save at 12:03
        (await SaveAsync("QAB1", 14.074)).Status.Should().Be(HttpStatusCode.OK, "outside the 10 minute window");
    }

    [Fact(DisplayName = "FR-124: T5c a prefix-form call is not the same station as another with the same prefix; a trailing /P is the same station")]
    public async Task LogQso_PrefixForms()
    {
        _f.Clock.Now = new DateTimeOffset(2026, 11, 30, 13, 0, 0, TimeSpan.Zero);

        (await SaveAsync("DL/QAB1", 14.074)).Status.Should().Be(HttpStatusCode.OK);
        (await SaveAsync("DL/QXY2", 14.074)).Status.Should().Be(HttpStatusCode.OK, "a different station with the same prefix");
        (await SaveAsync("DL/QAB1/P", 14.074)).Status.Should().Be(HttpStatusCode.Conflict, "a trailing /P is the same station");
    }

    [Fact(DisplayName = "FR-125: POST /api/v1/tx/resend-last answers 200 with the armed message and slot, and 409 with the reason of the controller otherwise")]
    public async Task ResendLast_Mapping()
    {
        _f.Qso.ResendResult = new QsoResendResult(true, null, "QAB1 Q1OFZ RR73", new DateTimeOffset(2026, 11, 30, 12, 0, 45, TimeSpan.Zero));
        var ok = await _f.Client.PostAsync("/api/v1/tx/resend-last", content: null);
        ok.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var doc = JsonDocument.Parse(await ok.Content.ReadAsStringAsync()))
        {
            doc.RootElement.GetProperty("message").GetString().Should().Be("QAB1 Q1OFZ RR73");
            doc.RootElement.GetProperty("armedForUtc").GetString().Should().StartWith("2026-11-30T12:00:45");
        }

        foreach (var reason in new[] { "tx-disabled", "transmitting", "nothing-to-resend" })
        {
            _f.Qso.ResendResult = new QsoResendResult(false, reason);
            var r = await _f.Client.PostAsync("/api/v1/tx/resend-last", content: null);
            r.StatusCode.Should().Be(HttpStatusCode.Conflict, reason);
            using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
            d.RootElement.GetProperty("reason").GetString().Should().Be(reason);
        }
    }
}
