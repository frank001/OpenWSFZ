using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace OpenWSFZ.Web.Tests;

/// <summary>
/// Colour palettes in their own files (FR-144; spec T10 to T12, K3), through the real endpoints over
/// a temporary folder.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PaletteTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "openwsfz-palette-tests-" + Path.GetRandomFileName());
    private string Folder => Path.Combine(_root, "palettes");
    private readonly Capture _log = new();
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private ClientWebSocket _screen = null!;

    private sealed class Capture : ILogger
    {
        public List<string> Warnings { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format)
        {
            if (level == LogLevel.Warning) lock (Warnings) Warnings.Add(format(state, ex));
        }
    }

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_root);
        var store = new PaletteStore(Folder, Path.Combine(AppContext.BaseDirectory, "web", "palette-tokens.json"), _log);
        _app = WebApp.Create(port: 0, configStore: new TestConfigStore(),
            configureServices: s => s.AddSingleton(store));
        await _app.StartAsync();
        var address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var port = new Uri(address).Port;
        _client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };

        // A second screen: it hears what the daemon tells every page.
        _screen = new ClientWebSocket();
        await _screen.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/api/v1/ws"), CancellationToken.None);
        TypeOf(await ReadFrameAsync()).Should().Be("status");
    }

    public async Task DisposeAsync()
    {
        _screen.Dispose();
        _client.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
        try { Directory.Delete(_root, recursive: true); } catch { /* best effort */ }
    }

    private static StringContent Body(string json) => new(json, Encoding.UTF8, "application/json");

    private Task<HttpResponseMessage> Put(string name, string entries)
        => _client.PutAsync($"/api/v1/palettes/{Uri.EscapeDataString(name)}", Body($$"""{ "entries": {{entries}} }"""));

    private Task<HttpResponseMessage> Copy(string from, string to)
        => _client.PostAsync($"/api/v1/palettes/{Uri.EscapeDataString(from)}/copy", Body(Json("newName", to)));

    private Task<HttpResponseMessage> Rename(string from, string to)
        => _client.PostAsync($"/api/v1/palettes/{Uri.EscapeDataString(from)}/rename", Body(Json("newName", to)));

    private Task<HttpResponseMessage> Activate(string name)
        => _client.PutAsync("/api/v1/palettes/active", Body(Json("name", name)));

    private static string Json(string key, string value) => new JsonObject { [key] = value }.ToJsonString();

    private async Task<JsonNode> List() => JsonNode.Parse(await _client.GetStringAsync("/api/v1/palettes"))!;
    private async Task<string> Css() => await _client.GetStringAsync("/api/v1/palette/active.css");
    private static string[] Strings(JsonNode node) => node.AsArray().Select(n => n!.GetValue<string>()).ToArray();

    private static readonly TimeSpan FrameTimeout = TimeSpan.FromSeconds(10);

    private async Task<string> ReadFrameAsync()
    {
        using var cts = new CancellationTokenSource(FrameTimeout);
        var buffer = new byte[4096];
        using var message = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await _screen.ReceiveAsync(new ArraySegment<byte>(buffer), cts.Token);
            message.Write(buffer, 0, result.Count);
        } while (!result.EndOfMessage);
        return Encoding.UTF8.GetString(message.ToArray());
    }

    private static string TypeOf(string frame)
    {
        using var doc = JsonDocument.Parse(frame);
        return doc.RootElement.GetProperty("type").GetString()!;
    }

    /// <summary>Frames the second screen gets, heartbeats dropped, up to and including the first of <paramref name="type"/>.</summary>
    private async Task<List<string>> TypesUntilAsync(string type)
    {
        var types = new List<string>();
        while (true)
        {
            var got = TypeOf(await ReadFrameAsync());
            if (got == "heartbeat") continue;
            types.Add(got);
            if (got == type) return types;
        }
    }

    private bool _primed;

    /// <summary>
    /// The first abort changes the configuration (arm off), so it sends a status and two notices; later ones
    /// send one notice. Run once, before anything is counted, so every later abort is exactly one notice.
    /// </summary>
    private async Task PrimeAsync()
    {
        if (_primed) return;
        _primed = true;
        (await _client.PostAsync("/api/v1/tx/abort", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await TypesUntilAsync("stateChanged")).Should().Equal("status", "stateChanged");
        await TypesUntilAsync("stateChanged");
    }

    /// <summary>
    /// How many <c>paletteChanged</c> notices the second screen got from <paramref name="actions"/>: they run,
    /// then an abort (which always sends one <c>stateChanged</c>) closes the window, so nothing is waited
    /// for by the clock.
    /// </summary>
    private async Task<int> NoticesAfterAsync(Func<Task> actions)
    {
        await PrimeAsync();
        await actions();
        (await _client.PostAsync("/api/v1/tx/abort", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        return (await TypesUntilAsync("stateChanged")).Count(t => t == "paletteChanged");
    }

    private string[] FilesInFolder()
        => Directory.Exists(Folder) ? Directory.GetFiles(Folder).Select(p => Path.GetFileName(p)).Order(StringComparer.Ordinal).ToArray() : [];

    // ── T11: reading ─────────────────────────────────────────────────────────

    [Fact(DisplayName = "FR-144: T11: with no folder there is only Default, the CSS is empty and nothing is created")]
    public async Task NoFolder()
    {
        var list = await List();

        Strings(list["names"]!).Should().Equal("Default");
        list["active"]!.GetValue<string>().Should().Be("Default");
        list["tokens"]!.AsArray().Count.Should().BeGreaterThan(40);
        (await Css()).Should().BeEmpty();
        Directory.Exists(Folder).Should().BeFalse("reading creates nothing");
    }

    [Fact(DisplayName = "FR-144: T11: a file that does not parse is listed invalid, not applied, warned once and not rewritten")]
    public async Task InvalidFile()
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, "Broken.json");
        File.WriteAllText(path, "{ not json");
        File.WriteAllText(Path.Combine(Folder, "active.json"), Json("name", "Broken"));

        var list = await List();
        await List();

        Strings(list["invalid"]!).Should().Equal("Broken");
        (await Css()).Should().BeEmpty();
        _log.Warnings.Should().ContainSingle(w => w.Contains("Broken.json"));
        File.ReadAllText(path).Should().Be("{ not json");
    }

    [Fact(DisplayName = "FR-144: T11: a bad value is ignored with one warning that names file and token but not the value")]
    public async Task BadValue_IgnoredAndNotEchoed()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Path.Combine(Folder, "Hand.json"),
            """{ "tokens": { "--color-bg": "url(secret-value)", "--color-text": "#abc", "--unknown": "#fff" }, "waterfall": [null, "nope", "#010203"] }""");
        await Activate("Hand");

        var css = await Css();
        await Css();

        css.Should().Be(":root {\n  --color-text: #abc;\n  --wf-stop-2: #010203;\n}\n");
        _log.Warnings.Should().HaveCount(2).And.OnlyContain(w => w.Contains("Hand.json"));
        _log.Warnings.Should().Contain(w => w.Contains("--color-bg"));
        _log.Warnings.Should().NotContain(w => w.Contains("secret-value") || w.Contains("nope"));
    }

    [Fact(DisplayName = "FR-144: T11: a hand edit between two requests shows")]
    public async Task HandEdit_Shows()
    {
        (await Put("Night", """{ "--color-bg": "#000000" }""")).StatusCode.Should().Be(HttpStatusCode.OK);
        await Activate("Night");
        (await Css()).Should().Contain("--color-bg: #000000;");

        File.WriteAllText(Path.Combine(Folder, "Night.json"), """{ "tokens": { "--color-bg": "#112233" } }""");

        (await Css()).Should().Contain("--color-bg: #112233;");
    }

    // ── T12: the CSS endpoint ────────────────────────────────────────────────

    [Fact(DisplayName = "FR-144: T12: Default unedited is empty, one edited token is one declaration, another palette its own")]
    public async Task ActiveCss()
    {
        (await Css()).Should().BeEmpty();

        await Put("Default", """{ "--color-bg": "#010101", "--color-text": "#e6edf3" }""");   // text unchanged
        (await Css()).Should().Be(":root {\n  --color-bg: #010101;\n}\n");

        await Put("Night", """{ "--color-accent": "rgba(1, 2, 3, 0.5)", "--wf-stop-4": "#ffffff" }""");
        await Activate("Night");
        (await Css()).Should().Be(":root {\n  --color-accent: rgba(1, 2, 3, 0.5);\n  --wf-stop-4: #ffffff;\n}\n");

        var response = await _client.GetAsync("/api/v1/palette/active.css");
        response.Content.Headers.ContentType!.MediaType.Should().Be("text/css");
    }

    // ── T22: the notice (A12.1) ──────────────────────────────────────────────

    [Fact(DisplayName = "FR-144: T22: Use, Save of the one in use, Delete of it, Reset of Default in use and Rename of it each send one paletteChanged")]
    public async Task Notice_IsSentOnEachActionThatChangesWhatIsInUse()
    {
        // Saving palettes that are not in use changes nothing in use.
        (await NoticesAfterAsync(async () =>
        {
            await Put("Night", """{ "--color-bg": "#000000" }""");
            await Put("Dusk", """{ "--color-bg": "#111111" }""");
        })).Should().Be(0);

        (await NoticesAfterAsync(async () => (await Activate("Night")).EnsureSuccessStatusCode())).Should().Be(1, "Use");
        (await NoticesAfterAsync(async () => (await Put("Night", """{ "--color-bg": "#222222" }""")).EnsureSuccessStatusCode()))
            .Should().Be(1, "Save of the one in use");
        (await NoticesAfterAsync(async () => (await Rename("Night", "Dawn")).EnsureSuccessStatusCode()))
            .Should().Be(1, "Rename of the one in use");
        (await NoticesAfterAsync(async () => (await _client.DeleteAsync("/api/v1/palettes/Dawn")).EnsureSuccessStatusCode()))
            .Should().Be(1, "Delete of the one in use: Default takes over");

        // Default is in use now; saving a change to it is itself a notice.
        (await NoticesAfterAsync(async () => (await Put("Default", """{ "--color-bg": "#010101" }""")).EnsureSuccessStatusCode()))
            .Should().Be(1, "Save of Default in use");
        (await NoticesAfterAsync(async () => (await _client.PostAsync("/api/v1/palettes/Default/reset", null)).EnsureSuccessStatusCode()))
            .Should().Be(1, "Reset of Default in use");
    }

    [Fact(DisplayName = "FR-144: T22: Copy, and a save, rename or delete of a palette not in use, send nothing")]
    public async Task Notice_IsNotSentForWhatIsNotInUse()
    {
        var notices = await NoticesAfterAsync(async () =>
        {
            await Put("Night", """{ "--color-bg": "#000000" }""");
            await Put("Dusk", """{ "--color-bg": "#111111" }""");
            (await Copy("Night", "Night copy")).EnsureSuccessStatusCode();
            (await Put("Dusk", """{ "--color-bg": "#333333" }""")).EnsureSuccessStatusCode();
            (await Rename("Dusk", "Twilight")).EnsureSuccessStatusCode();
            (await _client.DeleteAsync("/api/v1/palettes/Twilight")).EnsureSuccessStatusCode();
            (await _client.PostAsync("/api/v1/palettes/Default/reset", null)).EnsureSuccessStatusCode();   // Default's file is absent anyway
        });

        notices.Should().Be(0);
    }

    // ── T24: the ETag (A12.2) ────────────────────────────────────────────────

    private async Task<HttpResponseMessage> CssIfNoneMatch(string? etag)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/palette/active.css");
        if (etag is not null) request.Headers.TryAddWithoutValidation("If-None-Match", etag);
        return await _client.SendAsync(request);
    }

    [Fact(DisplayName = "FR-144: T24: active.css has an ETag; 304 when unchanged, 200 after a change, a hand edit included")]
    public async Task ActiveCss_ETag()
    {
        await Put("Night", """{ "--color-bg": "#000000" }""");
        await Activate("Night");

        var first = await CssIfNoneMatch(null);
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        var etag = first.Headers.ETag!.Tag;

        (await CssIfNoneMatch(etag)).StatusCode.Should().Be(HttpStatusCode.NotModified);
        (await CssIfNoneMatch("\"other\"")).StatusCode.Should().Be(HttpStatusCode.OK);

        await Put("Night", """{ "--color-bg": "#222222" }""");
        var changed = await CssIfNoneMatch(etag);
        changed.StatusCode.Should().Be(HttpStatusCode.OK, "a save");
        changed.Headers.ETag!.Tag.Should().NotBe(etag);

        var handEdited = changed.Headers.ETag.Tag;
        File.WriteAllText(Path.Combine(Folder, "Night.json"), """{ "name": "Night", "tokens": { "--color-bg": "#444444" } }""");
        var afterEdit = await CssIfNoneMatch(handEdited);
        afterEdit.StatusCode.Should().Be(HttpStatusCode.OK, "a file edited by hand");
        (await afterEdit.Content.ReadAsStringAsync()).Should().Contain("#444444");
        (await CssIfNoneMatch(afterEdit.Headers.ETag!.Tag)).StatusCode.Should().Be(HttpStatusCode.NotModified);
    }

    // ── T10: the store ───────────────────────────────────────────────────────

    [Fact(DisplayName = "FR-144: T10: create, copy, rename (active follows), delete (active falls back), reset Default")]
    public async Task Lifecycle()
    {
        (await Put("Night", """{ "--color-bg": "#000000" }""")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Copy("Night", "Dusk")).StatusCode.Should().Be(HttpStatusCode.OK);
        await Activate("Dusk");

        (await Rename("Dusk", "Dawn")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await List())["active"]!.GetValue<string>().Should().Be("Dawn");
        FilesInFolder().Should().Equal("Dawn.json", "Night.json", "active.json");
        JsonNode.Parse(File.ReadAllText(Path.Combine(Folder, "Dawn.json")))!["name"]!.GetValue<string>().Should().Be("Dawn");

        (await _client.DeleteAsync("/api/v1/palettes/Dawn")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await List())["active"]!.GetValue<string>().Should().Be("Default");

        await Put("Default", """{ "--color-bg": "#010101" }""");
        FilesInFolder().Should().Contain("Default.json");
        (await _client.PostAsync("/api/v1/palettes/Default/reset", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        FilesInFolder().Should().NotContain("Default.json");
    }

    [Fact(DisplayName = "FR-144: T10: a copy of Default holds every effective value")]
    public async Task CopyOfDefault_HasEveryValue()
    {
        await Put("Default", """{ "--color-bg": "#010101" }""");
        await Copy("Default", "Mine");

        var entries = JsonNode.Parse(await _client.GetStringAsync("/api/v1/palettes/Mine"))!["entries"]!.AsObject();

        entries.Count.Should().Be((await List())["tokens"]!.AsArray().Count);
        entries["--color-bg"]!.GetValue<string>().Should().Be("#010101");
        entries["--wf-stop-1"]!.GetValue<string>().Should().Be("#00461e");
    }

    [Theory(DisplayName = "FR-144: T10, K3: a reserved or unsafe name is 400 and nothing is written")]
    [InlineData(@"..\x")]
    [InlineData("a/b")]
    [InlineData("active")]
    [InlineData("default")]
    [InlineData("NUL")]
    [InlineData("com1")]
    [InlineData("LPT9")]
    [InlineData("a.b")]
    [InlineData("12345678901234567890123456789012345678901")]   // 41
    [InlineData("   ")]
    public async Task BadName(string name)
    {
        await Put("Night", """{ "--color-bg": "#000000" }""");
        var before = FilesInFolder();

        (await Copy("Night", name)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Rename("Night", name)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        FilesInFolder().Should().Equal(before);
        Directory.GetFiles(_root, "*", SearchOption.AllDirectories)
            .Should().OnlyContain(f => f.StartsWith(Folder + Path.DirectorySeparatorChar), "nothing outside palettes/");
    }

    [Fact(DisplayName = "FR-144: T10, K3: names are trimmed and compared case-insensitively; a clash is 409")]
    public async Task Clash()
    {
        await Put("Night", """{ "--color-bg": "#000000" }""");
        await Put("Other", "{ }");

        (await Copy("Other", " Night ")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Copy("Other", "NIGHT")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Rename("Other", "night")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Rename("Night", "NIGHT")).StatusCode.Should().Be(HttpStatusCode.OK, "only its own case changes");
        (await Put(" night ", """{ "--color-bg": "#222222" }""")).StatusCode.Should().Be(HttpStatusCode.OK, "a replace");
        FilesInFolder().Should().HaveCount(2);
    }

    [Fact(DisplayName = "FR-144: unknown palettes are 404, a bad value 400, Default cannot be renamed or deleted")]
    public async Task Errors()
    {
        (await _client.GetAsync("/api/v1/palettes/Nope")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Copy("Nope", "New")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Rename("Nope", "New")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await _client.DeleteAsync("/api/v1/palettes/Nope")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Activate("Nope")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Put("Night", """{ "--color-bg": "red; } body { display:none" }""")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Put("Night", """{ "--color-bg": 5 }""")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Rename("Default", "New")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await _client.DeleteAsync("/api/v1/palettes/Default")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        Directory.Exists(Folder).Should().BeFalse();
    }

    [Theory(DisplayName = "FR-144: only the four colour forms are accepted")]
    [InlineData("#0af", true)]
    [InlineData("#00aaff", true)]
    [InlineData("#00aaff80", true)]
    [InlineData("rgba(0, 0, 0, 0.65)", true)]
    [InlineData("rgba(255,255,255,1)", true)]
    [InlineData("rgb(0, 0, 0)", false)]
    [InlineData("rgba(256, 0, 0, 1)", false)]
    [InlineData("#0000", false)]
    [InlineData("red", false)]
    [InlineData("#000; }", false)]
    [InlineData("#000\n", false)]
    public void ColourForms(string value, bool accepted)
        => PaletteStore.IsColour(value).Should().Be(accepted);

    // The behaviour of the loader and the editor is tested in web/js (paletteLoader, paletteEditorLogic).
    [Fact(DisplayName = "FR-145: the daemon serves the loader and the pages that ask for it; the sign-in page does not")]
    public async Task Pages_LoadThePalette()
    {
        foreach (var page in new[] { "index", "settings", "logs", "radio" })
            (await _client.GetStringAsync($"/{page}.html")).Should().Contain("js/paletteBoot.js", page);
        (await _client.GetStringAsync("/login.html")).Should().NotContain("paletteBoot");
        (await _client.GetAsync("/js/paletteBoot.js")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await _client.GetAsync("/palette-tokens.json")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact(DisplayName = "FR-146: every built-in default is itself an accepted colour")]
    public void BuiltInDefaults_AreAccepted()
    {
        var store = new PaletteStore(Folder, Path.Combine(AppContext.BaseDirectory, "web", "palette-tokens.json"), _log);

        store.Tokens.Should().NotBeEmpty();
        store.Tokens.Should().OnlyContain(t => PaletteStore.IsColour(t.Default));
    }
}
