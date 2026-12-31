// Gold Command Center - fundamental, intermarket and positioning evaluation.
// Every factor says what it implies for gold, how fresh it is, and whether the usual relationship is actually holding now
// (rolling correlation). Nothing is invented: a missing or stale series is shown as Unavailable/Stale, never filled in.
using System;
using System.Collections.Generic;
using System.Linq;

namespace FxIntel.GoldCommand
{
    public enum FactorStatus { Supportive, Contradictory, Neutral, Unavailable, Stale }
    public enum Freshness { RealTime, Daily, Weekly }

    /// <summary>A daily (or weekly) series by date. Values are levels (prices, yields in %, positions).</summary>
    public sealed class DailySeries
    {
        public string Name; public Freshness Fresh; public SortedDictionary<DateTime, double> V = new SortedDictionary<DateTime, double>();
        public DateTime Last { get { return V.Count == 0 ? DateTime.MinValue : V.Keys.Last(); } }
        public double At(DateTime d) { double v; return V.TryGetValue(d.Date, out v) ? v : double.NaN; }
        public double LastValue { get { return V.Count == 0 ? double.NaN : V.Values.Last(); } }
        /// <summary>Value 'back' observations before the last one.</summary>
        public double Back(int back) { int n = V.Count; return n > back ? V.Values.ElementAt(n - 1 - back) : double.NaN; }
    }

    public sealed class Factor
    {
        public string Name, Group, Text, Relation; public FactorStatus Status; public Freshness Fresh; public bool Essential; public DateTime AsOf; public int Implied;
        public string StatusText { get { return Status == FactorStatus.Supportive ? "Supportive" : Status == FactorStatus.Contradictory ? "Contradictory" : Status == FactorStatus.Neutral ? "Neutral" : Status == FactorStatus.Stale ? "Stale" : "Unavailable"; } }
        public string FreshText { get { return Fresh == Freshness.RealTime ? "live (broker)" : Fresh == Freshness.Daily ? "daily" : "weekly"; } }
    }

    public sealed class MacroData
    {
        public DailySeries Gold, Dxy, Silver, Spx, Oil, Copper, GoldEur, GoldJpy, GoldZar;          // broker prices (daily closes incl. today so far)
        public DailySeries Y2, Y10, Y3m, Breakeven10, Miners, Gld, GldVolume;                        // Massive (daily)
        public DailySeries CotNetSpec, CotOi;                                                         // CFTC (weekly)
        public DateTime NowUtc;
    }

    public static class Macro
    {
        static double Ret(DailySeries s, int n) { double a = s.LastValue, b = s.Back(n); return MathX.Ok(a) && MathX.Ok(b) && b != 0 ? a / b - 1 : double.NaN; }
        static double Chg(DailySeries s, int n) { double a = s.LastValue, b = s.Back(n); return MathX.Ok(a) && MathX.Ok(b) ? a - b : double.NaN; }
        static bool Has(DailySeries s, int min = 30) { return s != null && s.V.Count >= min; }

        /// <summary>Correlation of daily changes with gold over the last n common days.</summary>
        public static double RollingCorr(DailySeries gold, DailySeries s, int n, bool diffNotReturn)
        {
            if (!Has(gold) || !Has(s)) return double.NaN;
            var days = s.V.Keys.Where(k => gold.V.ContainsKey(k)).OrderBy(k => k).ToList(); if (days.Count < 25) return double.NaN;
            days = days.Skip(Math.Max(0, days.Count - n - 1)).ToList();
            var a = new List<double>(); var b = new List<double>();
            for (int k = 1; k < days.Count; k++)
            {
                double g0 = gold.V[days[k - 1]], g1 = gold.V[days[k]], s0 = s.V[days[k - 1]], s1 = s.V[days[k]];
                a.Add(Math.Log(g1 / g0)); b.Add(diffNotReturn ? s1 - s0 : Math.Log(s1 / s0));
            }
            return MathX.Corr(a, b);
        }

        /// <summary>
        /// Generic factor: 'implied' is the gold direction this factor's recent move points to (expected sign x move).
        /// If the measured 60-day correlation does not have the expected sign (or is weaker than 0.15), the relationship is treated
        /// as not working right now and the factor is Neutral - correlations are not assumed to be permanent.
        /// </summary>
        static Factor Eval(string name, string group, DailySeries s, DailySeries gold, int expected, double move, double noise, bool diff, bool essential, DateTime now, double maxAgeDays, string unit, string relation)
        {
            var f = new Factor { Name = name, Group = group, Essential = essential, Relation = relation, Fresh = s != null ? s.Fresh : Freshness.Daily };
            if (!Has(s, 10)) { f.Status = FactorStatus.Unavailable; f.Text = "no data"; return f; }
            f.AsOf = s.Last;
            if ((now.Date - s.Last.Date).TotalDays > maxAgeDays) { f.Status = FactorStatus.Stale; f.Text = "last value " + s.Last.ToString("dd MMM") + " - too old to use"; return f; }
            double corr = RollingCorr(gold, s, 60, diff);
            int sign = !MathX.Ok(move) || Math.Abs(move) < noise ? 0 : Math.Sign(move);
            int eff = expected != 0 ? expected : (MathX.Ok(corr) && Math.Abs(corr) >= 0.25 ? Math.Sign(corr) : 0);
            bool holding = expected == 0 ? eff != 0 : MathX.Ok(corr) && Math.Sign(corr) == expected && Math.Abs(corr) >= 0.15;
            f.Implied = holding ? sign * eff : 0;
            f.Text = string.Format("{0}{1}, 60-day correlation with gold {2}", move >= 0 ? "+" : "", unit == "%" ? (100 * move).ToString("0.00") + "% over 5 days" : move.ToString("0.00") + unit + " over 5 days", MathX.Ok(corr) ? corr.ToString("+0.00;-0.00") : "n/a");
            if (!holding) f.Text += expected != 0 ? " - the usual " + (expected < 0 ? "inverse" : "positive") + " link is not holding now, so it is ignored" : " - no stable link right now";
            f.Status = FactorStatus.Neutral; return f;
        }

        /// <summary>All factors judged for a trade direction d (+1 buy, -1 sell, 0 = just describe).</summary>
        public static List<Factor> Evaluate(MacroData m, int d, Settings p)
        {
            var L = new List<Factor>(); var now = m.NowUtc;
            Func<DailySeries, double> sd5 = s => { if (!Has(s, 40)) return double.NaN; var v = s.V.Values.ToList(); var r = new List<double>(); for (int k = 5; k < v.Count; k++) r.Add(v[k] / v[k - 5] - 1); var t = r.Skip(Math.Max(0, r.Count - 250)).ToList(); double mu = t.Average(); return Math.Sqrt(t.Sum(x => (x - mu) * (x - mu)) / t.Count); };
            Func<DailySeries, double> sd5d = s => { if (!Has(s, 40)) return double.NaN; var v = s.V.Values.ToList(); var r = new List<double>(); for (int k = 5; k < v.Count; k++) r.Add(v[k] - v[k - 5]); var t = r.Skip(Math.Max(0, r.Count - 250)).ToList(); double mu = t.Average(); return Math.Sqrt(t.Sum(x => (x - mu) * (x - mu)) / t.Count); };
            Func<DailySeries, double> noiseR = s => { double v = sd5(s); return MathX.Ok(v) ? 0.25 * v : 0.002; };
            Func<DailySeries, double> noiseD = s => { double v = sd5d(s); return MathX.Ok(v) ? 0.25 * v : 0.02; };

            L.Add(Eval("US dollar index", "Intermarket", m.Dxy, m.Gold, -1, Has(m.Dxy) ? Ret(m.Dxy, 5) : double.NaN, noiseR(m.Dxy), false, p.RequireDollarIndex, now, 4, "%", "a weaker dollar usually supports gold"));
            L.Add(Eval("Silver", "Intermarket", m.Silver, m.Gold, 1, Has(m.Silver) ? Ret(m.Silver, 5) : double.NaN, noiseR(m.Silver), false, p.RequireSilver, now, 4, "%", "silver confirming the move adds weight"));
            L.Add(Eval("US 2-year yield", "Fundamental", m.Y2, m.Gold, -1, Has(m.Y2) ? Chg(m.Y2, 5) : double.NaN, noiseD(m.Y2), true, p.RequireYields, now, p.MaxYieldAgeDays, " pts", "rising short rates (less easing expected) usually weigh on gold"));
            L.Add(Eval("US 10-year yield", "Fundamental", m.Y10, m.Gold, -1, Has(m.Y10) ? Chg(m.Y10, 5) : double.NaN, noiseD(m.Y10), true, p.RequireYields, now, p.MaxYieldAgeDays, " pts", "higher yields raise the cost of holding gold"));
            // real yield = 10-year nominal minus 10-year breakeven inflation
            DailySeries real = null;
            if (Has(m.Y10) && Has(m.Breakeven10, 5))
            {
                real = new DailySeries { Name = "Real 10-year yield", Fresh = Freshness.Daily };
                foreach (var kv in m.Y10.V) { double be = m.Breakeven10.At(kv.Key); if (MathX.Ok(be)) real.V[kv.Key] = kv.Value - be; }
            }
            var rf = Eval("US real 10-year yield", "Fundamental", real, m.Gold, -1, Has(real, 10) ? Chg(real, 5) : double.NaN, noiseD(real), true, false, now, p.MaxYieldAgeDays + 3, " pts", "falling real yields are gold's classic tailwind");
            if (real == null) rf.Text = "needs 10-year yield and breakeven inflation (Massive)"; L.Add(rf);
            // policy expectations proxy: 2-year minus 3-month bill. Below zero = the market prices rate cuts.
            if (Has(m.Y2) && Has(m.Y3m))
            {
                var f = new Factor { Name = "Fed expectations (2y minus 3m)", Group = "Fundamental", Fresh = Freshness.Daily, AsOf = m.Y2.Last, Relation = "more easing priced = supportive (a proxy, not FedWatch)" };
                double spread = m.Y2.LastValue - m.Y3m.LastValue, spread5 = m.Y2.Back(5) - m.Y3m.Back(5), ch = spread - spread5;
                if ((now.Date - m.Y2.Last.Date).TotalDays > p.MaxYieldAgeDays) { f.Status = FactorStatus.Stale; f.Text = "too old"; }
                else { f.Implied = Math.Abs(ch) < 0.03 ? 0 : -Math.Sign(ch); f.Text = string.Format("{0:+0.00;-0.00} pts ({1}), {2:+0.00;-0.00} over 5 days", spread, spread < 0 ? "cuts priced" : "no cuts priced", ch); }
                L.Add(f);
            }
            else L.Add(new Factor { Name = "Fed expectations (2y minus 3m)", Group = "Fundamental", Status = FactorStatus.Unavailable, Text = "needs Massive yields", Fresh = Freshness.Daily });
            L.Add(Eval("S&P 500", "Intermarket", m.Spx, m.Gold, 0, Has(m.Spx) ? Ret(m.Spx, 5) : double.NaN, noiseR(m.Spx), false, false, now, 4, "%", "risk mood; the link changes sign, so only the measured one is used"));
            L.Add(Eval("Crude oil", "Intermarket", m.Oil, m.Gold, 0, Has(m.Oil) ? Ret(m.Oil, 5) : double.NaN, noiseR(m.Oil), false, false, now, 4, "%", "inflation / commodity mood; measured link only"));
            L.Add(Eval("Copper", "Intermarket", m.Copper, m.Gold, 0, Has(m.Copper) ? Ret(m.Copper, 5) : double.NaN, noiseR(m.Copper), false, false, now, 4, "%", "industrial demand mood; measured link only"));
            L.Add(Eval("Gold miners (GDX)", "Intermarket", m.Miners, m.Gold, 1, Has(m.Miners) ? Ret(m.Miners, 5) : double.NaN, noiseR(m.Miners), false, false, now, 5, "%", "miners leading or lagging gold"));
            // gold in other currencies: confirms broad bullion strength rather than a USD-only move
            foreach (var g in new[] { Tuple.Create("Gold in euros", m.GoldEur), Tuple.Create("Gold in yen", m.GoldJpy), Tuple.Create("Gold in rand", m.GoldZar) })
            {
                var f = new Factor { Name = g.Item1, Group = "Intermarket", Fresh = Freshness.RealTime, Relation = "gold rising in other currencies = broad strength" };
                if (!Has(g.Item2, 10)) { f.Status = FactorStatus.Unavailable; f.Text = "currency pair not available at this broker"; }
                else { double r = Ret(g.Item2, 5); f.AsOf = g.Item2.Last; f.Implied = Math.Abs(r) < noiseR(g.Item2) ? 0 : Math.Sign(r); f.Text = string.Format("{0:+0.00;-0.00}% over 5 days", 100 * r); }
                L.Add(f);
            }
            // ETF flow proxy: GLD dollar volume on up days minus down days (NOT actual creations/redemptions)
            if (Has(m.Gld, 10) && Has(m.GldVolume, 10) && (now.Date - m.Gld.Last.Date).TotalDays <= 5)
            {
                var keys = m.Gld.V.Keys.Where(k => m.GldVolume.V.ContainsKey(k)).OrderBy(k => k).ToList(); keys = keys.Skip(Math.Max(0, keys.Count - 6)).ToList();
                double net = 0, tot = 0; for (int k = 1; k < keys.Count; k++) { double ch = m.Gld.V[keys[k]] - m.Gld.V[keys[k - 1]], dv = m.GldVolume.V[keys[k]] * m.Gld.V[keys[k]]; net += Math.Sign(ch) * dv; tot += dv; }
                double ratio = tot > 0 ? net / tot : 0;
                L.Add(new Factor { Name = "Gold ETF demand (GLD volume proxy)", Group = "Positioning", Fresh = Freshness.Daily, AsOf = m.Gld.Last, Implied = Math.Abs(ratio) < 0.2 ? 0 : Math.Sign(ratio), Text = string.Format("{0:+0%;-0%} of 5-day GLD dollar volume on up days vs down days (proxy, not actual flows)", ratio), Relation = "investment demand" });
            }
            else L.Add(new Factor { Name = "Gold ETF demand (GLD volume proxy)", Group = "Positioning", Status = FactorStatus.Unavailable, Fresh = Freshness.Daily, Text = Has(m.Gld, 10) ? "too old" : "needs Massive (GLD daily bars)" });
            // COT: speculators' net position vs its own 3-year history (crowding) and the weekly change
            if (Has(m.CotNetSpec, 30) && (now.Date - m.CotNetSpec.Last.Date).TotalDays <= 14)
            {
                var hist = m.CotNetSpec.V.Values.Skip(Math.Max(0, m.CotNetSpec.V.Count - 156)).ToList(); double last = hist.Last();
                double pct = 100.0 * hist.Count(v => v < last) / hist.Count, wk = m.CotNetSpec.LastValue - m.CotNetSpec.Back(1);
                var f = new Factor { Name = "COT speculators (COMEX gold)", Group = "Positioning", Fresh = Freshness.Weekly, AsOf = m.CotNetSpec.Last, Relation = "crowded positioning raises reversal risk; weekly, released Fridays for Tuesday" };
                f.Implied = pct >= 90 ? -1 : pct <= 10 ? 1 : Math.Abs(wk) < 3000 ? 0 : Math.Sign(wk);
                f.Text = string.Format("net long {0:N0} contracts, {1:0}th percentile of 3 years{2}, {3:+#,0;-#,0} on the week", last, pct, pct >= 90 ? " (crowded long)" : pct <= 10 ? " (crowded short)" : "", wk);
                L.Add(f);
            }
            else L.Add(new Factor { Name = "COT speculators (COMEX gold)", Group = "Positioning", Status = FactorStatus.Unavailable, Fresh = Freshness.Weekly, Text = "CFTC report not loaded" });
            if (Has(m.CotOi, 10) && Has(m.Gold))
            {
                double oi = m.CotOi.LastValue, oi1 = m.CotOi.Back(1), gch = Ret(m.Gold, 5);
                int imp = Math.Abs(oi - oi1) / Math.Max(1, oi1) < 0.01 ? 0 : (oi > oi1 ? Math.Sign(gch) : 0);
                L.Add(new Factor { Name = "COMEX open interest", Group = "Positioning", Fresh = Freshness.Weekly, AsOf = m.CotOi.Last, Implied = imp, Text = string.Format("{0:N0} contracts ({1:+0.0%;-0.0%} on the week){2}", oi, oi / oi1 - 1, imp != 0 ? " - rising with the price move (confirms it)" : ""), Relation = "rising open interest confirms the move" });
            }
            else L.Add(new Factor { Name = "COMEX open interest", Group = "Positioning", Status = FactorStatus.Unavailable, Fresh = Freshness.Weekly, Text = "CFTC report not loaded" });
            L.Add(new Factor { Name = "COMEX futures volume (daily)", Group = "Positioning", Status = FactorStatus.Unavailable, Fresh = Freshness.Daily, Text = "needs a paid CME data feed - not included" });

            foreach (var f in L)
            {
                if (f.Status == FactorStatus.Unavailable || f.Status == FactorStatus.Stale) continue;
                f.Status = f.Implied == 0 || d == 0 ? FactorStatus.Neutral : f.Implied == d ? FactorStatus.Supportive : FactorStatus.Contradictory;
            }
            return L;
        }

        /// <summary>Net support of a group between -1 and +1 (unavailable factors are left out but reported).</summary>
        public static double Net(IEnumerable<Factor> fs, string group)
        {
            var a = fs.Where(f => f.Group == group && (f.Status == FactorStatus.Supportive || f.Status == FactorStatus.Contradictory || f.Status == FactorStatus.Neutral)).ToList();
            if (a.Count == 0) return double.NaN;
            return (a.Count(f => f.Status == FactorStatus.Supportive) - a.Count(f => f.Status == FactorStatus.Contradictory)) / (double)a.Count;
        }
        public static List<Factor> MissingEssential(IEnumerable<Factor> fs) { return fs.Where(f => f.Essential && (f.Status == FactorStatus.Unavailable || f.Status == FactorStatus.Stale)).ToList(); }
    }
}
