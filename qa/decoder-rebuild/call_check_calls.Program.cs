// CALL-CHECK helper (spec 2026-12-12-1535): for each call token, does it parse with lean's grammar, and does its base call have a region in the daemon's store?
// args: <calls.txt, one token per line> <out.tsv: index parsed region> <callsign-grammar.json> <callsign-regions.json (a copy)>
// HK-037: tokens are read and dropped here; only indexes and 0/1 are written, only the count is printed.
using System.Text.Json;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Daemon;
using OpenWSFZ.Ft8;

var grammar = new FileGrammar(JsonSerializer.Deserialize<CallsignGrammarConfig>(File.ReadAllText(args[2]), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!);
var regions = new CallsignRegionStore(args[3]);
await regions.LoadAsync();
var calls = File.ReadAllLines(args[0]);
int n = 0;
using var w = new StreamWriter(args[1]);
for (int i = 0; i < calls.Length; i++)
{
    if (calls[i].Length == 0) continue;
    bool parsed = Ft8Decoder.IsParsedCallsign(calls[i], grammar);
    bool region = regions.TryGetRegion(Ft8Decoder.BaseCallsign(calls[i], grammar)) is not null;
    w.WriteLine($"{i}\t{(parsed ? 1 : 0)}\t{(region ? 1 : 0)}");
    n++;
}
Console.WriteLine($"calls judged={n}");

sealed class FileGrammar(CallsignGrammarConfig c) : ICallsignGrammarStore { public CallsignGrammarConfig Current => c; }
