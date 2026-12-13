using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;

namespace OpenWSFZ.Daemon;

/// <summary>
/// FR-159 (#354): every daemon starts disarmed. A stored <c>tx.autoAnswer == true</c> is saved back as
/// <c>false</c> once, before any QSO service can see a decode batch, so a daemon that stopped or crashed
/// mid-QSO never starts again answering the first CQ it hears with nobody at the station.
/// </summary>
/// <remarks>
/// One place for all QSO roles (answerer, caller, router). Called from <c>Program.cs</c> only, after the
/// store has loaded and before the web host starts; a running daemon is untouched, so the TX button,
/// click-to-answer, call CQ and <c>POST /api/v1/config</c> behave as before.
/// </remarks>
public static class StartDisarm
{
    /// <summary>
    /// Saves <c>tx.autoAnswer = false</c> when the store holds <c>true</c>. Never throws: if the save fails
    /// the in-memory value is still forced to <c>false</c> for this run (a warning is logged), so a failed
    /// write can never leave the daemon armed. Nothing is written, and nothing logged, when the flag is already false.
    /// </summary>
    /// <returns><c>true</c> when the flag was found armed and has been cleared.</returns>
    public static async Task<bool> ApplyAsync(IConfigStore store, ILogger logger, CancellationToken ct = default)
    {
        var current = store.Current;
        if (current.Tx is not { AutoAnswer: true } tx)
            return false;

        var disarmed = current with { Tx = tx with { AutoAnswer = false } };
        try
        {
            await store.SaveAsync(disarmed, ct).ConfigureAwait(false);
            logger.LogInformation(
                "Start-up: tx.autoAnswer was stored as true; saved as false (every daemon starts disarmed).");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex,
                "Start-up: could not save tx.autoAnswer=false; it is false in memory for this run.");
            // The store did not take the value: make this run disarmed anyway.
            store.ForceCurrentInMemory(disarmed);
        }
        return true;
    }
}
