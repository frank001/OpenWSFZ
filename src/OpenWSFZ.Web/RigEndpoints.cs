using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;

namespace OpenWSFZ.Web;

/// <summary>Body of <c>POST /api/v1/rig/power</c>.</summary>
public sealed record RigPowerRequest(double? Watts);

/// <summary>Body of <c>POST /api/v1/rig/mode</c>.</summary>
public sealed record RigModeRequest(string? Mode);

/// <summary>200 body of <c>POST /api/v1/rig/power</c>.</summary>
public sealed record RigPowerResponse(double RequestedWatts, double? ReadBackWatts, double? ReadBackFraction);

/// <summary>200 body of <c>POST /api/v1/rig/mode</c>.</summary>
public sealed record RigModeResponse(string? ReadBackMode);

/// <summary>Body of <c>POST /api/v1/rig/level</c> (step 2).</summary>
public sealed record RigLevelRequest(string? Name, double? Value);

/// <summary>Body of <c>POST /api/v1/rig/func</c> (step 2); <c>on</c> must be a JSON boolean.</summary>
public sealed record RigFuncRequest(string? Name, bool? On);

/// <summary>200 body of <c>POST /api/v1/rig/level</c>.</summary>
public sealed record RigLevelResponse(string Name, double ReadBack);

/// <summary>200 body of <c>POST /api/v1/rig/func</c>.</summary>
public sealed record RigFuncResponse(string Name, bool ReadBack);

/// <summary>Error body of the rig endpoints: a machine-readable reason (and no command was sent for 4xx).</summary>
public sealed record RigErrorResponse(string Reason);

/// <summary>
/// The rig set endpoints (issue #252, FR-114): <c>POST /api/v1/rig/power</c> and
/// <c>POST /api/v1/rig/mode</c>. The validation, the cap and the read-back live in
/// <see cref="IRigController"/> (<c>CatPollingService</c>); this class only maps its result to HTTP.
/// </summary>
internal static class RigEndpoints
{
    internal static void Map(WebApplication app, IRigController? controller, IRigControlsView? controls = null)
    {
        // Step 2 (FR-121): served from the last readings, no CAT command; it only renews the lease.
        app.MapGet("/api/v1/rig/controls", () =>
            Results.Json(controls?.GetControls() ?? new RigControlsSnapshot { Connected = false, CanReport = false },
                AppJsonContext.Default.RigControlsSnapshot));

        app.MapPost("/api/v1/rig/level", async (HttpRequest request, CancellationToken ct) =>
        {
            RigLevelRequest? body;
            try
            {
                body = await request.ReadFromJsonAsync(AppJsonContext.Default.RigLevelRequest, ct);
            }
            catch (JsonException)
            {
                return Results.BadRequest("Malformed JSON.");
            }
            if (string.IsNullOrWhiteSpace(body?.Name) || body.Value is not { } value)
                return Results.BadRequest("Body must be {\"name\": \"<NAME>\", \"value\": <number>}.");
            if (controller is null)
                return Error(StatusCodes.Status409Conflict, "not-connected");

            var r = await controller.SetLevelAsync(body.Name!, value, ct).ConfigureAwait(false);
            return r.Outcome == RigSetOutcome.Ok
                ? Results.Json(new RigLevelResponse(body.Name!, r.ReadBackLevel ?? double.NaN),
                    AppJsonContext.Default.RigLevelResponse)
                : Map(r);
        });

        app.MapPost("/api/v1/rig/func", async (HttpRequest request, CancellationToken ct) =>
        {
            RigFuncRequest? body;
            try
            {
                body = await request.ReadFromJsonAsync(AppJsonContext.Default.RigFuncRequest, ct);
            }
            catch (JsonException)
            {
                return Results.BadRequest("Malformed JSON.");
            }
            if (string.IsNullOrWhiteSpace(body?.Name) || body.On is not { } on)
                return Results.BadRequest("Body must be {\"name\": \"<NAME>\", \"on\": <true|false>}.");
            if (controller is null)
                return Error(StatusCodes.Status409Conflict, "not-connected");

            var r = await controller.SetFuncAsync(body.Name!, on, ct).ConfigureAwait(false);
            return r.Outcome == RigSetOutcome.Ok
                ? Results.Json(new RigFuncResponse(body.Name!, r.ReadBackFunc ?? false),
                    AppJsonContext.Default.RigFuncResponse)
                : Map(r);
        });

        app.MapPost("/api/v1/rig/power", async (HttpRequest request, CancellationToken ct) =>
        {
            RigPowerRequest? body;
            try
            {
                body = await request.ReadFromJsonAsync(AppJsonContext.Default.RigPowerRequest, ct);
            }
            catch (JsonException)
            {
                return Results.BadRequest("Malformed JSON.");
            }
            if (body?.Watts is not { } watts)
                return Results.BadRequest("Body must be {\"watts\": <number>}.");
            if (controller is null)
                return Error(StatusCodes.Status409Conflict, "not-connected");

            var r = await controller.SetPowerWattsAsync(watts, ct).ConfigureAwait(false);
            return r.Outcome == RigSetOutcome.Ok
                ? Results.Json(new RigPowerResponse(watts, r.ReadBackWatts, r.ReadBackFraction),
                    AppJsonContext.Default.RigPowerResponse)
                : Map(r);
        });

        app.MapPost("/api/v1/rig/mode", async (HttpRequest request, CancellationToken ct) =>
        {
            RigModeRequest? body;
            try
            {
                body = await request.ReadFromJsonAsync(AppJsonContext.Default.RigModeRequest, ct);
            }
            catch (JsonException)
            {
                return Results.BadRequest("Malformed JSON.");
            }
            if (string.IsNullOrWhiteSpace(body?.Mode))
                return Results.BadRequest("Body must be {\"mode\": \"<token>\"}.");
            if (controller is null)
                return Error(StatusCodes.Status409Conflict, "not-connected");

            var r = await controller.SetModeAsync(body.Mode!, ct).ConfigureAwait(false);
            return r.Outcome == RigSetOutcome.Ok
                ? Results.Json(new RigModeResponse(r.ReadBackMode), AppJsonContext.Default.RigModeResponse)
                : Map(r);
        });
    }

    private static IResult Map(RigSetResult r) => r.Outcome switch
    {
        RigSetOutcome.BadRequest    => Error(StatusCodes.Status400BadRequest, r.Reason ?? "bad-request"),
        RigSetOutcome.Conflict      => Error(StatusCodes.Status409Conflict, r.Reason ?? "conflict"),
        RigSetOutcome.Unprocessable => Error(StatusCodes.Status422UnprocessableEntity, r.Reason ?? "unprocessable"),
        _                           => Error(StatusCodes.Status502BadGateway, r.Reason ?? "rig-error"),
    };

    private static IResult Error(int status, string reason)
        => Results.Json(new RigErrorResponse(reason), AppJsonContext.Default.RigErrorResponse, statusCode: status);
}

/// <summary>
/// ADIF <c>TX_PWR</c> fallback (issue #252, decision D2 = b, FR-118), a pure function so it can be
/// tested without a wire: a typed value always wins; only an empty field takes the rig's read-back,
/// in whole watts, and only when that reading is no older than <see cref="MaxStateAge"/>.
/// </summary>
public static class TxPowerFallback
{
    /// <summary>Oldest rig reading the fallback accepts.</summary>
    public static readonly TimeSpan MaxStateAge = TimeSpan.FromSeconds(5);

    /// <summary>Resolves the <c>TX_PWR</c> text for the ADIF record.</summary>
    /// <param name="typed">The operator's text (may be null or blank).</param>
    /// <param name="reading">The rig reading, or null when the link cannot report.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The text to write and whether it came from the rig.</returns>
    public static (string? Value, bool FromRig) Resolve(string? typed, RigReading? reading, DateTimeOffset now)
    {
        if (!string.IsNullOrWhiteSpace(typed)) return (typed, false);

        if (reading?.PowerWatts is { } watts && now - reading.AtUtc <= MaxStateAge)
            return (Math.Round(watts, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture), true);

        return (typed, false);
    }
}
