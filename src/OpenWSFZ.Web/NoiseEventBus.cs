using OpenWSFZ.Abstractions;

namespace OpenWSFZ.Web;

/// <summary>
/// Public façade that lets <c>OpenWSFZ.Daemon</c> publish the level and hum numbers of a measured window (NOISE-HUM, FR-187) to every connected WebSocket client
/// without depending on the internal <see cref="WebSocketHub"/>. Mirrors <see cref="DecodeFilterEventBus"/>, including the N6 app-scope guard.
/// </summary>
public sealed class NoiseEventBus
{
    private readonly Guid _appScope;

    /// <summary>Creates a bus bound to an app-instance scope (default: a scope no socket belongs to).</summary>
    public NoiseEventBus(Guid appScope = default) => _appScope = appScope;

    /// <summary>Broadcasts a <c>noise</c> event carrying <paramref name="row"/> to every client of this bus's scope.</summary>
    public void Publish(NoiseLevelRow row) => WebSocketHub.BroadcastNoise(_appScope, row);
}
