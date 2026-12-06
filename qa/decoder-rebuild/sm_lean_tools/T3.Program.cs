// QA T3 (Architect spec 2026-12-06-1256 section 1.5 T3 / section 10): re-encode every ';' row of the night's WSJT-X log from message.h's field layout (QA's own builder),
// synthesise one clean signal per row, decode it with the NEW build (shim 20260089) and compare. Non-hash tokens must be byte-identical (bar 212/212); the hash field is
// compared by form only. HK-037: the log is read here; output is counts and token POSITIONS only, never text.
namespace T3;

using OpenWSFZ.Ft8.Tests;

internal static class Program
{
    const ulong Ntokens = 2063592UL, Max22 = 4194304UL;
    static void Put(bool[] b, int start, int count, ulong v) { for (int i = count - 1; i >= 0; i--) { b[start + i] = (v & 1UL) != 0; v >>= 1; } }

    // QA's own standard-call packer from the field table: 6 characters, digit in position 3 (right-aligned), alphabets 37/36/10/27/27/27, plus NTOKENS + MAX22.
    static ulong Pack28(string call)
    {
        if (call == "<...>") return Ntokens + 0x2A5A5UL; /* a 22-bit hash value not in the table */ if (call == "DE") return 0; if (call == "QRZ") return 1; if (call == "CQ") return 2;
        string c = call.Length >= 3 && char.IsAsciiDigit(call[2]) ? call : " " + call; c = c.PadRight(6);
        if (c.Length != 6 || !char.IsAsciiDigit(c[2])) throw new FormatException();
        static ulong A37(char ch) => ch == ' ' ? 0UL : char.IsAsciiDigit(ch) ? (ulong)(ch - '0' + 1) : (ch >= 'A' && ch <= 'Z') ? (ulong)(ch - 'A' + 11) : throw new FormatException();
        static ulong A36(char ch) => char.IsAsciiDigit(ch) ? (ulong)(ch - '0') : (ch >= 'A' && ch <= 'Z') ? (ulong)(ch - 'A' + 10) : throw new FormatException();
        static ulong L27(char ch) => ch == ' ' ? 0UL : (ch >= 'A' && ch <= 'Z') ? (ulong)(ch - 'A' + 1) : throw new FormatException();
        ulong n = A37(c[0]); n = n * 36 + A36(c[1]); n = n * 10 + (ulong)(c[2] - '0'); n = n * 27 + L27(c[3]); n = n * 27 + L27(c[4]); n = n * 27 + L27(c[5]);
        return Ntokens + Max22 + n;
    }

    static bool[]? Build(string[] t)
    {
        var bits = new bool[77];
        try
        {
            if (t.Length == 5 && t[1] == "RR73;")            // 0.1: call1 RR73; call2 <hash> report
            {
                Put(bits, 0, 28, Pack28(t[0])); Put(bits, 28, 28, Pack28(t[2]));
                Put(bits, 56, 10, 0); int rpt = int.Parse(t[4]); if (rpt % 2 != 0 || rpt < -30 || rpt > 32) return null;
                Put(bits, 66, 5, (ulong)((rpt + 30) / 2)); Put(bits, 71, 3, 1); Put(bits, 74, 3, 0); return bits;
            }
            int f = t[0] == "TU;" ? 1 : 0; bool r = t.Length - f == 5;       // 3: [TU;] call1 call2 [R] RST serial
            if (t.Length - f is not (4 or 5)) return null;
            string rst = t[^2], ser = t[^1]; if (rst.Length != 3 || rst[0] != '5' || rst[2] != '9' || ser.Length != 4 || !ser.All(char.IsAsciiDigit)) return null;
            if (r && t[f + 2] != "R") return null;
            Put(bits, 0, 1, (ulong)f); Put(bits, 1, 28, Pack28(t[f])); Put(bits, 29, 28, Pack28(t[f + 1]));
            Put(bits, 57, 1, r ? 1UL : 0UL); Put(bits, 58, 3, (ulong)(rst[1] - '2')); Put(bits, 61, 13, ulong.Parse(ser)); Put(bits, 74, 3, 3); return bits;
        }
        catch { return null; }
    }

    static string Kind(string tok) => !tok.StartsWith('<') ? "none" : tok == "<...>" ? "unresolved" : "bracketed";

    public static int Main(string[] args)
    {
        int n = 0, notEncodable = 0, noDecode = 0, tokenMismatch = 0, exact = 0; var forms = new Dictionary<string, int>(); var mism = new Dictionary<string, int>();
        foreach (var line in File.ReadLines(args[0]))
        {
            var tok = line.Split(' ', StringSplitOptions.RemoveEmptyEntries); if (tok.Length < 9) continue;
            var t = tok[7..]; if (!t.Any(x => x.EndsWith(';'))) continue;
            n++;
            var bits = Build(t); if (bits is null) { notEncodable++; continue; }
            var by = new byte[77]; for (int i = 0; i < 77; i++) by[i] = bits[i] ? (byte)1 : (byte)0;
            var pcm = TestFt8Encoder.SymbolsToPcm(TestFt8Encoder.BitsToSymbols(TestFt8Encoder.LdpcEncode(TestFt8Encoder.AppendCrc14(by))), 1500.0);
            var res = LeanDecode.All(pcm);
            if (res.Length != 1) { noDecode++; continue; }
            var o = res[0].Message.TrimEnd().Split(' ');
            bool same = o.Length == t.Length; string pos = "";
            for (int i = 0; same && i < t.Length; i++)
                if (!(o[i].StartsWith('<') && t[i].StartsWith('<')) && o[i] != t[i]) { same = false; pos = "token" + i; }
            if (!same) { tokenMismatch++; mism[pos == "" ? "length" : pos] = mism.GetValueOrDefault(pos == "" ? "length" : pos) + 1; continue; }
            exact++;
            for (int i = 0; i < t.Length; i++) if (t[i].StartsWith('<')) { var k = $"ours={Kind(o[i])} theirs={Kind(t[i])}"; forms[k] = forms.GetValueOrDefault(k) + 1; }
        }
        Console.WriteLine($"rows={n} exact_nonhash_tokens={exact} not_encodable={notEncodable} no_single_decode={noDecode} token_mismatch={tokenMismatch} {string.Join(",", mism.Select(k => k.Key + ":" + k.Value))}");
        Console.WriteLine("hash_form: " + string.Join("; ", forms.Select(k => k.Key + "=" + k.Value)));
        return 0;
    }
}
