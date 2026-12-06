// STRONG-MISS (lean) part C helper (HK-037): reads <in>.tsv (index TAB text), writes <out>.tsv (index TAB 0/1: 1 = the product's Ft8Decoder.IsPlausibleMessage accepts the text, no grammar store).
// Text is read and dropped inside this process; nothing is printed except the row count. Reflection, as follow-up A of 2026-10-10 did.
using System.Reflection;
using System.Text.Json;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Ft8;


var mi = typeof(Ft8Decoder).GetMethod("IsPlausibleMessage", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
         ?? throw new InvalidOperationException("IsPlausibleMessage not found");
ICallsignGrammarStore? store = null;
if (args.Length > 2)
    store = new FileGrammar(JsonSerializer.Deserialize<CallsignGrammarConfig>(File.ReadAllText(args[2]), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!);
int n = 0;
using var w = new StreamWriter(args[1]);
foreach (var line in File.ReadLines(args[0]))
{
    var tab = line.IndexOf('	');
    if (tab < 0) continue;
    var ok = (bool)mi.Invoke(null, new object?[] { line[(tab + 1)..], store })!;
    w.WriteLine($"{line[..tab]}	{(ok ? 1 : 0)}");
    n++;
}
Console.WriteLine($"rows={n}");

sealed class FileGrammar(CallsignGrammarConfig c) : ICallsignGrammarStore { public CallsignGrammarConfig Current => c; }
