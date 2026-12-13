// OSD-CC helper (spec 2026-12-12-1755). Desk only; built in _qa-scratch against the source tree of 4efef424.
// plausible <in: index TAB text> <out: index TAB 0/1> <grammar.json>        : the product's Ft8Decoder.IsPlausibleMessage
// calls     <in: one token per line> <out: index TAB parsed TAB region> <grammar.json> <regions.json (a copy)>
// HK-037: texts and tokens are read and dropped here; only indexes and 0/1 are written, only counts are printed.
using System.Reflection;
using System.Text.Json;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Daemon;
using OpenWSFZ.Ft8;

var grammar = new FileGrammar(JsonSerializer.Deserialize<CallsignGrammarConfig>(File.ReadAllText(args[3]), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!);
int n = 0;
using var w = new StreamWriter(args[2]);
if (args[0] == "plausible")
{
    var mi = typeof(Ft8Decoder).GetMethod("IsPlausibleMessage", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
             ?? throw new InvalidOperationException("IsPlausibleMessage not found");
    foreach (var line in File.ReadLines(args[1]))
    {
        var tab = line.IndexOf('\t');
        if (tab < 0) continue;
        var ok = (bool)mi.Invoke(null, new object?[] { line[(tab + 1)..], grammar })!;
        w.WriteLine($"{line[..tab]}\t{(ok ? 1 : 0)}");
        n++;
    }
}
else
{
    var regions = new CallsignRegionStore(args[4]);
    await regions.LoadAsync();
    var calls = File.ReadAllLines(args[1]);
    for (int i = 0; i < calls.Length; i++)
    {
        if (calls[i].Length == 0) continue;
        bool parsed = Ft8Decoder.IsParsedCallsign(calls[i], grammar);
        bool region = regions.TryGetRegion(Ft8Decoder.BaseCallsign(calls[i], grammar)) is not null;
        w.WriteLine($"{i}\t{(parsed ? 1 : 0)}\t{(region ? 1 : 0)}");
        n++;
    }
}
Console.WriteLine($"rows={n}");

sealed class FileGrammar(CallsignGrammarConfig c) : ICallsignGrammarStore { public CallsignGrammarConfig Current => c; }
