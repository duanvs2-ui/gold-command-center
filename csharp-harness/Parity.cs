// Parity dump: writes the C# engine's results bar by bar so the TypeScript port can be checked against it.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using FxIntel.GoldCommand;

static class Parity
{
    static readonly CultureInfo IC = CultureInfo.InvariantCulture;
    static string N(double v) { return double.IsNaN(v) ? "null" : double.IsInfinity(v) ? "null" : v.ToString("R", IC); }
    static string S(string s) { return "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""; }
    static string Tf(TfReport r)
    {
        if (r.C == null) return "null";
        var c = r.C;
        var setups = string.Join(",", r.Setups.Select(s => "{\"code\":" + S(s.Code.ToString()) + ",\"dir\":" + s.Dir + ",\"state\":" + (int)s.State + ",\"entry\":" + N(s.Entry) + ",\"stop\":" + N(s.Stop) + ",\"target\":" + N(s.Target) + ",\"netr\":" + N(s.NetR) + ",\"checks\":\"" + string.Concat(s.Checks.Select(k => k.Pass ? "1" : "0")) + "\"}"));
        return "{\"rg\":" + (int)c.Rg.R + ",\"thi\":" + N(c.Th.Index) + ",\"st\":" + N(c.Th.St) + ",\"lt\":" + N(c.Th.Lt) + ",\"state\":" + c.S.State + ",\"dir\":" + N(c.Dir) + ",\"gb\":[" + r.GateBuy.ScoreX + "," + r.GateBuy.ScoreUp + "," + (r.GateBuy.Pass ? 1 : 0) + "," + (r.GateBuy.BackOk ? 1 : 0) + "],\"gs\":[" + r.GateSell.ScoreX + "," + r.GateSell.ScoreUp + "," + (r.GateSell.Pass ? 1 : 0) + "," + (r.GateSell.BackOk ? 1 : 0) + "],\"rev\":" + S(r.Rev.Level) + ",\"lean\":" + r.Lean + ",\"best\":" + S(r.Best == null ? "" : r.Best.Code + "" + r.Best.Dir + (int)r.Best.State) + ",\"setups\":[" + setups + "]}";
    }
    public static void Run(Book b, Func<DateTime, double, MacroData> macroAt, Dictionary<string, DailySeries> all)
    {
        var m15 = b.M15.S; int step = 7;
        using (var w = new StreamWriter("/home/claude/gccweb/test/parity_cs.jsonl"))
        {
            for (int i = 3000; i < m15.N - 1; i += step)
            {
                var closeT = m15.CloseTime(i); int i1 = b.H1.S.LastClosedAt(closeT);
                var mn = new MarketNow { NowUtc = closeT, LastTickUtc = closeT, Bid = m15.C[i] - 0.175, Ask = m15.C[i] + 0.175, SpreadMedian = 0.35, CalendarOk = true, MarketOpen = true,
                    Spec = new SymbolSpec { PipSize = 0.01, PipValue = 0.01, LotSize = 100, VolMin = 1, VolStep = 1, ManualCommissionPerLotRoundTrip = 0 },
                    Acct = new AccountState { Equity = 10000, Balance = 10000 } };
                bool withMacro = (i / step) % 25 == 0; if (withMacro) mn.Macro = macroAt(closeT, m15.C[i]);
                var a = Analyst.TfAt(b, FxIntel.GoldCommand.Tf.M15, i, mn); var h = Analyst.TfAt(b, FxIntel.GoldCommand.Tf.H1, i1, mn);
                var rep = Analyst.Analyze(b, mn, i, i1);
                string facs = withMacro ? "[" + string.Join(",", rep.Factors.Select(f => "{\"n\":" + S(f.Name) + ",\"s\":" + (int)f.Status + ",\"i\":" + f.Implied + "}")) + "]" : "null";
                w.WriteLine("{\"i\":" + i + ",\"i1\":" + i1 + ",\"t\":" + S(m15.T[i].ToString("yyyy-MM-ddTHH:mm:ssZ", IC)) + ",\"macro\":" + (withMacro ? 1 : 0) + ",\"m15\":" + Tf(a) + ",\"h1\":" + Tf(h) +
                    ",\"status\":" + (int)rep.Status + ",\"dirr\":" + rep.Dir + ",\"score\":" + (rep.Score != null ? N(rep.Score.Total) : "null") + ",\"chosen\":" + S(rep.Chosen == null ? "" : rep.Chosen.Tf + ":" + rep.Chosen.Code + rep.Chosen.Dir) + ",\"events\":" + rep.Events.Count + ",\"facs\":" + facs + "}");
            }
        }
        // macro inputs for the TS side
        using (var w = new StreamWriter("/home/claude/gccweb/test/macro_series.json"))
        {
            w.Write("{" + string.Join(",", all.Select(kv => S(kv.Key) + ":{\"fresh\":" + (int)kv.Value.Fresh + ",\"d\":[" + string.Join(",", kv.Value.V.Keys.Select(k => S(k.ToString("yyyy-MM-dd", IC)))) + "],\"v\":[" + string.Join(",", kv.Value.V.Values.Select(N)) + "]}")) + "}");
        }
        Console.WriteLine("parity dump written");
    }
}
