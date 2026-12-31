// Gold Command Center - market reading: structure, Trend Health Index (original TIMID-style model), direction,
// regime, divergence, levels, sessions and South African time.
using System;
using System.Collections.Generic;
using System.Linq;

namespace FxIntel.GoldCommand
{
    // ------------------------------------------------------------------ market structure
    public sealed class Structure
    {
        public int State;                 // +1 higher highs and higher lows, -1 lower highs and lower lows, 0 mixed
        public Swing H1, H2, L1, L2;      // previous and latest known swing high / low (H2, L2 newest)
        public bool BrokeUp, BrokeDown;   // a close beyond the latest swing high / low in the last 3 bars (break of structure)
        public string Text;
        public static Structure At(Ind x, int i)
        {
            var s = new Structure(); var hs = x.Known(i, true, 2); var ls = x.Known(i, false, 2);
            if (hs.Count == 2) { s.H1 = hs[0]; s.H2 = hs[1]; } else if (hs.Count == 1) s.H2 = hs[0];
            if (ls.Count == 2) { s.L1 = ls[0]; s.L2 = ls[1]; } else if (ls.Count == 1) s.L2 = ls[0];
            if (s.H1 != null && s.L1 != null)
            {
                bool hh = s.H2.Price > s.H1.Price, hl = s.L2.Price > s.L1.Price, lh = s.H2.Price < s.H1.Price, ll = s.L2.Price < s.L1.Price;
                s.State = hh && hl ? 1 : lh && ll ? -1 : 0;
                s.Text = (hh ? "higher high" : "lower high") + " and " + (hl ? "higher low" : "lower low");
            }
            else s.Text = "not enough swings yet";
            for (int k = Math.Max(1, i - 2); k <= i; k++)
            {
                if (s.H2 != null && x.S.C[k] > s.H2.Price && x.S.C[k - 1] <= s.H2.Price) s.BrokeUp = true;
                if (s.L2 != null && x.S.C[k] < s.L2.Price && x.S.C[k - 1] >= s.L2.Price) s.BrokeDown = true;
            }
            // a close beyond the latest swing changes the picture before the next swing is confirmed
            if (s.L2 != null && x.S.C[i] < s.L2.Price && s.State == 1) { s.State = 0; s.Text += ", but price just closed below the last higher low"; }
            if (s.H2 != null && x.S.C[i] > s.H2.Price && s.State == -1) { s.State = 0; s.Text += ", but price just closed above the last lower high"; }
            return s;
        }
    }

    // ------------------------------------------------------------------ Trend Health Index
    /// <summary>
    /// Original, explainable alternative inspired by Weldon's TIMID matrix (his formula is proprietary and NOT reproduced).
    /// Like TIMID it measures HOW STRONGLY the market trends, not which way. Two ratios between -1 and +1:
    ///   ST (short-term, on the trading time frame) and LT (longer-term, on the next time frame up: H4 for M15, D1 for H1).
    /// Each ratio is the average of four normalised readings, where 0 is the "just trending" threshold:
    ///   ADX vs 20,  efficiency ratio (net move / path) vs 0.30,  EMA separation in ATRs vs 0.5,
    ///   size of the move vs normal volatility (|log return| / (sigma * sqrt n)) vs 1.0.
    /// Headline = 200 x (ST + LT), from -400 to +400, read with Weldon's bands: below 0 no trend, 0-100 emerging,
    /// 100-300 dominant, above 300 extended. A trend-following trade also needs BOTH ratios above zero (his sync rule).
    /// </summary>
    public sealed class TrendHealth
    {
        public double St, Lt, Index; public string Class; public string[] StParts, LtParts;
        public bool InSync { get { return St > 0 && Lt > 0; } }
        public static double Ratio(Ind x, int i, int erLen, double sepFast, double sepSlow, Settings p, out string[] parts)
        {
            parts = new string[0]; if (i < 60 || !MathX.Ok(x.Atr[i]) || x.Atr[i] <= 0) return double.NaN;
            double adx = x.Adx[i], er = erLen == 20 ? x.Er20[i] : x.Er50[i];
            double fast = sepFast == 20 ? x.E20[i] : sepFast == 50 ? x.E50[i] : x.E100[i], slow = sepSlow == 50 ? x.E50[i] : sepSlow == 100 ? x.E100[i] : x.E200[i];
            double sep = Math.Abs(fast - slow) / x.Atr[i];
            int n = erLen; double hv = erLen == 20 ? x.Hv20[i] : x.Hv50[i];
            double z = i >= n && hv > 0 ? Math.Abs(Math.Log(x.S.C[i] / x.S.C[i - n])) / (hv * Math.Sqrt(n)) : double.NaN;
            double a = MathX.Clip((adx - p.AdxTrend) / 20), b = MathX.Clip((er - p.ErTrend) / 0.30), c = MathX.Clip((sep - p.SepTrend) / 1.5), d = MathX.Clip((z - p.ZTrend) / 1.5);
            parts = new[] { string.Format("ADX {0:0}", adx), string.Format("efficiency {0:0.00}", er), string.Format("EMA gap {0:0.0} ATR", sep), string.Format("move {0:0.0}x normal", z) };
            return MathX.Mean(new[] { a, b, c, d });
        }
        public static TrendHealth At(Ind st, int i, Ind lt, int j, Settings p)
        {
            var t = new TrendHealth(); string[] a, b = null;
            t.St = Ratio(st, i, 20, 20, 50, p, out a); t.Lt = j >= 0 ? Ratio(lt, j, 50, 50, 100, p, out b) : double.NaN; t.StParts = a; t.LtParts = b ?? new string[0];
            t.Index = MathX.Ok(t.St) && MathX.Ok(t.Lt) ? Math.Round(200 * (t.St + t.Lt)) : double.NaN;
            t.Class = !MathX.Ok(t.Index) ? "unknown" : t.Index < 0 ? "No trend" : t.Index < 100 ? "Emerging trend" : t.Index <= p.ExtendedThi ? "Dominant trend" : "Extended trend";
            return t;
        }
    }

    // ------------------------------------------------------------------ direction (separate from strength)
    public static class Direction
    {
        /// <summary>-1..+1: EMA 20/50/100 order, price vs EMA 50, market structure and DMI. Each counted once.</summary>
        public static double Of(Ind x, int i, Structure s)
        {
            if (i < 120) return double.NaN;
            double ema = x.E20[i] > x.E50[i] && x.E50[i] > x.E100[i] ? 1 : x.E20[i] < x.E50[i] && x.E50[i] < x.E100[i] ? -1 : 0.5 * Math.Sign(x.E20[i] - x.E50[i]);
            double px = MathX.Clip((x.S.C[i] - x.E50[i]) / (x.Atr[i] * 1.5));
            double dmi = MathX.Clip((x.Pdi[i] - x.Mdi[i]) / 15);
            return 0.35 * ema + 0.2 * px + 0.3 * s.State + 0.15 * dmi;
        }
        public static int Sign(double d, double th = 0.3) { return !MathX.Ok(d) ? 0 : d >= th ? 1 : d <= -th ? -1 : 0; }
        public static string Arrow(int d) { return d > 0 ? "▲" : d < 0 ? "▼" : "◆"; }
        public static string Word(int d) { return d > 0 ? "up" : d < 0 ? "down" : "sideways"; }
        /// <summary>Daily 50/100/200 EMA ladder (Weldon's three-average alignment): +1 up, -1 down, 0 mixed.</summary>
        public static int Ladder(Ind d, int j) { return j < 200 ? 0 : d.E50[j] > d.E100[j] && d.E100[j] > d.E200[j] ? 1 : d.E50[j] < d.E100[j] && d.E100[j] < d.E200[j] ? -1 : 0; }
    }

    // ------------------------------------------------------------------ divergence
    public sealed class Divergence
    {
        public int Dir; public string Text;   // +1 bullish (price lower low, ROC(14) or EMA20-50 higher low), -1 bearish
        public static Divergence At(Ind x, int i, Settings p)
        {
            var d = new Divergence(); var hs = x.Known(i, true, 2); var ls = x.Known(i, false, 2); int hiIdx = -1;
            if (hs.Count == 2 && i - hs[1].Index <= p.DivergenceLookback && hs[1].Price > hs[0].Price && (hs[1].Roc < hs[0].Roc || hs[1].Osc < hs[0].Osc))
            { d.Dir = -1; hiIdx = hs[1].Index; d.Text = string.Format("bearish divergence: higher high {0:F2} but weaker momentum (ROC {1:0.00}% vs {2:0.00}%)", hs[1].Price, hs[1].Roc, hs[0].Roc); }
            if (ls.Count == 2 && i - ls[1].Index <= p.DivergenceLookback && ls[1].Price < ls[0].Price && (ls[1].Roc > ls[0].Roc || ls[1].Osc > ls[0].Osc) && ls[1].Index > hiIdx)
            { d.Dir = 1; d.Text = string.Format("bullish divergence: lower low {0:F2} but stronger momentum (ROC {1:0.00}% vs {2:0.00}%)", ls[1].Price, ls[1].Roc, ls[0].Roc); }
            return d;
        }
    }

    // ------------------------------------------------------------------ regime
    public enum Regime { Unknown, Directionless, EmergingBull, EstablishedBull, EmergingBear, EstablishedBear, Extended, PotentialReversal, HighVolatility }
    public sealed class RegimeInfo
    {
        public Regime R; public int Dir; public string Text, Why;
        public static string Name(Regime r)
        {
            switch (r)
            {
                case Regime.Directionless: return "Directionless / ranging";
                case Regime.EmergingBull: return "Emerging bullish trend";
                case Regime.EstablishedBull: return "Established bullish trend";
                case Regime.EmergingBear: return "Emerging bearish trend";
                case Regime.EstablishedBear: return "Established bearish trend";
                case Regime.Extended: return "Extended / overextended trend";
                case Regime.PotentialReversal: return "Potential reversal";
                case Regime.HighVolatility: return "High volatility / news-driven";
                default: return "Not enough data";
            }
        }
        public static RegimeInfo At(Ind x, int i, TrendHealth th, double dir, Structure s, Divergence dv, bool newsWindow, Settings p)
        {
            var r = new RegimeInfo(); int d = Direction.Sign(dir); r.Dir = d;
            if (i < x.WarmBars || !MathX.Ok(th.Index)) { r.R = Regime.Unknown; r.Why = "not enough history loaded"; r.Text = Name(r.R); return r; }
            double atrRatio = MathX.Ok(x.AtrMed[i]) && x.AtrMed[i] > 0 ? x.Atr[i] / x.AtrMed[i] : 1;
            double bigBar = 0; for (int k = i - 2; k <= i; k++) bigBar = Math.Max(bigBar, (x.S.H[k] - x.S.L[k]) / x.Atr[i]);
            double ext = (x.S.C[i] - x.E50[i]) / x.Atr[i];
            if (newsWindow || atrRatio >= p.HighVolAtrRatio || bigBar >= 3.0)
            { r.R = Regime.HighVolatility; r.Why = newsWindow ? "high-impact US news window" : string.Format("volatility {0:0.0}x normal{1}", atrRatio, bigBar >= 3 ? ", a bar 3x the normal range" : ""); }
            else if (dv.Dir != 0 && d == -dv.Dir && (dv.Dir > 0 ? s.BrokeUp : s.BrokeDown))
            { r.R = Regime.PotentialReversal; r.Why = dv.Text + " and the latest swing was broken"; }
            else if (th.Index > p.ExtendedThi || Math.Abs(ext) >= p.RegimeExtendedAtr)
            { r.R = Regime.Extended; r.Why = string.Format("price {0:0.0} ATR from its 50 EMA, trend health {1:0}", ext, th.Index); }
            else if (th.Index < 0 || d == 0)
            { r.R = Regime.Directionless; r.Why = th.Index < 0 ? string.Format("trend health {0:0} (below 0 = no trend)", th.Index) : "trend measures and direction disagree"; }
            else if (th.Index >= 100 && th.InSync)
            { r.R = d > 0 ? Regime.EstablishedBull : Regime.EstablishedBear; r.Why = string.Format("trend health {0:0}, short- and long-term both trending", th.Index); }
            else
            { r.R = d > 0 ? Regime.EmergingBull : Regime.EmergingBear; r.Why = string.Format("trend health {0:0}{1}", th.Index, th.InSync ? "" : " (short- and long-term not yet in sync)"); }
            r.Text = Name(r.R); return r;
        }
    }

    // ------------------------------------------------------------------ levels
    public sealed class Levels
    {
        public double PrevDayHigh = double.NaN, PrevDayLow = double.NaN, AsiaHigh = double.NaN, AsiaLow = double.NaN, LondonHigh = double.NaN, LondonLow = double.NaN;
        public List<double> Resistance = new List<double>(), Support = new List<double>();
        /// <summary>Support/resistance from confirmed swing clusters (within 0.5 ATR), plus previous day and today's session ranges.</summary>
        public static Levels At(Ind x, int i, Ser d1, int dj)
        {
            var L = new Levels(); double px = x.S.C[i], atr = x.Atr[i];
            if (dj >= 0) { L.PrevDayHigh = d1.H[dj]; L.PrevDayLow = d1.L[dj]; }
            var day = Sessions.SastDay(x.S.T[i]);
            for (int k = i; k >= 0 && Sessions.SastDay(x.S.T[k]) == day; k--)
            {
                var sess = Sessions.Of(x.S.T[k]);
                if (sess == "Asia") { L.AsiaHigh = double.IsNaN(L.AsiaHigh) ? x.S.H[k] : Math.Max(L.AsiaHigh, x.S.H[k]); L.AsiaLow = double.IsNaN(L.AsiaLow) ? x.S.L[k] : Math.Min(L.AsiaLow, x.S.L[k]); }
                if (sess == "London" || sess == "London/New York") { L.LondonHigh = double.IsNaN(L.LondonHigh) ? x.S.H[k] : Math.Max(L.LondonHigh, x.S.H[k]); L.LondonLow = double.IsNaN(L.LondonLow) ? x.S.L[k] : Math.Min(L.LondonLow, x.S.L[k]); }
            }
            var sw = x.Swings.Where(s => s.Confirm <= i && i - s.Index <= 400).Select(s => s.Price).OrderBy(v => v).ToList();
            var clusters = new List<List<double>>();
            foreach (var v in sw) { if (clusters.Count > 0 && v - clusters[clusters.Count - 1].Last() <= 0.5 * atr) clusters[clusters.Count - 1].Add(v); else clusters.Add(new List<double> { v }); }
            foreach (var c in clusters.Where(c => c.Count >= 2)) { double lv = c.Average(); if (lv > px) L.Resistance.Add(lv); else L.Support.Add(lv); }
            foreach (var v in new[] { L.PrevDayHigh, L.PrevDayLow }) if (MathX.Ok(v)) { if (v > px) L.Resistance.Add(v); else L.Support.Add(v); }
            L.Resistance = L.Resistance.OrderBy(v => v).ToList(); L.Support = L.Support.OrderByDescending(v => v).ToList();
            return L;
        }
        public double NextAbove(double p) { var r = Resistance.Where(v => v > p).ToList(); return r.Count > 0 ? r.Min() : double.NaN; }
        public double NextBelow(double p) { var s = Support.Where(v => v < p).ToList(); return s.Count > 0 ? s.Max() : double.NaN; }
    }

    // ------------------------------------------------------------------ sessions in South African time
    /// <summary>SAST is UTC+2 all year (no daylight saving). London and New York move with their own daylight saving, so the
    /// session times in SAST shift twice a year; the rules below are the official UK and US ones (computed, not a lookup table).</summary>
    public static class Sessions
    {
        public static DateTime ToSast(DateTime utc) { return utc.AddHours(2); }
        public static DateTime SastDay(DateTime utc) { return utc.AddHours(2).Date; }
        static DateTime LastSunday(int y, int m) { var d = new DateTime(y, m, DateTime.DaysInMonth(y, m)); while (d.DayOfWeek != DayOfWeek.Sunday) d = d.AddDays(-1); return d; }
        static DateTime NthSunday(int y, int m, int n) { var d = new DateTime(y, m, 1); while (d.DayOfWeek != DayOfWeek.Sunday) d = d.AddDays(1); return d.AddDays(7 * (n - 1)); }
        /// <summary>UK summer time: last Sunday of March 01:00 UTC to last Sunday of October 01:00 UTC.</summary>
        public static bool UkDst(DateTime utc) { int y = utc.Year; return utc >= LastSunday(y, 3).AddHours(1) && utc < LastSunday(y, 10).AddHours(1); }
        /// <summary>US daylight time: second Sunday of March 02:00 local (07:00 UTC) to first Sunday of November 02:00 local (06:00 UTC).</summary>
        public static bool UsDst(DateTime utc) { int y = utc.Year; return utc >= NthSunday(y, 3, 2).AddHours(7) && utc < NthSunday(y, 11, 1).AddHours(6); }
        public static double LondonOffset(DateTime utc) { return UkDst(utc) ? 1 : 0; }
        public static double NewYorkOffset(DateTime utc) { return UsDst(utc) ? -4 : -5; }
        /// <summary>Asia 00:00-07:00 UTC (Tokyo/Singapore, no DST), London 08:00-16:30 London time, New York 08:00-17:00 New York time.</summary>
        public static string Of(DateTime utc)
        {
            double h = utc.Hour + utc.Minute / 60.0;
            double ldn = h + LondonOffset(utc), ny = h + NewYorkOffset(utc); if (ny < 0) ny += 24;
            bool inL = ldn >= 8 && ldn < 16.5, inN = ny >= 8 && ny < 17;
            if (inL && inN) return "London/New York";
            if (inL) return "London"; if (inN) return "New York";
            if (h >= 0 && h < 7) return "Asia";
            return "Quiet hours";
        }
        public static string Table(DateTime utc)
        {
            var day = utc.Date; Func<double, double, string> f = (localHour, off) => ToSast(day.AddHours(localHour - off)).ToString("HH:mm");
            double lo = LondonOffset(utc), no = NewYorkOffset(utc);
            return "Asia 02:00-09:00 · London " + f(8, lo) + "-" + f(16.5, lo) + " · New York " + f(8, no) + "-" + f(17, no) + " · COMEX gold pit " + f(8 + 20 / 60.0, no) + "-" + f(13.5, no) + " (SAST)";
        }
    }
}
