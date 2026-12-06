using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace OpenWSFZ.Web;

/// <summary>
/// The palette API (FR-144), under the same authentication as the rest of <c>/api</c>. Bodies are
/// read and written as JSON nodes, so no type needs to be added to the source-generated context.
/// </summary>
internal static class PaletteEndpoints
{
    private const int MaxBodyBytes = 64 * 1024;

    /// <summary>
    /// Maps the endpoints. <paramref name="inUseChanged"/> is called after any request that changed the
    /// palette in use or which one is in use (and after nothing else), so the pages can be told (A12.1).
    /// </summary>
    public static void Map(IEndpointRouteBuilder app, PaletteStore store, Action? inUseChanged = null)
    {
        // What the pages show can only change through a request that changes (name, CSS) of the one in use.
        IResult Changing(Func<IResult> act)
        {
            var before = store.InUse();
            var result = act();
            if (store.InUse() != before) inUseChanged?.Invoke();
            return result;
        }

        // A12.2: an ETag (a hash of the generated CSS) so a re-check costs a 304, and a hand edit shows.
        app.MapGet("/api/v1/palette/active.css", (HttpContext context) =>
        {
            var css  = store.ActiveCss();
            var etag = "\"" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(css)), 0, 8).ToLowerInvariant() + "\"";
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.ETag = etag;
            return context.Request.Headers.IfNoneMatch.Contains(etag)
                ? Results.StatusCode(StatusCodes.Status304NotModified)
                : Results.Text(css, "text/css");
        });

        app.MapGet("/api/v1/palettes", () =>
        {
            var listing = store.List();
            var tokens = new JsonArray();
            // (JsonNode?) everywhere something goes into a JsonArray: without it the generic Add<T> is
            // chosen, which needs reflection and breaks the AOT publish (IL2026, IL3050).
            foreach (var t in store.Tokens)
            {
                var item = new JsonObject
                {
                    ["token"] = t.Token, ["group"] = t.Group, ["label"] = t.Label, ["default"] = t.Default,
                };
                // A derived default (the idle TX text) tells the editor what to show, and that it is not stored.
                if (t.Derived is { } derived)
                    item["derived"] = new JsonObject { ["from"] = derived.From, ["alpha"] = derived.Alpha };
                tokens.Add((JsonNode?)item);
            }
            // `names` stays for the pages that only need the names; `palettes` says which are built in and changed (A13.4).
            var palettes = new JsonArray();
            foreach (var p in listing.Palettes)
                palettes.Add((JsonNode?)new JsonObject { ["name"] = p.Name, ["builtIn"] = p.BuiltIn, ["changed"] = p.Changed });
            return Json(new JsonObject
            {
                ["names"]    = Array(listing.Palettes.Select(p => p.Name)),
                ["palettes"] = palettes,
                ["invalid"]  = Array(listing.Invalid),
                ["active"]   = listing.Active,
                ["tokens"]   = tokens,
            });
        });

        app.MapGet("/api/v1/palettes/{name}", (string name) =>
        {
            if (store.Read(name) is not { } palette) return Results.NotFound();

            var entries = new JsonObject();
            foreach (var (token, value) in palette.Entries) entries[token] = value;
            return Json(new JsonObject { ["name"] = palette.Name, ["entries"] = entries });
        });

        app.MapPut("/api/v1/palettes/active", async (HttpRequest request) =>
            await BodyAsync(request) is { } body && Text(body["name"]) is { } name
                ? Changing(() => Answer(store.SetActive(name)))
                : Results.BadRequest("A JSON body with a name is required."));

        app.MapPut("/api/v1/palettes/{name}", async (string name, HttpRequest request) =>
        {
            if (await BodyAsync(request) is not { } body || body["entries"] is not JsonObject given)
                return Results.BadRequest("A JSON body with an entries object is required.");

            var entries = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (token, node) in given)
            {
                if (Text(node) is not { } value) return Answer(PaletteError.BadValue);
                entries[token] = value;
            }
            return Changing(() => Answer(store.Save(name, entries)));
        });

        // A13.3: reset works for every built-in; Default's path is the same route.
        app.MapPost("/api/v1/palettes/{name}/reset", (string name) => Changing(() => Answer(store.Reset(name))));

        app.MapPost("/api/v1/palettes/{name}/copy", async (string name, HttpRequest request) =>
            Answer(store.Copy(name, Text((await BodyAsync(request))?["newName"]))));

        app.MapPost("/api/v1/palettes/{name}/rename", async (string name, HttpRequest request) =>
        {
            var newName = Text((await BodyAsync(request))?["newName"]);
            return Changing(() => Answer(store.Rename(name, newName)));
        });

        app.MapDelete("/api/v1/palettes/{name}", (string name) => Changing(() => Answer(store.Delete(name))));
    }

    private static IResult Answer(PaletteError error) => error switch
    {
        PaletteError.None     => Results.Ok(),
        PaletteError.NotFound => Results.NotFound(),
        PaletteError.Clash    => Results.Problem(statusCode: StatusCodes.Status409Conflict,
                                     detail: "a palette with that name already exists"),
        PaletteError.BuiltIn  => Results.Problem(statusCode: StatusCodes.Status409Conflict,
                                     detail: "a built-in palette cannot be renamed or deleted; copy it instead"),
        PaletteError.NotBuiltIn => Results.Problem(statusCode: StatusCodes.Status409Conflict,
                                     detail: "only a built-in palette can be reset"),
        PaletteError.BadValue => Results.BadRequest("A colour must be #rgb, #rrggbb, #rrggbbaa or rgba(r, g, b, a)."),
        _                     => Results.BadRequest(
                                     "A palette name is 1 to 40 letters, digits, spaces, _ or -, and not a reserved name."),
    };

    private static async Task<JsonObject?> BodyAsync(HttpRequest request)
    {
        if (request.ContentLength > MaxBodyBytes) return null;
        try
        {
            return await JsonNode.ParseAsync(request.Body) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static JsonArray Array(IEnumerable<string> values)
    {
        var array = new JsonArray();
        foreach (var value in values) array.Add((JsonNode?)JsonValue.Create(value));
        return array;
    }

    private static IResult Json(JsonObject body) => Results.Content(body.ToJsonString(), "application/json");
}
