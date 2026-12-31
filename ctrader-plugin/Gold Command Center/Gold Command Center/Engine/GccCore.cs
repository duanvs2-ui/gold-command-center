// Gold Command Center - engine core: bar series, settings, small maths helpers.
// Pure C# (no cTrader types) so the cTrader plugin and the offline backtest harness run the SAME analysis code.
using System;
using System.Collections.Generic;
using System.Linq;

namespace FxIntel.GoldCommand
{
    /// <summary>Closed bars only (the plugin drops the bar that is still forming). Index 0 = oldest.</summary>
    public sealed class Ser
    {
        public readonly DateTime[] T; public readonly double[] O, H, L, C, V; public readonly int N; public readonly TimeSpan Len; public readonly string Name;
        public Ser(int n, TimeSpan len, string name)
        {
            N = n; Len = len; Name = name; T = new DateTime[n]; O = new double[n]; H = new double[n]; L = new double[n]; C = new double[n]; V = new double[n];
        }
        public DateTime CloseTime(int i) { return T[i] + Len; }
        /// <summary>Index of the last bar that had CLOSED at or before utc (no look-ahead), -1 if none.</summary>
        public int LastClosedAt(DateTime utc)
        {
            int lo = 0, hi = N - 1, ans = -1;
            while (lo <= hi) { int m = (lo + hi) / 2; if (T[m] + Len <= utc) { ans = m; lo = m + 1; } else hi = m - 1; }
            return ans;
        }
        /// <summary>Build a higher time frame from this series (UTC buckets; daily buckets start at dayStartHourUtc).</summary>
        public Ser Resample(TimeSpan len, string name, int dayStartHourUtc = 0)
        {
            var t = new List<DateTime>();
            var o = new List<double>(); var h = new List<double>(); var l = new List<double>(); var c = new List<double>(); var v = new List<double>();
            DateTime cur = DateTime.MinValue;
            for (int i = 0; i < N; i++)
            {
                DateTime shifted = T[i].AddHours(-dayStartHourUtc);
                long ticks = shifted.Ticks - shifted.Ticks % len.Ticks; var b = new DateTime(ticks, DateTimeKind.Utc).AddHours(dayStartHourUtc);
                if (b != cur) { cur = b; t.Add(b); o.Add(O[i]); h.Add(H[i]); l.Add(L[i]); c.Add(C[i]); v.Add(V[i]); }
                else { int k = t.Count - 1; h[k] = Math.Max(h[k], H[i]); l[k] = Math.Min(l[k], L[i]); c[k] = C[i]; v[k] += V[i]; }
            }
            var s = new Ser(t.Count, len, name);
            for (int k = 0; k < t.Count; k++) { s.T[k] = t[k]; s.O[k] = o[k]; s.H[k] = h[k]; s.L[k] = l[k]; s.C[k] = c[k]; s.V[k] = v[k]; }
            return s;
        }
        public Ser Take(int n)
        {
            n = Math.Max(0, Math.Min(n, N)); var s = new Ser(n, Len, Name);
            Array.Copy(T, s.T, n); Array.Copy(O, s.O, n); Array.Copy(H, s.H, n); Array.Copy(L, s.L, n); Array.Copy(C, s.C, n); Array.Copy(V, s.V, n); return s;
        }
    }

    /// <summary>Every rule threshold in one place. Defaults come from Duan's "Gold Trading Playbook" (derived from Weldon's
    /// Gold Trading Boot Camp). The playbook itself calls them proposed, unvalidated test settings - NOT proven values.</summary>
    public sealed class Settings
    {
        // indicators (playbook p.5): EMA 20/50/100 on M15/H1/H4, D1 50/100/200, ROC(14) + ROC(50), ADX(14), BB(20,2), ATR(21), 2/2 swings
        public int AtrLen = 21, AdxLen = 14, RsiLen = 14, BbLen = 20, RocFast = 14, RocSlow = 50, VolLen = 20, SwingStrength = 2, PivotBars = 20;
        public double BbDev = 2.0;
        // playbook 4-point trend score (p.4): alignment, EMA50 slope over 5 bars, ROC(14) > 0 and rising vs 3 bars ago, ADX >= 25 with DI
        public double ScoreAdx = 25; public int ScoreSlopeBars = 5, ScoreRocBars = 3, ScoreGate = 3;
        // Trend Health Index (original TIMID-style strength model, direction-neutral)
        public double AdxTrend = 20, ErTrend = 0.30, SepTrend = 0.5, ZTrend = 1.0;
        // regimes
        public double HighVolAtrRatio = 1.8, ExtendedAtr = 2.0, RegimeExtendedAtr = 3.0, ExtendedThi = 300;   // ExtendedAtr: playbook's reversal-watch trigger; RegimeExtendedAtr: label the whole market 'extended'
        // strategy A - breakout from compression (p.6)
        public bool UseBreakout = true, UseBreakoutM15 = true; public int CompressionBars = 5; public double MaxEntryExtensionAtr = 0.5;
        // strategy B - first pullback after a breakout (p.7)
        public bool UseContinuation = true; public int BreakoutMemoryBars = 40; public double PivotTouchAtr = 0.25;
        // strategy C - exhaustion reversal (p.8)
        public bool UseReversal = true; public int DivergenceLookback = 60, RetestBars = 8, ReversalProgressBars = 4; public double ReversalTargetR = 1.5;
        // plan and gates (p.6-10)
        public double StopBufferAtr = 0.1, MaxStopAtr = 3.0, TrendTargetR = 2.0, MinNetRTrend = 1.5, MinNetRReversal = 1.0, MinScoreConfirm = 6.0;
        public double MaxSpreadUsd = 0.60, MaxSpreadVsMedian = 2.5, NewsBlackoutBeforeMin = 15, NewsBlackoutAfterMin = 15, SlippageUsd = 0.10;
        // risk (p.9)
        public double RiskPercentTrend = 0.25, RiskPercentReversal = 0.10, MaxOpenGoldRiskPercent = 0.25, DailyLossLimitPercent = 0.75, WeeklyLossLimitPercent = 2.0;
        public int MaxStoppedTradesPerDay = 3;
        // data requirements (a missing ESSENTIAL feed blocks "confirmed")
        public bool RequireNewsCalendar = true, RequireDollarIndex = true, RequireSilver = true, RequireYields = true;
        public double MaxYieldAgeDays = 4;
        public int MaxSignalAgeBars = 1;
        public bool LondonNewYorkOnly = true;    // playbook p.10: prepare 'before your chosen London or New York window'
        public Settings Clone() { return (Settings)MemberwiseClone(); }
    }

    public static class MathX
    {
        public static double Clip(double x, double lo = -1, double hi = 1) { return double.IsNaN(x) ? double.NaN : Math.Max(lo, Math.Min(hi, x)); }
        public static bool Ok(double x) { return !double.IsNaN(x) && !double.IsInfinity(x); }
        public static double Mean(IEnumerable<double> xs) { var a = xs.Where(Ok).ToList(); return a.Count == 0 ? double.NaN : a.Average(); }
        public static double Corr(IList<double> a, IList<double> b)
        {
            int n = Math.Min(a.Count, b.Count); double sa = 0, sb = 0, saa = 0, sbb = 0, sab = 0; int k = 0;
            for (int i = 0; i < n; i++) { if (!Ok(a[i]) || !Ok(b[i])) continue; k++; sa += a[i]; sb += b[i]; saa += a[i] * a[i]; sbb += b[i] * b[i]; sab += a[i] * b[i]; }
            if (k < 10) return double.NaN;
            double cov = sab / k - sa / k * sb / k, va = saa / k - sa / k * sa / k, vb = sbb / k - sb / k * sb / k;
            return va <= 0 || vb <= 0 ? double.NaN : cov / Math.Sqrt(va * vb);
        }
        public static double Median(IEnumerable<double> xs) { var a = xs.Where(Ok).OrderBy(x => x).ToList(); if (a.Count == 0) return double.NaN; int m = a.Count / 2; return a.Count % 2 == 1 ? a[m] : 0.5 * (a[m - 1] + a[m]); }
    }

    public enum Tf { M15, H1 }
}
