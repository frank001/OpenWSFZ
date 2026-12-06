using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace OpenWSFZ.Web;

/// <summary>One colour token of the web pages, from <c>web/palette-tokens.json</c> (FR-146).</summary>
internal sealed record PaletteToken(string Token, string Group, string Label, string Default);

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
}

/// <summary>
/// Colour palettes in their own files beside the configuration file (FR-144): one
/// <c>&lt;name&gt;.json</c> per palette plus <c>active.json</c>. The folder is read on every request,
/// so a file edited, copied, renamed or deleted by hand shows on the next page load. A file name is
/// only ever built from a validated name, writes go through a temporary file, and a file that does
/// not parse is never rewritten.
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
    private readonly string _tokensFile;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private readonly HashSet<string> _warned = new(StringComparer.Ordinal);
    private IReadOnlyList<PaletteToken>? _tokens;

    public PaletteStore(string directory, string tokensFile, ILogger logger)
    {
        _directory  = directory;
        _tokensFile = tokensFile;
        _logger     = logger;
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
                    node["label"]!.GetValue<string>(), node["default"]!.GetValue<string>()));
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

    // ── Reading ──────────────────────────────────────────────────────────────

    /// <summary>Default first, then the files; the ones that cannot be applied; and the active one.</summary>
    public (IReadOnlyList<string> Names, IReadOnlyList<string> Invalid, string Active) List()
    {
        lock (_gate)
        {
            var names   = new List<string> { DefaultName };
            var invalid = new List<string>();
            foreach (var (name, path) in Files())
            {
                if (IsDefault(name)) { if (ReadEntries(path) is null) invalid.Add(DefaultName); continue; }
                names.Add(name);
                if (ValidName(name) is null || ReadEntries(path) is null) invalid.Add(name);
            }
            return (names, invalid, ActiveName());
        }
    }

    /// <summary>A palette's entries; an invalid file has none. Null when there is no such palette.</summary>
    public Palette? Read(string name)
    {
        lock (_gate)
        {
            if (IsDefault(name))
            {
                var path = Find(DefaultName);
                return new Palette(DefaultName, (path is null ? null : ReadEntries(path)) ?? Empty());
            }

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

    /// <summary>Creates or replaces a palette. Default keeps only the entries that differ from built-in.</summary>
    public PaletteError Save(string name, IReadOnlyDictionary<string, string> entries)
    {
        var known = Tokens.ToDictionary(t => t.Token, StringComparer.Ordinal);
        if (entries.Any(e => known.ContainsKey(e.Key) && !IsColour(e.Value))) return PaletteError.BadValue;

        // Unknown tokens are ignored.
        var kept = entries.Where(e => known.ContainsKey(e.Key)).ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);

        lock (_gate)
        {
            if (IsDefault(name))
            {
                var changed = kept.Where(e => !string.Equals(e.Value, known[e.Key].Default, StringComparison.OrdinalIgnoreCase))
                                  .ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);
                if (changed.Count == 0) DeleteIfPresent(Find(DefaultName));
                else Write(Find(DefaultName) ?? PathFor(DefaultName), DefaultName, changed);
                return PaletteError.None;
            }

            var valid = ValidName(name);
            if (valid is null) return PaletteError.BadName;

            var existing = Find(valid);
            Write(existing ?? PathFor(valid), existing is null ? valid : Path.GetFileNameWithoutExtension(existing), kept);
            return PaletteError.None;
        }
    }

    /// <summary>Copies a palette; a copy of Default holds all its effective values.</summary>
    public PaletteError Copy(string name, string? newName)
    {
        lock (_gate)
        {
            var source = Read(name);
            if (source is null) return PaletteError.NotFound;
            var valid = ValidName(newName);
            if (valid is null) return PaletteError.BadName;
            if (Find(valid) is not null) return PaletteError.Clash;

            var entries = source.Entries;
            if (IsDefault(name))
                entries = Tokens.ToDictionary(
                    t => t.Token, t => source.Entries.GetValueOrDefault(t.Token, t.Default), StringComparer.Ordinal);

            Write(PathFor(valid), valid, entries);
            return PaletteError.None;
        }
    }

    /// <summary>Renames the file, keeping its content; the active palette follows. Default cannot be renamed.</summary>
    public PaletteError Rename(string name, string? newName)
    {
        if (IsDefault(name)) return PaletteError.BadName;
        lock (_gate)
        {
            var file = Find(ValidName(name));
            if (file is null) return PaletteError.NotFound;
            var valid = ValidName(newName);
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

    /// <summary>Deletes a palette file; deleting the active one makes Default active.</summary>
    public PaletteError Delete(string name)
    {
        if (IsDefault(name)) return PaletteError.BadName;
        lock (_gate)
        {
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
            if (IsDefault(name)) { WriteActive(DefaultName); return PaletteError.None; }
            var file = Find(ValidName(name));
            if (file is null) return PaletteError.NotFound;
            WriteActive(Path.GetFileNameWithoutExtension(file));
            return PaletteError.None;
        }
    }

    /// <summary>"Reset to built-in": deletes <c>Default.json</c>.</summary>
    public void ResetDefault()
    {
        lock (_gate) DeleteIfPresent(Find(DefaultName));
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
