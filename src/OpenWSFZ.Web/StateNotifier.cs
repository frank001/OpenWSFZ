using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;

namespace OpenWSFZ.Web;

/// <summary>
/// Tells every connected page that shared state changed (FR-130). Notices go out one after another, so a
/// page never receives an older <c>status</c> after a newer one.
/// </summary>
internal sealed class StateNotifier
{
    private readonly Guid _scope;
    private readonly Func<WsMessage> _buildStatus;
    private readonly ILogger _logger;
    private readonly object _gate = new();
    private Task _tail = Task.CompletedTask;
    private string _lastSaved;

    public StateNotifier(Guid scope, AppConfig current, Func<WsMessage> buildStatus, ILogger logger)
    {
        _scope       = scope;
        _buildStatus = buildStatus;
        _logger      = logger;
        _lastSaved   = SharedPart(current);
    }

    /// <summary>
    /// A configuration was saved: send a fresh <c>status</c> and the notice, unless only the daemon's own
    /// bookkeeping (the last polled dial frequency) differs. Never throws: it runs inside the save.
    /// </summary>
    public void ConfigSaved(AppConfig saved)
    {
        try
        {
            var now = SharedPart(saved);
            lock (_gate)
            {
                if (now == _lastSaved) return;
                _lastSaved = now;
                Enqueue(withStatus: true);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "State notice after a configuration save failed.");
        }
    }

    /// <summary>Something other than the configuration changed: send the notice.</summary>
    public void Changed()
    {
        lock (_gate) Enqueue(withStatus: false);
    }

    // Compared as JSON and never sent: the configuration holds the remote-access passphrase.
    private static string SharedPart(AppConfig config)
        => System.Text.Json.JsonSerializer.Serialize(
            config with { Cat = (config.Cat ?? new CatConfig()) with { LastPolledFrequencyMHz = null } },
            AppJsonContext.Default.AppConfig);

    private void Enqueue(bool withStatus)
        => _tail = _tail.ContinueWith(
            async _ =>
            {
                try
                {
                    if (!WebSocketHub.HasClients) return;
                    if (withStatus) await WebSocketHub.BroadcastStatus(_scope, _buildStatus()).ConfigureAwait(false);
                    await WebSocketHub.BroadcastStateChanged(_scope).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "State notice failed.");
                }
            },
            CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
}
