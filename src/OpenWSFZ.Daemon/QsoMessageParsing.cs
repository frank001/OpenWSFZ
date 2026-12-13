using OpenWSFZ.Abstractions;
using System;
using System.Linq;

namespace OpenWSFZ.Daemon;

/// <summary>
/// Shared dest-token normalisation for F-001 R5's L2 (bracket-strip) fix.
///
/// <para>
/// The native FT8 encoder wraps a hashed (nonstandard) callsign it could not resolve to a
/// real string in angle brackets, e.g. <c>&lt;PD2FZ&gt;</c> (<c>message.c:604-611</c>,
/// <c>add_brackets()</c> — read for method only, no line copied). Comparing that bracketed
/// token against our plain-string own callsign with a literal <see cref="string.Equals(string)"/>
/// always fails, so a correctly resolved own-call reference was silently never recognised as
/// "addressed to us" (L2, GH #60 / <c>qa/rr-study/2026-08-27-1531-*.md</c> Sec.0).
/// </para>
///
/// <para>
/// This type is Shape (B) from the F-001 R5 L1+L2 developer slice
/// (<c>dev-tasks/2026-08-27-1645-f001-r5-l1l2-developer-slice.md</c> Sec.2): normalisation
/// happens locally at each comparison site (<c>QsoAnswererService</c>
/// <c>HandleWaitReportAsync</c>/<c>HandleWaitRr73Async</c>, <c>QsoCallerService</c>
/// <c>HandleWaitRr73Async</c>), not inside <c>TryParseMessage</c> — so log lines that print
/// the raw <c>dest</c> token stay byte-identical to before this change. A single shared
/// helper makes "every comparison site moved together" mechanically checkable rather than
/// relying on review to catch a missed call site.
/// </para>
/// </summary>
internal static class QsoMessageParsing
{
    /// <summary>
    /// Strips one leading <c>&lt;</c> and one matching trailing <c>&gt;</c> from
    /// <paramref name="token"/> (e.g. <c>&lt;PD2FZ&gt;</c> → <c>PD2FZ</c>). A token with no
    /// surrounding brackets — the common case, a plain callsign — is returned unchanged.
    /// </summary>
    internal static string StripBrackets(string token)
    {
        if (token.Length >= 2 && token[0] == '<' && token[^1] == '>')
            return token[1..^1];

        return token;
    }

    /// <summary>
    /// True if <paramref name="callsign"/> is the native encoder's failure-to-resolve marker
    /// (all-dot, e.g. <c>...</c> — what <c>&lt;...&gt;</c> becomes after
    /// <see cref="StripBrackets"/>) or empty. Per the F-001 R5 Sec.2 constraint: this is NOT a
    /// callsign and must never compare equal to anything, including another all-dot marker or
    /// an empty string — the one place a mistake here is silent and severe (it turns "we could
    /// not resolve who this is" into "this is addressed to us").
    /// </summary>
    internal static bool IsUnresolvedHashMarker(string callsign)
        => string.IsNullOrEmpty(callsign) || callsign.All(static c => c == '.');

    /// <summary>
    /// True if <paramref name="dest"/> — a raw message token, optionally bracket-wrapped —
    /// refers to <paramref name="ours"/> (our own configured callsign), ordinal
    /// case-insensitive, after stripping brackets and rejecting the unresolved-hash marker
    /// (F-001 R5 L2, Sec.2's guard applied first).
    /// </summary>
    internal static bool DestMatchesOwnCallsign(string dest, string ours)
    {
        var stripped = StripBrackets(dest);
        if (IsUnresolvedHashMarker(stripped))
            return false;

        return stripped.Equals(ours, StringComparison.OrdinalIgnoreCase);
    }

    // ── Hound mode (FR-155 to FR-157, #225 phase 3) ──────────────────────────

    /// <summary>The token that marks a DXpedition (type 0.1) message.</summary>
    private const string DxpeditionRr73Token = "RR73;";

    /// <summary>The two halves of a DXpedition message: <c>A RR73; B &lt;FOX&gt; -12</c>.</summary>
    /// <param name="Rr73To">The station whose QSO the first half completes.</param>
    /// <param name="ReportTo">The station the second half reports to.</param>
    /// <param name="FoxField">The Fox's hash field as shown: <c>&lt;CALL&gt;</c> or <c>&lt;...&gt;</c>.</param>
    /// <param name="Report">The report to <paramref name="ReportTo"/>, e.g. <c>-12</c>.</param>
    internal readonly record struct DxpeditionHalves(string Rr73To, string ReportTo, string FoxField, string Report);

    /// <summary>Splits a DXpedition (type 0.1) message into its two halves; <c>false</c> for any other text.</summary>
    internal static bool TrySplitDxpedition(string message, out DxpeditionHalves halves)
    {
        var t = message.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (t.Length != 5 || !t[1].Equals(DxpeditionRr73Token, StringComparison.Ordinal)
            || t[3].Length < 3 || t[3][0] != '<' || t[3][^1] != '>')
        {
            halves = default;
            return false;
        }

        halves = new DxpeditionHalves(t[0], t[2], t[3], t[4]);
        return true;
    }

    /// <summary>
    /// True when a DXpedition message's third field can be the chosen Fox: <c>&lt;...&gt;</c> (unresolved) or the Fox's own call
    /// (design D1). When only the Fox's base call was known at the pick, a compound call with that base is the same station
    /// (design D7). Any other call is <c>false</c>.
    /// </summary>
    internal static bool FoxFieldMatches(string foxField, string foxCall)
    {
        if (foxField.Length < 3 || foxField[0] != '<' || foxField[^1] != '>')
            return false;

        var inner = StripBrackets(foxField);
        return IsUnresolvedHashMarker(inner) || IsSameFox(inner, foxCall);
    }

    /// <summary>True when <paramref name="token"/> (optionally bracket-wrapped) names the Fox <paramref name="foxCall"/>, by its full or base call.</summary>
    internal static bool IsFoxCall(string token, string foxCall)
    {
        var inner = StripBrackets(token);
        return !IsUnresolvedHashMarker(inner)
            && (IsSameFox(inner, foxCall) || inner.Equals(BaseCall(foxCall), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The call without prefix or suffix (<c>KH1/Q3FOX</c> gives <c>Q3FOX</c>).</summary>
    internal static string BaseCall(string call) => PskReporter.PskSenderExtractor.BaseCall(call);

    private static bool IsSameFox(string call, string foxCall)
        => call.Equals(foxCall, StringComparison.OrdinalIgnoreCase)
           || (!foxCall.Contains('/') && BaseCall(call).Equals(foxCall, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// OSD-ACT (FR-182): the batch as a QSO service may act on it, judged on the service's own state at the time it processes the batch: an ordered-statistics row
    /// stays only when it was marked by the decoder as the partner's, the service is still engaged with <paramref name="partner"/> (<c>null</c> when it is not), and the
    /// row is from that partner to us. So no ordered-statistics row can start a QSO, or reach one it does not belong to, whatever queued in between. Returns
    /// <paramref name="batch"/> itself when there is nothing to drop.
    /// </summary>
    internal static DecodeBatch OnlyPartnerOsdRows(DecodeBatch batch, string? partner, string ours)
    {
        if (!batch.Results.Any(r => r.OsdRescued)) return batch;
        bool Keep(DecodeResult r)
            => !r.OsdRescued
               || (r.OsdInQso && partner is not null
                   && QsoAnswererService.TryParseMessage(r.Message, out var dest, out var src, out _)
                   && src.Equals(partner, StringComparison.OrdinalIgnoreCase)
                   && DestMatchesOwnCallsign(dest, ours));
        return batch.Results.All(Keep) ? batch : batch with { Results = batch.Results.Where(Keep).ToList() };
    }
}
