// Gold Command Center - indicators. Every array value at index i uses bars 0..i only (causal, no repainting).
// Swing points are fractals that need SwingStrength bars on the right, so each swing carries the index of the bar
// on which it became known (Confirm); analysis at bar i only uses swings with Confirm <= i.
using System;
using System.Collections.Generic;

namespace FxIntel.GoldCommand
{
    public sealed class Swing { public int Index, Confirm; public double Price, Rsi, Roc, Osc; public bool High; }

    public sealed class Ind
    {
        public readonly Ser S; readonly Settings P;
        public double[] Osc, BbWMed, HiN, LoN, E20, E50, E100, E200, Atr, Adx, Pdi, Mdi, Rsi, RocF, RocS, BbMid, BbUp, BbLo, BbW, BbWPct, Hv20, Hv50, Hv100, VolAvg, Er20, Er50, AtrMed;
        public readonly List<Swing> Swings = new List<Swing>();

        public Ind(Ser s, Settings p)
        {
            S = s; P = p; int n = s.N;
            E20 = Ema(s.C, 20); E50 = Ema(s.C, 50); E100 = Ema(s.C, 100); E200 = Ema(s.C, 200);
            Atr = new double[n]; Adx = new double[n]; Pdi = new double[n]; Mdi = new double[n]; Rsi = new double[n];
            WilderBlock(p.AtrLen, p.AdxLen, p.RsiLen);
            RocF = Roc(s.C, p.RocFast); RocS = Roc(s.C, p.RocSlow);
            Bollinger(p.BbLen, p.BbDev);
            Hv20 = Hv(20); Hv50 = Hv(50); Hv100 = Hv(100);
            VolAvg = Sma(s.V, p.VolLen); Er20 = Er(20); Er50 = Er(50);
            AtrMed = RollingMedian(Atr, 100);
            Osc = new double[n]; for (int i = 0; i < n; i++) Osc[i] = E20[i] - E50[i];
            BbWMed = new double[n]; for (int i = 0; i < n; i++) BbWMed[i] = i >= p.BbLen + 20 ? MedianOf(BbW, i - 20, i - 1) : double.NaN;   // median of the PREVIOUS 20 widths
            HiN = new double[n]; LoN = new double[n];
            for (int i = 0; i < n; i++)
            {
                if (i < p.PivotBars) { HiN[i] = LoN[i] = double.NaN; continue; }
                double h = double.MinValue, l = double.MaxValue; for (int k = i - p.PivotBars; k <= i - 1; k++) { h = Math.Max(h, s.H[k]); l = Math.Min(l, s.L[k]); }
                HiN[i] = h; LoN[i] = l;                                     // high/low of the 20 completed bars BEFORE bar i
            }
            FindSwings(p.SwingStrength);
        }

        public static double[] Ema(double[] x, int len)
        {
            var r = new double[x.Length]; if (x.Length == 0) return r; double a = 2.0 / (len + 1); r[0] = x[0];
            for (int i = 1; i < x.Length; i++) r[i] = r[i - 1] + a * (x[i] - r[i - 1]);
            return r;
        }
        public static double[] Sma(double[] x, int len)
        {
            var r = new double[x.Length]; double s = 0;
            for (int i = 0; i < x.Length; i++) { s += x[i]; if (i >= len) s -= x[i - len]; r[i] = i >= len - 1 ? s / len : double.NaN; }
            return r;
        }
        static double[] Roc(double[] c, int len)
        {
            var r = new double[c.Length]; for (int i = 0; i < c.Length; i++) r[i] = i >= len && c[i - len] > 0 ? 100.0 * (c[i] / c[i - len] - 1) : double.NaN; return r;
        }

        /// <summary>Wilder smoothing (RMA) for ATR, ADX/DMI and RSI - same maths as the standard indicators.</summary>
        void WilderBlock(int atrLen, int adxLen, int rsiLen)
        {
            int n = S.N; double atr = double.NaN, pdm = 0, mdm = 0, tr14 = 0, adx = double.NaN, up = 0, dn = 0; double dxSum = 0; int dxCount = 0;
            for (int i = 0; i < n; i++)
            {
                if (i == 0) { Atr[i] = Adx[i] = Pdi[i] = Mdi[i] = Rsi[i] = double.NaN; continue; }
                double tr = Math.Max(S.H[i] - S.L[i], Math.Max(Math.Abs(S.H[i] - S.C[i - 1]), Math.Abs(S.L[i] - S.C[i - 1])));
                double um = S.H[i] - S.H[i - 1], dm = S.L[i - 1] - S.L[i];
                double plus = um > dm && um > 0 ? um : 0, minus = dm > um && dm > 0 ? dm : 0;
                double ch = S.C[i] - S.C[i - 1], g = Math.Max(ch, 0), l = Math.Max(-ch, 0);
                if (i <= atrLen) { tr14 += tr; if (i == atrLen) atr = tr14 / atrLen; } else atr = (atr * (atrLen - 1) + tr) / atrLen;
                Atr[i] = i >= atrLen ? atr : double.NaN;
                if (i <= rsiLen) { up += g; dn += l; if (i == rsiLen) { up /= rsiLen; dn /= rsiLen; } }
                else { up = (up * (rsiLen - 1) + g) / rsiLen; dn = (dn * (rsiLen - 1) + l) / rsiLen; }
                Rsi[i] = i >= rsiLen ? (dn == 0 ? 100 : 100 - 100 / (1 + up / dn)) : double.NaN;
                // DMI with its own smoothed TR (Wilder)
                if (i <= adxLen) { pdm += plus; mdm += minus; _trs += tr; if (i < adxLen) { Pdi[i] = Mdi[i] = Adx[i] = double.NaN; continue; } }
                else { pdm = pdm - pdm / adxLen + plus; mdm = mdm - mdm / adxLen + minus; _trs = _trs - _trs / adxLen + tr; }
                double pdi = _trs > 0 ? 100 * pdm / _trs : 0, mdi = _trs > 0 ? 100 * mdm / _trs : 0, dx = pdi + mdi > 0 ? 100 * Math.Abs(pdi - mdi) / (pdi + mdi) : 0;
                Pdi[i] = pdi; Mdi[i] = mdi;
                if (dxCount < adxLen) { dxSum += dx; dxCount++; if (dxCount == adxLen) adx = dxSum / adxLen; Adx[i] = dxCount == adxLen ? adx : double.NaN; }
                else { adx = (adx * (adxLen - 1) + dx) / adxLen; Adx[i] = adx; }
            }
        }
        double _trs;

        void Bollinger(int len, double dev)
        {
            int n = S.N; BbMid = Sma(S.C, len); BbUp = new double[n]; BbLo = new double[n]; BbW = new double[n]; BbWPct = new double[n];
            for (int i = 0; i < n; i++)
            {
                if (i < len - 1) { BbUp[i] = BbLo[i] = BbW[i] = BbWPct[i] = double.NaN; continue; }
                double m = BbMid[i], ss = 0; for (int k = i - len + 1; k <= i; k++) ss += (S.C[k] - m) * (S.C[k] - m);
                double sd = Math.Sqrt(ss / len); BbUp[i] = m + dev * sd; BbLo[i] = m - dev * sd; BbW[i] = m > 0 ? 2 * dev * sd / m : double.NaN;
            }
            // percentile rank of the band width among the last 120 bars (0 = narrowest = compression)
            for (int i = 0; i < n; i++)
            {
                if (i < len + 30) { BbWPct[i] = double.NaN; continue; }
                int from = Math.Max(len - 1, i - 119), cnt = 0, below = 0;
                for (int k = from; k <= i; k++) { if (double.IsNaN(BbW[k])) continue; cnt++; if (BbW[k] < BbW[i]) below++; }
                BbWPct[i] = cnt > 0 ? 100.0 * below / cnt : double.NaN;
            }
        }

        double[] Hv(int len)
        {
            int n = S.N; var r = new double[n];
            for (int i = 0; i < n; i++)
            {
                if (i < len) { r[i] = double.NaN; continue; }
                double s = 0, ss = 0; for (int k = i - len + 1; k <= i; k++) { double x = Math.Log(S.C[k] / S.C[k - 1]); s += x; ss += x * x; }
                double m = s / len; r[i] = Math.Sqrt(Math.Max(0, ss / len - m * m));
            }
            return r;
        }
        /// <summary>Kaufman efficiency ratio: net move / total path (1 = straight line, 0 = pure chop).</summary>
        double[] Er(int len)
        {
            int n = S.N; var r = new double[n];
            for (int i = 0; i < n; i++)
            {
                if (i < len) { r[i] = double.NaN; continue; }
                double path = 0; for (int k = i - len + 1; k <= i; k++) path += Math.Abs(S.C[k] - S.C[k - 1]);
                r[i] = path > 0 ? Math.Abs(S.C[i] - S.C[i - len]) / path : 0;
            }
            return r;
        }
        static double MedianOf(double[] x, int a, int b)
        {
            var buf = new List<double>(); for (int k = Math.Max(0, a); k <= b; k++) if (!double.IsNaN(x[k])) buf.Add(x[k]);
            if (buf.Count == 0) return double.NaN; buf.Sort(); int m = buf.Count / 2; return buf.Count % 2 == 1 ? buf[m] : 0.5 * (buf[m - 1] + buf[m]);
        }
        static double[] RollingMedian(double[] x, int len)
        {
            var r = new double[x.Length]; var buf = new List<double>();
            for (int i = 0; i < x.Length; i++)
            {
                if (i < len) { r[i] = double.NaN; continue; }
                buf.Clear(); for (int k = i - len + 1; k <= i; k++) if (!double.IsNaN(x[k])) buf.Add(x[k]);
                if (buf.Count < len / 2) { r[i] = double.NaN; continue; }
                buf.Sort(); r[i] = buf[buf.Count / 2];
            }
            return r;
        }
        void FindSwings(int k)
        {
            for (int i = k; i < S.N - k; i++)
            {
                bool hi = true, lo = true;
                for (int j = 1; j <= k; j++)
                {
                    if (!(S.H[i] > S.H[i - j] && S.H[i] >= S.H[i + j])) hi = false;
                    if (!(S.L[i] < S.L[i - j] && S.L[i] <= S.L[i + j])) lo = false;
                }
                if (hi) Swings.Add(new Swing { Index = i, Confirm = i + k, Price = S.H[i], Rsi = Rsi[i], Roc = RocF[i], Osc = Osc[i], High = true });
                if (lo) Swings.Add(new Swing { Index = i, Confirm = i + k, Price = S.L[i], Rsi = Rsi[i], Roc = RocF[i], Osc = Osc[i], High = false });
            }
        }

        /// <summary>The last 'count' swing highs or lows known at bar i (oldest first).</summary>
        public List<Swing> Known(int i, bool high, int count)
        {
            var r = new List<Swing>();
            for (int k = Swings.Count - 1; k >= 0 && r.Count < count; k--) { var s = Swings[k]; if (s.Confirm <= i && s.High == high) r.Insert(0, s); }
            return r;
        }
        public int WarmBars { get { return 220; } }
        /// <summary>Playbook 4-point trend score for direction d at bar i (one point each): EMA 20 &gt; 50 &gt; 100, EMA 50 above its value
        /// 5 closed bars ago, ROC(14) &gt; 0 and above its value 3 bars ago, ADX(14) &gt;= 25 with +DI &gt; -DI (mirrored for shorts; ADX is not mirrored).</summary>
        public int Score4(int i, int d, out bool align, out string text)
        {
            align = false; text = ""; if (i < 120) return 0;
            align = d > 0 ? E20[i] > E50[i] && E50[i] > E100[i] : E20[i] < E50[i] && E50[i] < E100[i];
            bool slope = d * (E50[i] - E50[i - P.ScoreSlopeBars]) > 0;
            bool mom = d * RocF[i] > 0 && d * (RocF[i] - RocF[i - P.ScoreRocBars]) > 0;
            bool str = Adx[i] >= P.ScoreAdx && d * (Pdi[i] - Mdi[i]) > 0;
            text = (align ? "✓" : "✗") + " EMAs  " + (slope ? "✓" : "✗") + " slope  " + (mom ? "✓" : "✗") + " ROC  " + (str ? "✓" : "✗") + " ADX " + Adx[i].ToString("0");
            return (align ? 1 : 0) + (slope ? 1 : 0) + (mom ? 1 : 0) + (str ? 1 : 0);
        }
        /// <summary>Completed bars in a row (ending at i) whose Bollinger width was below the median of the previous 20 widths.</summary>
        public int CompressionRun(int i) { int n = 0; for (int k = i; k >= 0 && MathX.Ok(BbWMed[k]) && BbW[k] < BbWMed[k]; k--) n++; return n; }
        public double Slope(double[] x, int i, int back) { return i >= back && Atr[i] > 0 ? (x[i] - x[i - back]) / Atr[i] : double.NaN; }
    }
}
