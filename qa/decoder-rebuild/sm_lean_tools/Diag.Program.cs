// Diagnostic (HK-037): for each REJECTED text, classify why its plain call token is shape-invalid: not parseable, too long, or a reserved-prefix exclusion. Prints counts only.
using System.Reflection;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Ft8;
var t = typeof(Ft8Decoder); var F = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
var parse = t.GetMethod("TryParseCallsignShape", F)!; var find = t.GetMethod("FindExclusion", F)!;
var cfg = CallsignGrammarConfig.BuiltInDefault;
var rej = File.ReadAllLines(args[1]).Select(l => l.Split('\t')).Where(a => a[1] == "0").Select(a => int.Parse(a[0])).ToHashSet();
var c = new Dictionary<string, int>(); var prefixes = new HashSet<string>();
foreach (var l in File.ReadLines(args[0]))
{
    var tab = l.IndexOf('\t'); if (!rej.Contains(int.Parse(l[..tab]))) continue;
    foreach (var tok in l[(tab + 1)..].Split(' '))
    {
        if (tok.StartsWith('<') || tok.Length <= 3 || tok == "RR73") continue;
        var inv = (bool)t.GetMethod("IsCallsignShapeInvalid", F)!.Invoke(null, new object?[] { tok, null })!;
        if (!inv) continue;
        var pa = new object?[] { tok.Split('/')[0], cfg, null };
        bool ok = (bool)parse.Invoke(null, pa)!;
        string why = tok.Length > cfg.TotalLengthMax ? "too-long" : !ok ? "unparseable" : (find.Invoke(null, new object?[] { cfg, (string)pa[2]! }) is not null ? "reserved-prefix-exclusion" : "other");
        c[why] = c.GetValueOrDefault(why) + 1; if (why.StartsWith("reserved")) prefixes.Add((string)pa[2]!);
    }
}
Console.WriteLine(string.Join(", ", c.Select(k => $"{k.Key}={k.Value}")) + $"; distinct excluded prefixes={prefixes.Count}");
