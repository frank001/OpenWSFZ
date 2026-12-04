using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using OpenWSFZ.Abstractions;
using Xunit;

namespace OpenWSFZ.Web.Tests;

/// <summary>
/// FR-130: what one page changes, every other page hears about. Each test runs its own Kestrel instance
/// with two WebSocket clients; the second one stands for the other screen.
/// </summary>
[Trait("Category", "Integration")]
public sealed class StateNoticeTests : IAsyncLifetime
{
    private static readonly TimeSpan FrameTimeout = TimeSpan.FromSeconds(10);

    private readonly TestConfigStore         _config = new();
    private readonly TestFrequencyStore      _frequencies = new();
    private readonly SpyAdifLogWriter        _adif = new();
    private readonly TestKeyingQsoController _qso = new();

    private WebApplication _app = null!;
    private HttpClient _http = null!;
    private ClientWebSocket _first = null!;
    private ClientWebSocket _other = null!;

    public async Task InitializeAsync()
    {
        await _config.SaveAsync(_config.Current with { AudioDeviceId = "test-device" });
        _app = WebApp.Create(
            port: 0, configStore: _config, frequencyStore: _frequencies, adifLogWriter: _adif,
            configureServices: s => s.AddSingleton<IQsoController>(_qso),
            appScope: Guid.NewGuid());
        await _app.StartAsync();
        var address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var port = new Uri(address).Port;
        _http  = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        _first = await ConnectAsync(port);
        _other = await ConnectAsync(port);
    }

    public async Task DisposeAsync()
    {
        _first.Dispose();
        _other.Dispose();
        _http.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
    }

    /// <summary>Connects and consumes the initial status frame, so the socket is registered.</summary>
    private static async Task<ClientWebSocket> ConnectAsync(int port)
    {
        var ws = new ClientWebSocket();
        await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/api/v1/ws"), CancellationToken.None);
        TypeOf(await ReadAsync(ws)).Should().Be("status");
        return ws;
    }

    private static async Task<string> ReadAsync(ClientWebSocket ws)
    {
        using var cts = new CancellationTokenSource(FrameTimeout);
        var buffer = new byte[4096];
        using var message = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), cts.Token);
            message.Write(buffer, 0, result.Count);
        } while (!result.EndOfMessage);
        return Encoding.UTF8.GetString(message.ToArray());
    }

    private static string TypeOf(string frame)
    {
        using var doc = JsonDocument.Parse(frame);
        return doc.RootElement.GetProperty("type").GetString()!;
    }

    /// <summary>The other page's frames up to and including the first of <paramref name="type"/>; heartbeats dropped.</summary>
    private async Task<List<string>> FramesUntilAsync(string type)
    {
        var frames = new List<string>();
        while (true)
        {
            var frame = await ReadAsync(_other);
            var got = TypeOf(frame);
            if (got == "heartbeat") continue;
            frames.Add(frame);
            if (got == type) return frames;
        }
    }

    private async Task PostAsync(string path, object? body = null)
    {
        var response = body is null ? await _http.PostAsync(path, null) : await _http.PostAsJsonAsync(path, body);
        response.StatusCode.Should().Be(HttpStatusCode.OK, path);
    }

    private static bool DecodingEnabledIn(string statusFrame)
    {
        using var doc = JsonDocument.Parse(statusFrame);
        return doc.RootElement.GetProperty("payload").GetProperty("decodingEnabled").GetBoolean();
    }

    [Fact(DisplayName = "FR-130: decoding stopped or started on one page reaches the other as a status and a notice")]
    public async Task DecodeStopAndStart_ReachTheOtherPage()
    {
        await PostAsync("/api/v1/decode/stop");
        var stopped = await FramesUntilAsync("stateChanged");
        stopped.Select(TypeOf).Should().Equal("status", "stateChanged");
        DecodingEnabledIn(stopped[0]).Should().BeFalse();

        await PostAsync("/api/v1/decode/start");
        var started = await FramesUntilAsync("stateChanged");
        DecodingEnabledIn(started[0]).Should().BeTrue();
    }

    [Fact(DisplayName = "FR-130: TX enable, disable and abort reach the other page")]
    public async Task TxEnableDisableAbort_ReachTheOtherPage()
    {
        await PostAsync("/api/v1/tx/enable");
        await FramesUntilAsync("stateChanged");
        (await _http.GetStringAsync("/api/v1/tx/status")).Should().Contain("\"autoAnswerEnabled\":true");

        await PostAsync("/api/v1/tx/disable");
        await FramesUntilAsync("stateChanged");

        // Abort tells the pages even when the configuration does not change.
        await PostAsync("/api/v1/tx/abort");
        (await FramesUntilAsync("stateChanged")).Should().NotBeEmpty();
    }

    [Fact(DisplayName = "FR-130: a TX action tells the pages even when it is refused or changes no configuration")]
    public async Task TxActionWithoutConfigChange_ReachesTheOtherPage()
    {
        var response = await _http.PostAsJsonAsync("/api/v1/tx/engage-decode", new { });
        response.IsSuccessStatusCode.Should().BeFalse();

        (await FramesUntilAsync("stateChanged")).Select(TypeOf).Should().Equal("stateChanged");
    }

    [Fact(DisplayName = "FR-130: a configuration save, the lists and the caller partner selection reach the other page")]
    public async Task ConfigListsAndPartnerSelect_ReachTheOtherPage()
    {
        await PostAsync("/api/v1/config", new { showCycleCountdown = !_config.Current.ShowCycleCountdown });
        await FramesUntilAsync("stateChanged");

        await PostAsync("/api/v1/frequencies", new[] { new { protocol = "FT8", frequencyMHz = 14.074, description = "20m" } });
        await FramesUntilAsync("stateChanged");

        await PostAsync("/api/v1/prop-modes", new[] { new { protocol = "FT8", value = "TR", description = "Tropo" } });
        await FramesUntilAsync("stateChanged");

        await PostAsync("/api/v1/tx/caller-partner-select", new { mode = "None" });
        await FramesUntilAsync("stateChanged");
    }

    [Fact(DisplayName = "FR-130: a save the daemon makes by itself reaches the pages")]
    public async Task DaemonsOwnSave_ReachesThePages()
    {
        await _config.SaveAsync(_config.Current with { AudioDeviceId = "another-device" });

        (await FramesUntilAsync("stateChanged")).Select(TypeOf).Should().Equal("status", "stateChanged");
    }

    [Fact(DisplayName = "FR-130: saving only the last polled dial frequency sends no notice")]
    public async Task BookkeepingOnlySave_SendsNothing()
    {
        await _config.SaveAsync(_config.Current with
        {
            Cat = (_config.Current.Cat ?? new CatConfig()) with { LastPolledFrequencyMHz = 14.074 },
        });
        // Notices go out in order, so a notice for the save above would arrive before this one.
        await PostAsync("/api/v1/frequencies", Array.Empty<object>());

        (await FramesUntilAsync("stateChanged")).Select(TypeOf)
            .Should().Equal(["stateChanged"], "a configuration notice would have brought a status frame first");
    }

    [Fact(DisplayName = "FR-130: no frame carries the saved passphrase")]
    public async Task Passphrase_IsInNoFrame()
    {
        const string secret = "q-synthetic-passphrase-7391";   // gitleaks:allow (made-up test value, not a credential)
        await PostAsync("/api/v1/config", new { remoteAccess = new { enabled = true, passphrase = secret } });
        _config.Current.RemoteAccess.Passphrase.Should().Be(secret, "the save must have taken it");

        var frames = await FramesUntilAsync("stateChanged");

        frames.Should().HaveCount(2).And.AllSatisfy(f => f.Should().NotContain(secret));
        frames[^1].Should().Be("{\"type\":\"stateChanged\"}", "the notice carries nothing");
    }

    [Fact(DisplayName = "FR-130: a QSO logged on one page names itself to the other so its log dialog can close")]
    public async Task LoggedQso_IsAnnounced()
    {
        const string start = "2026-12-04T12:00:00.0000000+00:00";
        await PostAsync("/api/v1/tx/log-qso", new
        {
            callsign = "Q1ABC", rstSent = "-05", rstRcvd = "-07", startUtc = start, endUtc = "2026-12-04T12:01:00Z",
            freqMHz = 14.074, operatorCallsign = "Q1OFZ",
            retainTxPower = false, retainComment = false, retainPropMode = false,
        });

        var frames = await FramesUntilAsync("qsoLogged");

        using var doc = JsonDocument.Parse(frames[^1]);
        doc.RootElement.GetProperty("callsign").GetString().Should().Be("Q1ABC");
        doc.RootElement.GetProperty("startUtc").GetString().Should().Be(start);
    }

    [Fact(DisplayName = "FR-130: an armed Resend last is announced and is in the TX status")]
    public async Task ArmedResend_IsAnnouncedAndReadable()
    {
        var slot = new DateTimeOffset(2026, 12, 4, 12, 0, 30, TimeSpan.Zero);
        _qso.ResendResult   = new QsoResendResult(true, null, "Q1ABC Q1OFZ R-05", slot);
        _qso.ResendArmedUtc = slot;

        await PostAsync("/api/v1/tx/resend-last");

        (await FramesUntilAsync("stateChanged")).Should().ContainSingle();
        (await _http.GetStringAsync("/api/v1/tx/status")).Should().Contain("\"resendArmedForUtc\":\"2026-12-04T12:00:30");
    }
}
