// Gold Command Center - offline backtest harness. Uses the SAME engine files as the cTrader plugin (engine/*.cs).
// Data: FP Markets M15 bars exported from cTrader (UTC), 2022-05 to 2026-12. Higher time frames are built from M15.
// Rules: signal on a CLOSED bar -> the full Analyst decision must be BUY/SELL SETUP CONFIRMED -> entry at the NEXT bar's open
// (+ half spread + slippage), only if still within 0.5 ATR of the signal close. One gold position at a time (playbook p.9).
// Exits: hard stop, target, reversal 4-bar progress rule, New York close liquidation. Same-bar stop and target = stop (pessimistic).
// Costs: FP gold spread ~$0.35 round trip (exported average) + $0.10 slippage per side assumption. No historical news calendar or
// yields are available offline, so those requirements are switched off here and labelled - results are a TECHNICAL+intermarket test.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using FxIntel.GoldCommand;

static class Backtest
{
    static readonly CultureInfo IC = CultureInfo.InvariantCulture;
    const string Dir = "/mnt/user-data/uploads/cAlgo/Data/cBots/FxIntel Data Export/";
    const double Spread = 0.35, Slip = 0.10;

    public static Ser LoadM15(string sym)
    {
        var lines = File.ReadAllLines(Dir + sym + "_M15.csv").Skip(1).Where(l => l.Length > 10).ToList();
        var s = new Ser(lines.Count, TimeSpan.FromMinutes(15), sym);
        for (int i = 0; i < lines.Count; i++)
        {
            var f = lines[i].Split(',');
            s.T[i] = DateTime.SpecifyKind(DateTime.ParseExact(f[0], "yyyy-MM-dd HH:mm", IC), DateTimeKind.Utc);
            s.O[i] = double.Parse(f[1], IC); s.H[i] = double.Parse(f[2], IC); s.L[i] = double.Parse(f[3], IC); s.C[i] = double.Parse(f[4], IC); s.V[i] = double.Parse(f[5], IC);
        }
        return s;
    }
    static DailySeries Daily(Ser m15, string name, Freshness fr) { var d = new DailySeries { Name = name, Fresh = fr }; for (int i = 0; i < m15.N; i++) d.V[m15.T[i].Date] = m15.C[i]; return d; }
    static DailySeries Cut(DailySeries s, DateTime now, double today)
    {
        if (s == null) return null; var r = new DailySeries { Name = s.Name, Fresh = s.Fresh };
        foreach (var kv in s.V) { if (kv.Key >= now.Date) break; r.V[kv.Key] = kv.Value; }
        if (MathX.Ok(today)) r.V[now.Date] = today; return r;
    }

    public sealed class Trade { public string Tf, Code, Session, ExitWhy; public int Dir; public DateTime In, Out; public double Entry, Stop, Target, R, Score; }

    static Book _b; static Ser _m15; static Dictionary<string, Ser> _x = new Dictionary<string, Ser>();
    static DailySeries _gold, _dxy, _silver, _spx, _geur, _gjpy, _nem;

    public static void Main(string[] args) { if (args.Length > 0 && args[0] == "scen") { Scenarios.Run(); return; } Run2(args); }
    static void Run2(string[] args)
    {
        string mode = args.Length > 0 ? args[0] : "run";
        _m15 = LoadM15("XAUUSD");
        var P = new Settings { RequireNewsCalendar = false, RequireYields = false };
        _b = Build(_m15, P);
        if (mode == "dump") { Dump(); return; }
        if (mode == "lookahead") { LookAhead(P); return; }
        foreach (var s in new[] { "XAGUSD", "US500", "EURUSD", "USDJPY", "GBPUSD", "USDCAD", "USDCHF" }) _x[s] = LoadM15(s);
        _gold = Daily(_m15, "Gold", Freshness.RealTime); _silver = Daily(_x["XAGUSD"], "Silver", Freshness.RealTime); _spx = Daily(_x["US500"], "S&P 500", Freshness.RealTime);
        _dxy = new DailySeries { Name = "DXY", Fresh = Freshness.RealTime }; var eur = Daily(_x["EURUSD"], "", Freshness.RealTime); var jpy = Daily(_x["USDJPY"], "", Freshness.RealTime);
        var gbp = Daily(_x["GBPUSD"], "", Freshness.RealTime); var cad = Daily(_x["USDCAD"], "", Freshness.RealTime); var chf = Daily(_x["USDCHF"], "", Freshness.RealTime);
        foreach (var d in eur.V.Keys) { double e = eur.At(d), j = jpy.At(d), g = gbp.At(d), c = cad.At(d), h = chf.At(d); if (MathX.Ok(e + j + g + c + h)) _dxy.V[d] = 50.14348112 * Math.Pow(e, -0.576) * Math.Pow(j, 0.136) * Math.Pow(g, -0.119) * Math.Pow(c, 0.091) * Math.Pow(h, 0.036); }
        _geur = new DailySeries { Name = "Gold EUR", Fresh = Freshness.RealTime }; _gjpy = new DailySeries { Name = "Gold JPY", Fresh = Freshness.RealTime };
        foreach (var d in _gold.V.Keys) { double e = eur.At(d), j = jpy.At(d); if (MathX.Ok(e)) _geur.V[d] = _gold.V[d] / e; if (MathX.Ok(j)) _gjpy.V[d] = _gold.V[d] * j; }
        _nem = new DailySeries { Name = "Newmont (miner proxy)", Fresh = Freshness.Daily };
        foreach (var l in File.ReadAllLines("/mnt/user-data/uploads/cAlgo/Data/cBots/FxIntel Massive Export/NEM_D1.csv").Skip(1)) { var f = l.Split(','); _nem.V[DateTime.ParseExact(f[0], "yyyy-MM-dd", IC)] = double.Parse(f[4], NumberStyles.Float, IC); }

        if (mode == "parity") { Parity.Run(_b, MacroAt, new Dictionary<string, DailySeries> { { "Gold", _gold }, { "Dxy", _dxy }, { "Silver", _silver }, { "Spx", _spx }, { "GoldEur", _geur }, { "GoldJpy", _gjpy }, { "Miners", _nem } }); return; }
        var variants = new List<Tuple<string, Settings, bool, bool>>();   // name, settings, use macro, use full analyst gate
        variants.Add(Tuple.Create("FULL - plugin defaults (London/New York window, macro + score gate)", P, true, true));
        var allS = P.Clone(); allS.LondonNewYorkOnly = false; variants.Add(Tuple.Create("All sessions (window off)", allS, true, true));
        variants.Add(Tuple.Create("No-macro variant (technical only, score gate)", P, false, true));
        
        foreach (var only in new[] { 'A', 'B', 'C' })
        {
            var q = P.Clone(); q.UseBreakout = only == 'A'; q.UseContinuation = only == 'B'; q.UseReversal = only == 'C';
            variants.Add(Tuple.Create("Only setup " + only + " (macro + score gate)", q, true, true));
        }
        if (mode == "sess")
        {
            variants.Clear();
            var s1 = P.Clone(); s1.LondonNewYorkOnly = true; variants.Add(Tuple.Create("London/New York window only", s1, true, true));
            var s2 = P.Clone(); s2.UseBreakoutM15 = false; variants.Add(Tuple.Create("M15 breakout off", s2, true, true));
            var s3 = P.Clone(); s3.LondonNewYorkOnly = true; s3.UseBreakoutM15 = false; variants.Add(Tuple.Create("London/NY only + M15 breakout off", s3, true, true));
        }
        var all = new List<Tuple<string, List<Trade>>>();
        foreach (var v in variants)
        {
            var tr = Run(v.Item2, v.Item3, v.Item4); all.Add(Tuple.Create(v.Item1, tr));
            Console.WriteLine("\n=== " + v.Item1); Report(tr);
        }
        if (mode == "run") Console.WriteLine("\n=== Benchmark: H1 EMA 20/50 cross, 2x ATR stop, 2R target, NY-close exit"); if (mode == "run") Report(Benchmark());
        // trade log of the FULL variant
        using (var w = new StreamWriter("/home/claude/gcc/harness/trades_" + mode + ".csv"))
        {
            w.WriteLine("tf,setup,dir,session,entry_time_utc,exit_time_utc,entry,stop,target,score,net_R,exit_reason");
            foreach (var t in all[0].Item2) w.WriteLine(string.Join(",", t.Tf, t.Code, t.Dir, t.Session, t.In.ToString("yyyy-MM-dd HH:mm", IC), t.Out.ToString("yyyy-MM-dd HH:mm", IC), t.Entry.ToString("F2", IC), t.Stop.ToString("F2", IC), t.Target.ToString("F2", IC), t.Score.ToString("F1", IC), t.R.ToString("F3", IC), t.ExitWhy));
        }
    }

    public static Book Build(Ser m15, Settings P)
    {
        var h1 = m15.Resample(TimeSpan.FromHours(1), "H1"); var h4 = m15.Resample(TimeSpan.FromHours(4), "H4"); var d1 = m15.Resample(TimeSpan.FromDays(1), "D1", 22);
        return new Book { M15 = new Ind(m15, P), H1 = new Ind(h1, P), H4 = new Ind(h4, P), D1 = new Ind(d1, P), P = P };
    }

    static MacroData MacroAt(DateTime now, double goldNow)
    {
        return new MacroData
        {
            NowUtc = now, Gold = Cut(_gold, now, goldNow), Dxy = Cut(_dxy, now, double.NaN), Silver = Cut(_silver, now, double.NaN), Spx = Cut(_spx, now, double.NaN),
            GoldEur = Cut(_geur, now, double.NaN), GoldJpy = Cut(_gjpy, now, double.NaN), Miners = Cut(_nem, now, double.NaN)
        };
    }

    // ------------------------------------------------------------------ simulation
    static List<Trade> Run(Settings P, bool macro, bool fullGate)
    {
        var b = new Book { M15 = _b.M15, H1 = _b.H1, H4 = _b.H4, D1 = _b.D1, P = P };
        var trades = new List<Trade>(); var m15 = _b.M15.S; DateTime busyUntil = DateTime.MinValue;
        int h1Last = -1;
        for (int i = 300; i < m15.N - 1; i++)
        {
            var closeT = m15.CloseTime(i); if (m15.T[i + 1] < closeT) continue;
            if (m15.T[i + 1] < busyUntil) continue;
            int i1 = b.H1.S.LastClosedAt(closeT); if (i1 < 250) continue;
            bool newH1 = i1 != h1Last; h1Last = i1;
            var mn = new MarketNow { NowUtc = closeT, LastTickUtc = closeT, Bid = m15.C[i] - Spread / 2, Ask = m15.C[i] + Spread / 2, SpreadMedian = Spread, CalendarOk = false, CalendarStatus = "no historical calendar offline", MarketOpen = true };
            mn.Spec = new SymbolSpec { PipSize = 0.01, PipValue = 0.01, LotSize = 100, VolMin = 1, VolStep = 1, ManualCommissionPerLotRoundTrip = 0 };
            // cheap pre-check: any confirmed setup on M15 (every bar) or H1 (when an H1 bar just closed)?
            var cand = new List<Tuple<Tf, Setup>>();
            var r15 = Analyst.TfAt(b, Tf.M15, i, mn); foreach (var s in r15.Setups.Where(s => s.State == SetupState.Confirmed)) cand.Add(Tuple.Create(Tf.M15, s));
            if (newH1) { var r1 = Analyst.TfAt(b, Tf.H1, i1, mn); foreach (var s in r1.Setups.Where(s => s.State == SetupState.Confirmed)) cand.Add(Tuple.Create(Tf.H1, s)); }
            if (cand.Count == 0) continue;
            Setup pick = null; double score = double.NaN;
            if (fullGate)
            {
                if (macro) mn.Macro = MacroAt(closeT, m15.C[i]);
                var rep = Analyst.Analyze(b, mn, i, i1);
                if (rep.Status != Status.BuyConfirmed && rep.Status != Status.SellConfirmed) continue;
                // the analyst may choose an H1 setup that is not fresh on this bar: only take setups whose signal bar just closed
                pick = rep.Chosen; score = rep.Score.Total;
                bool fresh = pick != null && (pick.Tf == Tf.M15 ? pick.Index == i : newH1 && pick.Index == i1);
                if (!fresh) continue;
            }
            else
            {
                if (Analyst.SessionBlock(closeT) != null) continue;
                pick = cand.OrderByDescending(z => z.Item2.NetR).First().Item2;
            }
            var t = Simulate(pick, i, P, closeT); if (t == null) continue;
            t.Score = score; trades.Add(t); busyUntil = t.Out;
        }
        return trades;
    }

    static Trade Simulate(Setup s, int i, Settings P, DateTime signalClose)
    {
        var m = _b.M15.S; int d = s.Dir; int e = i + 1;
        double entry = m.O[e] + d * (Spread / 2 + Slip);
        if (d * (m.O[e] - s.MaxEntry) > 0 || d * (m.O[e] - s.Stop) <= 0) return null;            // gapped past the entry limit or the stop
        double risk = Math.Abs(entry - s.Stop); if (risk <= 0) return null;
        // recompute the target from the actual fill (2R trend; C keeps its structural/1.5R target)
        double target = s.Reversal ? s.Target : entry + d * P.TrendTargetR * risk;
        var close = Analyst.NyClose(m.T[e]);
        int barsTf = s.Tf == Tf.M15 ? 1 : 4; int progressDeadline = s.ProgressBars > 0 ? e + s.ProgressBars * barsTf : int.MaxValue;
        var t = new Trade { Tf = s.Tf.ToString(), Code = s.Code.ToString(), Dir = d, In = m.T[e], Entry = entry, Stop = s.Stop, Target = target, Session = Sessions.Of(m.T[e]) };
        for (int k = e; k < m.N; k++)
        {
            if (m.T[k] >= close) { Exit(t, m.O[k], m.T[k], "session end", risk); return t; }
            bool hitS = d > 0 ? m.L[k] <= s.Stop : m.H[k] >= s.Stop, hitT = d > 0 ? m.H[k] >= target : m.L[k] <= target;
            if (hitS) { double px = d > 0 ? Math.Min(s.Stop, m.O[k]) : Math.Max(s.Stop, m.O[k]); Exit(t, px, m.T[k], "stop", risk); return t; }
            if (hitT) { Exit(t, target, m.T[k], "target", risk); return t; }
            if (k + 1 == progressDeadline && d * (m.C[k] - entry) < 0.25 * risk) { Exit(t, m.C[k], m.T[k] + m.Len, "no progress", risk); return t; }
        }
        return null;
    }
    static void Exit(Trade t, double px, DateTime when, string why, double risk)
    {
        double exitPx = px - t.Dir * (Spread / 2 + Slip);                 // pay the other half-spread and slippage on the way out
        t.Out = when; t.ExitWhy = why; t.R = t.Dir * (exitPx - t.Entry) / risk;
    }

    static List<Trade> Benchmark()
    {
        var h = _b.H1; var tr = new List<Trade>(); var m = _b.M15.S; DateTime busy = DateTime.MinValue;
        for (int j = 250; j < h.S.N - 1; j++)
        {
            int d = h.E20[j] > h.E50[j] && h.E20[j - 1] <= h.E50[j - 1] ? 1 : h.E20[j] < h.E50[j] && h.E20[j - 1] >= h.E50[j - 1] ? -1 : 0; if (d == 0) continue;
            var ct = h.S.CloseTime(j); if (ct < busy || Analyst.SessionBlock(ct) != null) continue;
            int i = m.LastClosedAt(ct); if (i < 0 || i + 1 >= m.N) continue;
            var s = new Setup { Dir = d, Tf = Tf.H1, Code = 'X', Entry = h.S.C[j], Stop = h.S.C[j] - d * 2 * h.Atr[j], MaxEntry = h.S.C[j] + d * 1e9 };
            var t = Simulate(s, i, new Settings(), ct); if (t == null) continue; tr.Add(t); busy = t.Out;
        }
        return tr;
    }

    // ------------------------------------------------------------------ reporting
    static void Report(List<Trade> tr)
    {
        if (tr.Count == 0) { Console.WriteLine("no trades"); return; }
        Line("ALL", tr);
        foreach (var p in new[] { Tuple.Create("dev 2022-05..2024-12", new DateTime(2022, 1, 1), new DateTime(2025, 1, 1)), Tuple.Create("hold-out 2025-01..2026-12", new DateTime(2025, 1, 1), new DateTime(2027, 1, 1)) })
            Line(p.Item1, tr.Where(t => t.In >= p.Item2 && t.In < p.Item3).ToList());
        foreach (var y in tr.Select(t => t.In.Year).Distinct().OrderBy(y => y)) Line("  " + y, tr.Where(t => t.In.Year == y).ToList());
        foreach (var g in tr.GroupBy(t => t.Tf + " " + t.Code).OrderBy(g => g.Key)) Line("  setup " + g.Key, g.ToList());
        foreach (var g in tr.GroupBy(t => t.Dir > 0 ? "long" : "short")) Line("  " + g.Key, g.ToList());
        foreach (var g in tr.GroupBy(t => t.Session).OrderBy(g => g.Key)) Line("  " + g.Key, g.ToList());
        Console.WriteLine("  exits: " + string.Join(", ", tr.GroupBy(t => t.ExitWhy).Select(g => g.Key + " " + g.Count())));
    }
    static void Line(string name, List<Trade> t)
    {
        if (t.Count == 0) { Console.WriteLine(string.Format("{0,-28} no trades", name)); return; }
        double sum = t.Sum(x => x.R), gw = t.Where(x => x.R > 0).Sum(x => x.R), gl = -t.Where(x => x.R < 0).Sum(x => x.R);
        double eq = 0, peak = 0, dd = 0; int streak = 0, maxStreak = 0;
        foreach (var x in t) { eq += x.R; peak = Math.Max(peak, eq); dd = Math.Max(dd, peak - eq); streak = x.R < 0 ? streak + 1 : 0; maxStreak = Math.Max(maxStreak, streak); }
        var wins = t.Where(x => x.R > 0).ToList(); var losses = t.Where(x => x.R <= 0).ToList();
        Console.WriteLine(string.Format(IC, "{0,-28} n={1,4} win {2,5:0.0}%  exp {3,6:+0.000;-0.000}R  total {4,7:+0.0;-0.0}R  PF {5,5:0.00}  maxDD {6,5:0.0}R  avgW {7:0.00} avgL {8:0.00}  lose-streak {9}",
            name, t.Count, 100.0 * wins.Count / t.Count, sum / t.Count, sum, gl > 0 ? gw / gl : double.PositiveInfinity, dd, wins.Count > 0 ? wins.Average(x => x.R) : 0, losses.Count > 0 ? losses.Average(x => x.R) : 0, maxStreak));
    }

    // ------------------------------------------------------------------ validation helpers
    static void Dump()
    {
        var x = _b.H1; using (var w = new StreamWriter("/home/claude/gcc/harness/h1_ind.csv"))
        {
            w.WriteLine("time,open,high,low,close,e20,e50,e100,atr,adx,pdi,mdi,rsi,roc14,bbmid,bbup,bblo,bbw,bbwmed,hin,lon,hv20,er20");
            for (int i = 0; i < x.S.N; i++) w.WriteLine(string.Join(",", new object[] { x.S.T[i].ToString("yyyy-MM-dd HH:mm", IC), x.S.O[i], x.S.H[i], x.S.L[i], x.S.C[i], x.E20[i], x.E50[i], x.E100[i], x.Atr[i], x.Adx[i], x.Pdi[i], x.Mdi[i], x.Rsi[i], x.RocF[i], x.BbMid[i], x.BbUp[i], x.BbLo[i], x.BbW[i], x.BbWMed[i], x.HiN[i], x.LoN[i], x.Hv20[i], x.Er20[i] }.Select(o => o is double ? ((double)o).ToString("R", IC) : o.ToString())));
        }
        using (var w = new StreamWriter("/home/claude/gcc/harness/h1_swings.csv")) { w.WriteLine("index,confirm,high,price"); foreach (var s in x.Swings) w.WriteLine(s.Index + "," + s.Confirm + "," + (s.High ? 1 : 0) + "," + s.Price.ToString("R", IC)); }
        Console.WriteLine("dumped " + x.S.N + " H1 bars");
    }

    /// <summary>No-look-ahead / no-repaint proof: the analysis at bar i computed on the FULL history must equal the analysis computed
    /// on history truncated right after bar i (future bars removed). Checked at many random bars on M15 and H1.</summary>
    static void LookAhead(Settings P)
    {
        var rnd = new Random(7); int checks = 0, diffs = 0;
        var mn = new MarketNow { Bid = 1, Ask = 1.0001, LastTickUtc = DateTime.MaxValue };
        for (int n = 0; n < 60; n++)
        {
            int i = 2000 + rnd.Next(_m15.N - 2100);
            var cut = _m15.Take(i + 1); var bc = Build(cut, P);
            foreach (var tf in new[] { Tf.M15, Tf.H1 })
            {
                int iFull = tf == Tf.M15 ? i : _b.H1.S.LastClosedAt(_m15.CloseTime(i)), iCut = tf == Tf.M15 ? i : bc.H1.S.LastClosedAt(cut.CloseTime(i));
                mn.NowUtc = _m15.CloseTime(i);
                var a = Analyst.TfAt(_b, tf, iFull, mn); var c = Analyst.TfAt(bc, tf, iCut, mn);
                string fa = Sig(a), fc = Sig(c); checks++;
                if (fa != fc) { diffs++; if (diffs <= 5) Console.WriteLine("DIFF at " + _m15.T[i] + " " + tf + "\n full: " + fa + "\n cut:  " + fc); }
            }
        }
        Console.WriteLine(string.Format("look-ahead check: {0} comparisons, {1} differences", checks, diffs));
    }
    static string Sig(TfReport r)
    {
        return r.C.Rg.R + "|" + r.C.Th.Index.ToString("0.###") + "|" + r.C.S.State + "|" + r.GateBuy.ScoreX + r.GateBuy.ScoreUp + r.GateSell.ScoreX + r.GateSell.ScoreUp + "|" +
               string.Join(";", r.Setups.Select(s => s.Code + "" + s.Dir + s.State + ":" + s.Entry.ToString("0.###") + "/" + s.Stop.ToString("0.###") + "/" + s.Target.ToString("0.###"))) + "|" + r.Rev.Level;
    }
}
