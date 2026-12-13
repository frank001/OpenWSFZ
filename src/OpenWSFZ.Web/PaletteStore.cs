using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace OpenWSFZ.Web;

/// <summary>
/// A token whose built-in default is derived from another colour (<c>color-mix()</c> in the style sheet), so it
/// is not an accepted palette value and is only stored when the operator changes it: <paramref name="Alpha"/> of
/// the colour <paramref name="From"/>.
/// </summary>
internal sealed record PaletteDerived(string From, double Alpha);

/// <summary>One colour token of the web pages, from <c>web/palette-tokens.json</c> (FR-146).</summary>
internal sealed record PaletteToken(string Token, string Group, string Label, string Default, PaletteDerived? Derived = null);

/// <summary>A palette's own entries: token name to colour. Waterfall stops are the <c>--wf-stop-N</c> tokens.</summary>
internal sealed record Palette(string Name, IReadOnlyDictionary<string, string> Entries);

/// <summary>Why a palette request was refused; the endpoint turns it into a status code.</summary>
internal enum PaletteError
{
    None,
    BadName,
    BadValue,
    Clash,
    NotFound,
    /// <summary>A built-in palette cannot be renamed or deleted (A13.1).</summary>
    BuiltIn,
    /// <summary>Only a built-in palette can be reset (A13.3).</summary>
    NotBuiltIn,
}

/// <summary>One line of the palette list: its name, whether it is built in, and whether edits are stored (A13.4).</summary>
internal sealed record PaletteInfo(string Name, bool BuiltIn, bool Changed);

/// <summary>The palette list: every palette in order, the files that cannot be applied, and the one in use.</summary>
internal sealed record PaletteListing(IReadOnlyList<PaletteInfo> Palettes, IReadOnlyList<string> Invalid, string Active);

/// <summary>
/// Colour palettes in their own files beside the configuration file (FR-144): one
/// <c>&lt;name&gt;.json</c> per palette plus <c>active.json</c>. The folder is read on every request,
/// so a file edited, copied, renamed or deleted by hand shows on the next page load. A file name is
/// only ever built from a validated name, writes go through a temporary file, and a file that does
/// not parse is never rewritten.
/// <para>
/// The built-in palettes (A13.1) are <c>Default</c> and every file of the shipped folder, a folder of the web
/// assets. A user file with a built-in's name holds that built-in's edits (only what differs from it); it is
/// never a clash, and never a second palette.
/// </para>
/// </summary>
internal sealed partial class PaletteStore
{
    public const string DefaultName = "Default";

    private const string ActiveFile  = "active.json";
    private const int    MaxNameLength = 40;
    private const int    StopCount     = 5;
    private const string StopPrefix    = "--wf-stop-";

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "active", DefaultName,
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private readonly string _directory;
    private readonly string _shippedDirectory;
    private readonly string _tokensFile;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private readonly HashSet<string> _warned = new(StringComparer.Ordinal);
    private IReadOnlyList<PaletteToken>? _tokens;

    /// <param name="directory">The user's palette folder, beside the configuration file.</param>
    /// <param name="tokensFile"><c>palette-tokens.json</c> of the web assets.</param>
    /// <param name="logger">Where the one Warning per unusable value or file goes.</param>
    /// <param name="shippedDirectory">
    /// The shipped palettes; by default <c>palettes/</c> beside <paramref name="tokensFile"/> (a folder of the
    /// web assets, so it is in the publish output). The list of shipped palettes is whatever is in it.
    /// </param>
    public PaletteStore(string directory, string tokensFile, ILogger logger, string? shippedDirectory = null)
    {
        _directory        = directory;
        _tokensFile       = tokensFile;
        _logger           = logger;
        _shippedDirectory = shippedDirectory
                            ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(tokensFile)) ?? ".", "palettes");
    }

    [GeneratedRegex("^[A-Za-z0-9 _-]+$")]
    private static partial Regex NamePattern();

    [GeneratedRegex(@"^(#([0-9a-f]{3}|[0-9a-f]{6}|[0-9a-f]{8})|rgba\(\s*(25[0-5]|2[0-4]\d|1?\d?\d)\s*,\s*(25[0-5]|2[0-4]\d|1?\d?\d)\s*,\s*(25[0-5]|2[0-4]\d|1?\d?\d)\s*,\s*(0|1|0?\.\d+|1\.0+)\s*\))\z", RegexOptions.IgnoreCase)]
    private static partial Regex ColourPattern();

    /// <summary>The built-in tokens with their defaults, in editor order. Empty when the list is missing.</summary>
    public IReadOnlyList<PaletteToken> Tokens
    {
        get
        {
            if (_tokens is not null) return _tokens;
            if (!File.Exists(_tokensFile)) return [];

            var list = new List<PaletteToken>();
            foreach (var node in JsonNode.Parse(File.ReadAllText(_tokensFile))!["tokens"]!.AsArray())
                list.Add(new PaletteToken(
                    node!["token"]!.GetValue<string>(), node["group"]!.GetValue<string>(),
                    node["label"]!.GetValue<string>(), node["default"]!.GetValue<string>(),
                    node["derived"] is JsonObject derived
                        ? new PaletteDerived(derived["from"]!.GetValue<string>(), derived["alpha"]!.GetValue<double>())
                        : null));
            return _tokens = list;
        }
    }

    /// <summary>The trimmed name, or null when it is not one an operator may use.</summary>
    public static string? ValidName(string? name)
    {
        var trimmed = name?.Trim();
        return trimmed is { Length: > 0 and <= MaxNameLength }
               && NamePattern().IsMatch(trimmed)
               && !Reserved.Contains(trimmed)
            ? trimmed
            : null;
    }

    public static bool IsColour(string value) => ColourPattern().IsMatch(value);

    private static bool IsDefault(string? name)
        => string.Equals(name?.Trim(), DefaultName, StringComparison.OrdinalIgnoreCase);

    // ── Built-in palettes (A13.1) ─────────────────────────────────────────────

    /// <summary>A shipped palette: the name of its file and the entries it holds.</summary>
    private sealed record Shipped(string Name, IReadOnlyDictionary<string, string> Entries);

    /// <summary>The shipped palettes, alphabetically: whatever files are in the shipped folder.</summary>
    private List<Shipped> ShippedPalettes()
    {
        if (!Directory.Exists(_shippedDirectory)) return [];
        return Directory.EnumerateFiles(_shippedDirectory, "*.json")
            .Select(path => (Name: Path.GetFileNameWithoutExtension(path), Path: path))
            .Where(f => ValidName(f.Name) is not null)   // not Default, active or a device name
            .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .Select(f => new Shipped(f.Name, ReadEntries(f.Path) ?? Empty()))
            .ToList();
    }

    /// <summary>The built-in's own name (Default, or the shipped file's) for any spelling of it; null when it is none.</summary>
    private string? BuiltInName(string? name)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;
        if (IsDefault(trimmed)) return DefaultName;
        return ShippedPalettes().FirstOrDefault(p => string.Equals(p.Name, trimmed, StringComparison.OrdinalIgnoreCase))?.Name;
    }

    /// <summary>What a built-in is before any edit: nothing for Default (the token defaults), the file for a shipped one.</summary>
    private IReadOnlyDictionary<string, string> BaseOf(string builtIn)
        => IsDefault(builtIn)
            ? Empty()
            : ShippedPalettes().First(p => string.Equals(p.Name, builtIn, StringComparison.OrdinalIgnoreCase)).Entries;

    private string BaseValue(IReadOnlyDictionary<string, string> basis, PaletteToken token)
        => basis.TryGetValue(token.Token, out var value) ? value : token.Default;

    /// <summary>The stored edits of a built-in; none when there is no file or it does not parse.</summary>
    private Dictionary<string, string> EditsOf(string builtIn)
        => Find(builtIn) is { } path ? ReadEntries(path) ?? Empty() : Empty();

    /// <summary>A built-in as it is applied: its own entries, with the stored edits over them.</summary>
    private Dictionary<string, string> EffectiveOf(string builtIn)
    {
        var entries = new Dictionary<string, string>(BaseOf(builtIn), StringComparer.Ordinal);
        foreach (var (token, value) in EditsOf(builtIn)) entries[token] = value;
        return entries;
    }

    /// <summary>True when stored edits differ from the built-in (a file holding only its own values is not "changed").</summary>
    private bool IsChanged(string builtIn)
    {
        var basis = BaseOf(builtIn);
        var edits = EditsOf(builtIn);
        return Tokens.Any(t => edits.TryGetValue(t.Token, out var value) && !SameColour(value, BaseValue(basis, t)));
    }

    /// <summary>
    /// The same colour however it is written (<c>#fff</c> and <c>#ffffff</c>; <c>rgba(…, 1)</c> and the hex form).
    /// Case, spaces and a trailing zero do not matter.
    /// </summary>
    internal static bool SameColour(string a, string b)
        => ParseColour(a) is { } x && ParseColour(b) is { } y
           && x.R == y.R && x.G == y.G && x.B == y.B && Math.Abs(x.A - y.A) < 0.005;

    private static (int R, int G, int B, double A)? ParseColour(string text)
    {
        var value = text.Trim();
        if (value.StartsWith('#'))
        {
            var hex = value[1..];
            if (hex.Length is 3 or 4) hex = string.Concat(hex.Select(c => new string(c, 2)));
            if (hex.Length is not (6 or 8) || !hex.All(Uri.IsHexDigit)) return null;
            return (Convert.ToInt32(hex[..2], 16), Convert.ToInt32(hex[2..4], 16), Convert.ToInt32(hex[4..6], 16),
                    hex.Length == 8 ? Convert.ToInt32(hex[6..], 16) / 255.0 : 1.0);
        }
        if (!value.StartsWith("rgba(", StringComparison.OrdinalIgnoreCase) || !value.EndsWith(')')) return null;
        var parts = value[5..^1].Split(',');
        return parts.Length == 4
               && int.TryParse(parts[0], out var r) && int.TryParse(parts[1], out var g) && int.TryParse(parts[2], out var b)
               && double.TryParse(parts[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var alpha)
            ? (r, g, b, alpha)
            : null;
    }

    // ── Reading ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Default first, then the shipped palettes, then the user's, each alphabetically (A13.4); the ones whose
    /// file cannot be applied; and the one in use.
    /// </summary>
    public PaletteListing List()
    {
        lock (_gate)
        {
            var palettes = new List<PaletteInfo>();
            var invalid  = new List<string>();
            var builtIns = new List<string> { DefaultName };
            builtIns.AddRange(ShippedPalettes().Select(p => p.Name));

            foreach (var name in builtIns)
            {
                palettes.Add(new PaletteInfo(name, BuiltIn: true, Changed: IsChanged(name)));
                if (Find(name) is { } path && ReadEntries(path) is null) invalid.Add(name);
            }

            foreach (var (name, path) in Files())
            {
                if (BuiltInName(name) is not null) continue;   // that is a built-in's edits, listed above
                palettes.Add(new PaletteInfo(name, BuiltIn: false, Changed: false));
                if (ValidName(name) is null || ReadEntries(path) is null) invalid.Add(name);
            }
            return new PaletteListing(palettes, invalid, ActiveName());
        }
    }

    /// <summary>
    /// A palette's entries; an invalid file has none. For a built-in they are its own entries with the stored
    /// edits over them. Null when there is no such palette.
    /// </summary>
    public Palette? Read(string name)
    {
        lock (_gate)
        {
            if (BuiltInName(name) is { } builtIn) return new Palette(builtIn, EffectiveOf(builtIn));

            var file = Find(ValidName(name));
            return file is null
                ? null
                : new Palette(Path.GetFileNameWithoutExtension(file), ReadEntries(file) ?? Empty());
        }
    }

    /// <summary>What the pages show right now: the name of the palette in use and its CSS (FR-144, A12.1).</summary>
    public (string Active, string Css) InUse()
    {
        lock (_gate) return (ActiveName(), ActiveCss());
    }

    /// <summary>The <c>:root</c> rule of the active palette's entries; empty when there are none.</summary>
    public string ActiveCss()
    {
        lock (_gate)
        {
            var entries = Read(ActiveName())?.Entries;
            if (entries is null || entries.Count == 0) return "";

            var css = new StringBuilder(":root {\n");
            foreach (var token in Tokens)
                if (entries.TryGetValue(token.Token, out var value))
                    css.Append("  ").Append(token.Token).Append(": ").Append(value).Append(";\n");
            return css.Append("}\n").ToString();
        }
    }

    // ── Writing ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Creates or replaces a palette. A built-in keeps only the entries that differ from it (A13.1); a save that
    /// leaves no difference deletes its file.
    /// </summary>
    public PaletteError Save(string name, IReadOnlyDictionary<string, string> entries)
    {
        var known = Tokens.ToDictionary(t => t.Token, StringComparer.Ordinal);
        if (entries.Any(e => known.ContainsKey(e.Key) && !IsColour(e.Value))) return PaletteError.BadValue;

        // Unknown tokens are ignored.
        var kept = entries.Where(e => known.ContainsKey(e.Key)).ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);

        lock (_gate)
        {
            if (BuiltInName(name) is { } builtIn)
            {
                var basis   = BaseOf(builtIn);
                var changed = kept.Where(e => !SameColour(e.Value, BaseValue(basis, known[e.Key])))
                                  .ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);
                var file = Find(builtIn);
                if (changed.Count == 0) DeleteIfPresent(file);
                else Write(file ?? PathFor(builtIn), builtIn, changed);
                return PaletteError.None;
            }

            var valid = ValidName(name);
            if (valid is null) return PaletteError.BadName;

            var existing = Find(valid);
            Write(existing ?? PathFor(valid), existing is null ? valid : Path.GetFileNameWithoutExtension(existing), kept);
            return PaletteError.None;
        }
    }

    /// <summary>Copies a palette; a copy of a built-in holds all its effective values. A built-in's name is taken (409).</summary>
    public PaletteError Copy(string name, string? newName)
    {
        lock (_gate)
        {
            var source = Read(name);
            if (source is null) return PaletteError.NotFound;
            var valid = NewName(newName, out var error);
            if (valid is null) return error;

            var entries = source.Entries;
            if (BuiltInName(name) is not null)
                // A derived colour nobody set is not written: `color-mix()` is not an accepted value (and it
                // follows the copy's text colour as long as it stays derived).
                entries = Tokens.Where(t => t.Derived is null || source.Entries.ContainsKey(t.Token)).ToDictionary(
                    t => t.Token, t => source.Entries.GetValueOrDefault(t.Token, t.Default), StringComparer.Ordinal);

            Write(PathFor(valid), valid, entries);
            return PaletteError.None;
        }
    }

    /// <summary>
    /// The name a new user palette may take: valid, not a built-in's (case-insensitive, trimmed) and not taken.
    /// Otherwise null and why.
    /// </summary>
    private string? NewName(string? name, out PaletteError error)
    {
        error = PaletteError.None;
        var trimmed = name?.Trim();
        if (BuiltInName(trimmed) is not null) { error = PaletteError.Clash; return null; }
        var valid = ValidName(trimmed);
        if (valid is null) { error = PaletteError.BadName; return null; }
        if (Find(valid) is not null) { error = PaletteError.Clash; return null; }
        return valid;
    }

    /// <summary>Renames the file, keeping its content; the active palette follows. A built-in cannot be renamed.</summary>
    public PaletteError Rename(string name, string? newName)
    {
        lock (_gate)
        {
            if (BuiltInName(name) is not null) return PaletteError.BuiltIn;
            var file = Find(ValidName(name));
            if (file is null) return PaletteError.NotFound;

            var trimmed = newName?.Trim();
            if (BuiltInName(trimmed) is not null) return PaletteError.Clash;
            var valid = ValidName(trimmed);
            if (valid is null) return PaletteError.BadName;
            var other = Find(valid);
            if (other is not null && !string.Equals(other, file, StringComparison.Ordinal)) return PaletteError.Clash;

            var wasActive = string.Equals(ActiveName(), Path.GetFileNameWithoutExtension(file), StringComparison.OrdinalIgnoreCase);
            var target    = PathFor(valid);
            if (!string.Equals(target, file, StringComparison.Ordinal)) File.Move(file, target);
            // A parseable file carries its name inside as well; one that does not parse is left untouched.
            if (ReadEntries(target) is { } entries) Write(target, valid, entries);
            if (wasActive) WriteActive(valid);
            return PaletteError.None;
        }
    }

    /// <summary>Deletes a palette file; deleting the active one makes Default active. A built-in cannot be deleted.</summary>
    public PaletteError Delete(string name)
    {
        lock (_gate)
        {
            if (BuiltInName(name) is not null) return PaletteError.BuiltIn;
            var file = Find(ValidName(name));
            if (file is null) return PaletteError.NotFound;

            var wasActive = string.Equals(ActiveName(), Path.GetFileNameWithoutExtension(file), StringComparison.OrdinalIgnoreCase);
            File.Delete(file);
            if (wasActive) WriteActive(DefaultName);
            return PaletteError.None;
        }
    }

    public PaletteError SetActive(string? name)
    {
        lock (_gate)
        {
            if (BuiltInName(name) is { } builtIn) { WriteActive(builtIn); return PaletteError.None; }
            var file = Find(ValidName(name));
            if (file is null) return PaletteError.NotFound;
            WriteActive(Path.GetFileNameWithoutExtension(file));
            return PaletteError.None;
        }
    }

    /// <summary>"Reset to built-in" (A13.3): deletes the built-in's edit file, so its own values apply again.</summary>
    public PaletteError Reset(string name)
    {
        lock (_gate)
        {
            if (BuiltInName(name) is { } builtIn) { DeleteIfPresent(Find(builtIn)); return PaletteError.None; }
            return Find(ValidName(name)) is null ? PaletteError.NotFound : PaletteError.NotBuiltIn;
        }
    }

    // ── Files ────────────────────────────────────────────────────────────────

    private static Dictionary<string, string> Empty() => new(StringComparer.Ordinal);

    private IEnumerable<(string Name, string Path)> Files()
    {
        if (!Directory.Exists(_directory)) return [];
        return Directory.EnumerateFiles(_directory, "*.json")
            .Where(p => !string.Equals(Path.GetFileName(p), ActiveFile, StringComparison.OrdinalIgnoreCase))
            .Select(p => (Path.GetFileNameWithoutExtension(p), p))
            .OrderBy(f => f.Item1, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The file of a palette name, compared case-insensitively; null when none.</summary>
    private string? Find(string? name)
        => name is null
            ? null
            : Files().FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)).Path;

    private string PathFor(string validName) => Path.Combine(_directory, validName + ".json");

    private string ActiveName()
    {
        var path = Path.Combine(_directory, ActiveFile);
        if (!File.Exists(path)) return DefaultName;
        try
        {
            var name = JsonNode.Parse(File.ReadAllText(path))?["name"]?.GetValue<string>();
            if (BuiltInName(name) is { } builtIn) return builtIn;
            var file = Find(ValidName(name));
            return file is null ? DefaultName : Path.GetFileNameWithoutExtension(file);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or IOException)
        {
            WarnOnce(ActiveFile, $"palette: {ActiveFile} does not parse; using the built-in colours.");
            return DefaultName;
        }
    }

    /// <summary>The accepted entries of a file, or null when the file does not parse.</summary>
    private Dictionary<string, string>? ReadEntries(string path)
    {
        var file = Path.GetFileName(path);
        JsonObject root;
        try
        {
            root = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new JsonException("not an object");
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            WarnOnce(file, $"palette: {file} does not parse; it is not applied.");
            return null;
        }

        var known   = Tokens.Select(t => t.Token).ToHashSet(StringComparer.Ordinal);
        var entries = Empty();

        void Take(string token, JsonNode? node)
        {
            if (node is JsonValue value && value.TryGetValue<string>(out var text) && IsColour(text))
                entries[token] = text;
            else
                WarnOnce(file + "|" + token, $"palette: {file}: the value of {token} is not an accepted colour; ignored.");
        }

        if (root["tokens"] is JsonObject tokens)
            foreach (var (token, node) in tokens)
                if (known.Contains(token) && !token.StartsWith(StopPrefix, StringComparison.Ordinal))
                    Take(token, node);

        if (root["waterfall"] is JsonArray stops)
            for (var i = 0; i < Math.Min(stops.Count, StopCount); i++)
                if (stops[i] is not null)
                    Take(StopPrefix + i, stops[i]);

        return entries;
    }

    private void Write(string path, string name, IReadOnlyDictionary<string, string> entries)
    {
        var tokens = new JsonObject();
        foreach (var token in Tokens)
            if (!token.Token.StartsWith(StopPrefix, StringComparison.Ordinal) && entries.TryGetValue(token.Token, out var value))
                tokens[token.Token] = value;

        var document = new JsonObject { ["name"] = name, ["tokens"] = tokens };
        if (Enumerable.Range(0, StopCount).Any(i => entries.ContainsKey(StopPrefix + i)))
        {
            var stops = new JsonArray();
            for (var i = 0; i < StopCount; i++)
                stops.Add((JsonNode?)(entries.TryGetValue(StopPrefix + i, out var stop) ? JsonValue.Create(stop) : null));
            document["waterfall"] = stops;
        }

        WriteAtomically(path, document.ToJsonString(Indented));
    }

    private void WriteActive(string name)
        => WriteAtomically(Path.Combine(_directory, ActiveFile), new JsonObject { ["name"] = name }.ToJsonString(Indented));

    private void WriteAtomically(string path, string content)
    {
        Directory.CreateDirectory(_directory);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, content);
        File.Move(temporary, path, overwrite: true);
    }

    private static void DeleteIfPresent(string? path)
    {
        if (path is not null) File.Delete(path);
    }

    private void WarnOnce(string key, string message)
    {
        if (_warned.Add(key)) _logger.LogWarning("{Message}", message);
    }
}
