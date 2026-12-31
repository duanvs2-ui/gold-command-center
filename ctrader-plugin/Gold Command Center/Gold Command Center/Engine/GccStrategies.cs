// Gold Command Center - the three strategy modules from the Gold Trading Playbook (pp. 6-8), each switchable and testable alone.
// Everything is evaluated on CLOSED bars up to index i. A setup is Confirmed only when every critical check passes on a
// closed bar; entry is at the next available quote (harness: next bar's open), never inside the signal bar.
using System;
using System.Collections.Generic;
using System.Linq;

namespace FxIntel.GoldCommand
{
    public enum SetupState { None, Developing, Confirmed }
    public sealed class Check
    {
        public string Name, Text; public bool Pass, Critical;
        public Check(string n, bool pass, bool critical, string text) { Name = n; Pass = pass; Critical = critical; Text = text; }
    }

    public sealed class Setup
    {
        public char Code; public string Strategy; public Tf Tf; public int Dir; public SetupState State;
        public double Entry, MaxEntry, Stop, Target, T1, Atr, NetR = double.NaN, CostPerOz; public int Index; public DateTime BarTime;
        public bool Reversal { get { return Code == 'C'; } }
        public int ProgressBars;                                 // C: close if not progressing within this many bars (0 = off)
        public List<Check> Checks = new List<Check>(); public List<string> Invalidation = new List<string>();
        public string Confirmation, Waiting, Exit, Level;
        public double Risk { get { return Math.Abs(Entry - Stop); } }
        public string Side { get { return Dir > 0 ? "BUY" : "SELL"; } }
        public bool CriticalPass { get { return Checks.Where(c => c.Critical).All(c => c.Pass); } }
        public IEnumerable<Check> Failed { get { return Checks.Where(c => !c.Pass); } }
    }

    /// <summary>One time frame at one closed bar. Up = the gate partner (H1 for M15 entries, H4 for H1 entries);
    /// Back = backdrop that must not oppose (H4 for M15, D1 for H1); D1 always for context.</summary>
    public sealed class Ctx
    {
        public Tf Tf; public Ind X; public int I; public Ind Up; public int Ju; public Ind Back; public int Jb; public Ind D1; public int Jd; public Settings P;
        public TrendHealth Th; public Structure S; public Divergence Dv; public RegimeInfo Rg; public Levels Lv;
        public double Dir, UpDir; public int Ladder;
        public double CostPerOz;                         // spread + commission + slippage per oz, round trip (USD)
        public double Atr { get { return X.Atr[I]; } }
        public string TfName { get { return Tf == Tf.M15 ? "15-minute" : "1-hour"; } }
        public string UpName { get { return Tf == Tf.M15 ? "1-hour" : "4-hour"; } }
        public string BackName { get { return Tf == Tf.M15 ? "4-hour and daily" : "daily"; } }
    }

    public sealed class Gate
    {
        public int ScoreX, ScoreUp; public bool AlignX, AlignUp, Pass, BackOk; public string TextX, TextUp, Why;
        public static Gate For(Ctx c, int d)
        {
            var g = new Gate(); bool ax, au = false; string tx, tu = "";
            g.ScoreX = c.X.Score4(c.I, d, out ax, out tx); g.AlignX = ax; g.TextX = tx;
            g.ScoreUp = c.Ju >= 0 ? c.Up.Score4(c.Ju, d, out au, out tu) : 0; g.AlignUp = c.Ju >= 0 && au; g.TextUp = c.Ju >= 0 ? tu : "no data";
            // M15 entries: H1 >= 3 and M15 >= 3, H1 EMA alignment mandatory. H1 entries: H4 >= 3 and H1 >= 3, H4 and H1 alignment.
            bool alignOk = c.Tf == Tf.M15 ? g.AlignUp : g.AlignUp && g.AlignX;
            g.Pass = g.ScoreX >= c.P.ScoreGate && g.ScoreUp >= c.P.ScoreGate && alignOk;
            g.BackOk = !Opposes(c.Back, c.Jb, d) && !Opposes(c.D1, c.Jd, d, true);
            g.Why = string.Format("{0} score {1}/4, {2} score {3}/4{4}", c.UpName, g.ScoreUp, c.TfName, g.ScoreX, alignOk ? "" : " - " + (c.Tf == Tf.M15 ? "1-hour" : "4-hour and 1-hour") + " EMAs 20/50/100 not stacked " + Direction.Word(d));
            return g;
        }
        /// <summary>A backdrop "opposes" a trade when its EMAs are stacked the other way AND price is on the other side of its EMA 50.</summary>
        public static bool Opposes(Ind x, int j, int d, bool daily = false)
        {
            if (x == null || j < 120) return false;
            bool stackAgainst = daily ? Direction.Ladder(x, j) == -d : (d > 0 ? x.E20[j] < x.E50[j] && x.E50[j] < x.E100[j] : x.E20[j] > x.E50[j] && x.E50[j] > x.E100[j]);
            return stackAgainst && d * (x.S.C[j] - x.E50[j]) < 0;
        }
    }

    public static class Strategies
    {
        static string F(double v) { return v.ToString("F2"); }
        static double Buf(Ctx c) { return c.P.StopBufferAtr * c.Atr; }

        /// <summary>Net reward:risk after costs (playbook p.9): (target distance - cost) / (stop distance + cost).</summary>
        public static double NetR(double entry, double stop, double target, double cost)
        {
            double risk = Math.Abs(entry - stop) + cost, reward = Math.Abs(target - entry) - cost; return risk > 0 ? reward / risk : double.NaN;
        }

        static void Common(Setup s, Ctx c, Gate g, int d, bool needGate)
        {
            if (needGate) s.Checks.Add(new Check("Trend score gate", g.Pass, true, g.Why));
            s.Checks.Add(new Check("Backdrop", g.BackOk, true, "the " + c.BackName + " trend " + (g.BackOk ? "does not oppose it" : "opposes it")));
        }
        static void Finish(Setup s, Ctx c, double minNetR)
        {
            s.CostPerOz = c.CostPerOz; s.Atr = c.Atr; s.NetR = NetR(s.Entry, s.Stop, s.Target, c.CostPerOz);
            bool sizeOk = s.Risk <= c.P.MaxStopAtr * c.Atr + 1e-9;
            s.Checks.Add(new Check("Stop size", sizeOk, true, sizeOk ? string.Format("stop {0} away ({1:0.0} ATR)", F(s.Risk), s.Risk / c.Atr) : string.Format("stop would be {0:0.0} ATR away - too wide, pass", s.Risk / c.Atr)));
            bool rr = MathX.Ok(s.NetR) && s.NetR >= minNetR;
            s.Checks.Add(new Check("Reward after costs", rr, true, string.Format("{0:0.00} R net of about ${1:0.00}/oz costs (need {2:0.0})", s.NetR, c.CostPerOz, minNetR)));
            s.MaxEntry = s.Entry + s.Dir * c.P.MaxEntryExtensionAtr * c.Atr;
        }

        // ============================================================ A: breakout from compression (playbook p.6)
        public static Setup Breakout(Ctx c, int d)
        {
            var x = c.X; int i = c.I; var p = c.P;
            var s = new Setup { Code = 'A', Strategy = "Momentum breakout", Tf = c.Tf, Dir = d, Index = i, BarTime = x.S.T[i] };
            if (i < 150 || !MathX.Ok(x.HiN[i])) return s;
            var g = Gate.For(c, d); Common(s, c, g, d, true);
            int run = x.CompressionRun(i - 1); double pivot = d > 0 ? x.HiN[i] : x.LoN[i];
            s.Level = F(pivot);
            s.Checks.Add(new Check("Compression", run >= p.CompressionBars, true, string.Format("Bollinger width below its 20-bar median for {0} bars before the signal (need {1})", run, p.CompressionBars)));
            bool close = d > 0 ? x.S.C[i] > pivot : x.S.C[i] < pivot;
            s.Checks.Add(new Check("Close beyond the 20-bar " + (d > 0 ? "high" : "low"), close, true, close ? "closed at " + F(x.S.C[i]) + " beyond " + F(pivot) : "needs a completed " + c.TfName + " close " + (d > 0 ? "above " : "below ") + F(pivot) + " (a wick does not count)"));
            bool roc = d * x.RocF[i] > 0;
            s.Checks.Add(new Check("ROC supports", roc, true, "ROC(14) " + x.RocF[i].ToString("+0.00;-0.00") + "%"));
            bool widen = x.BbW[i] > x.BbW[i - 1];
            s.Checks.Add(new Check("Band width expanding", widen, true, widen ? "Bollinger width grew on the signal bar" : "band width did not expand"));
            // stop: below the breakout base / latest valid swing, or the opposite band if that gives more room, plus 0.1 ATR
            var sw = d > 0 ? c.S.L2 : c.S.H2; double baseLvl = sw != null && d * (x.S.C[i] - sw.Price) > 0 ? sw.Price : (d > 0 ? x.LoN[i] : x.HiN[i]);
            double band = d > 0 ? x.BbLo[i] : x.BbUp[i], raw = d > 0 ? Math.Min(baseLvl, band) : Math.Max(baseLvl, band);
            s.Entry = x.S.C[i]; s.Stop = raw - d * Buf(c); s.Target = s.Entry + d * p.TrendTargetR * s.Risk; s.T1 = s.Entry + d * s.Risk;
            Finish(s, c, p.MinNetRTrend);
            s.Confirmation = "a completed " + c.TfName + " close " + (d > 0 ? "above " : "below ") + F(pivot) + " with ROC(14) " + (d > 0 ? "positive" : "negative") + " and the bands widening";
            s.Invalidation.Add("price runs more than 0.5 ATR past the signal close (beyond " + F(s.MaxEntry) + ") - then wait for the pullback (setup B)");
            s.Invalidation.Add("a close back " + (d > 0 ? "below " : "above ") + F(pivot) + " before entry");
            s.Invalidation.Add("the stop " + F(s.Stop));
            s.Exit = "hard stop " + F(s.Stop) + ", target " + F(s.Target) + " (2x the stop distance), otherwise close at the end of the New York session";
            bool armed = g.Pass && g.BackOk && run >= p.CompressionBars - 1 && !close;
            s.State = s.CriticalPass ? SetupState.Confirmed : armed && Math.Abs(x.S.C[i] - pivot) <= 1.0 * c.Atr ? SetupState.Developing : SetupState.None;
            s.Waiting = s.State == SetupState.Developing ? "gold is coiling " + (d > 0 ? "under " : "above ") + F(pivot) + "; waiting for " + s.Confirmation : null;
            return s;
        }

        // ============================================================ B: first pullback after a breakout (playbook p.7)
        public static Setup Continuation(Ctx c, int d)
        {
            var x = c.X; int i = c.I; var p = c.P;
            var s = new Setup { Code = 'B', Strategy = "Trend continuation (first pullback)", Tf = c.Tf, Dir = d, Index = i, BarTime = x.S.T[i] };
            if (i < 150) return s;
            var g = Gate.For(c, d); Common(s, c, g, d, true);
            // the most recent breakout: a close beyond the previous 20-bar extreme
            int k = -1; for (int b = i - 1; b >= Math.Max(21, i - p.BreakoutMemoryBars); b--) if (d > 0 ? x.S.C[b] > x.HiN[b] && x.S.C[b - 1] <= x.HiN[b - 1] : x.S.C[b] < x.LoN[b] && x.S.C[b - 1] >= x.LoN[b - 1]) { k = b; break; }
            s.Checks.Add(new Check("A breakout already happened", k >= 0, true, k >= 0 ? string.Format("breakout {0} bars ago through {1}", i - k, F(d > 0 ? x.HiN[k] : x.LoN[k])) : "no breakout in the last " + p.BreakoutMemoryBars + " bars"));
            if (k < 0) { s.State = SetupState.None; return s; }
            double pivot = d > 0 ? x.HiN[k] : x.LoN[k];
            // structure must survive: no close beyond the swing that was in place at the breakout, none through the EMA 100
            var guard = d > 0 ? x.Known(k, false, 1) : x.Known(k, true, 1); double guardLvl = guard.Count > 0 ? guard[0].Price : double.NaN;
            bool broken = false; for (int b = k + 1; b <= i; b++) if ((MathX.Ok(guardLvl) && d * (x.S.C[b] - guardLvl) < 0) || d * (x.S.C[b] - x.E100[b]) < 0) broken = true;
            s.Checks.Add(new Check("Structure intact", !broken, true, broken ? "structure broke before a reclaim - cancelled" : "the breakout structure still holds"));
            // first pullback that tested the old pivot or the EMA 20/50 zone, then the FIRST close back above it
            int t = -1; string lvlName = ""; double lvl = double.NaN;
            for (int b = k + 1; b <= i - 1; b++)
            {
                bool pv = d > 0 ? x.S.L[b] <= pivot + p.PivotTouchAtr * x.Atr[b] : x.S.H[b] >= pivot - p.PivotTouchAtr * x.Atr[b];
                bool ema = d > 0 ? x.S.L[b] <= x.E20[b] : x.S.H[b] >= x.E20[b];
                if (pv || ema) { t = b; lvlName = pv ? "the old breakout pivot " + F(pivot) : "the EMA 20/50 zone"; lvl = pv ? pivot : double.NaN; break; }
            }
            s.Checks.Add(new Check("Pullback tested the level", t >= 0, true, t >= 0 ? "pulled back to " + lvlName : "no pullback to the pivot or EMA 20/50 yet"));
            double reclaim = MathX.Ok(lvl) ? lvl : x.E20[i];
            bool first = true;
            if (t >= 0) for (int b = t + 1; b <= i - 1; b++) if (d * (x.S.C[b] - (MathX.Ok(lvl) ? lvl : x.E20[b])) > 0 && d * (x.S.C[b] - x.E20[b]) > 0) first = false;
            bool closeBack = t >= 0 && d * (x.S.C[i] - reclaim) > 0 && d * (x.S.C[i] - x.E20[i]) > 0;
            bool rocUp = d * (x.RocF[i] - x.RocF[i - 1]) > 0;
            s.Checks.Add(new Check("Reclaim close", closeBack && first, true, !first ? "the first reclaim already happened - not the first pullback any more" : closeBack ? "closed back " + (d > 0 ? "above " : "below ") + F(reclaim) + " and the EMA 20" : "needs a completed close back " + (d > 0 ? "above " : "below ") + F(Math.Max(d * reclaim, d * x.E20[i]) * d) + " and the EMA 20"));
            s.Checks.Add(new Check("Short-term ROC turns", rocUp, true, "ROC(14) " + (rocUp ? "turned " + Direction.Word(d) : "has not turned " + Direction.Word(d) + " yet")));
            double ext = d > 0 ? double.MaxValue : double.MinValue; for (int b = Math.Max(k, (t >= 0 ? t : i) - 3); b <= i; b++) ext = d > 0 ? Math.Min(ext, x.S.L[b]) : Math.Max(ext, x.S.H[b]);
            double band = d > 0 ? x.BbLo[i] : x.BbUp[i], raw = d > 0 ? Math.Min(ext, band) : Math.Max(ext, band);
            s.Level = F(reclaim);
            s.Entry = x.S.C[i]; s.Stop = raw - d * Buf(c); s.Target = s.Entry + d * p.TrendTargetR * s.Risk; s.T1 = s.Entry + d * s.Risk;
            Finish(s, c, p.MinNetRTrend);
            s.Confirmation = "after the pullback, a completed close back " + (d > 0 ? "above " : "below ") + F(reclaim) + " and the EMA 20 with ROC(14) turning " + Direction.Word(d);
            s.Invalidation.Add("a close " + (d > 0 ? "below " : "above ") + (MathX.Ok(guardLvl) ? F(guardLvl) : "the EMA 100") + " (structure break) - cancel");
            s.Invalidation.Add("the stop " + F(s.Stop));
            s.Exit = "hard stop " + F(s.Stop) + ", target " + F(s.Target) + " (2x the stop distance), otherwise close at the end of the New York session. Never loosen the stop.";
            bool armed = g.Pass && g.BackOk && !broken && t >= 0 && first;
            s.State = s.CriticalPass ? SetupState.Confirmed : armed ? SetupState.Developing : SetupState.None;
            s.Waiting = s.State == SetupState.Developing ? "first pullback in progress at " + lvlName + "; waiting for " + s.Confirmation : null;
            return s;
        }

        // ============================================================ C: exhaustion reversal (playbook p.8)
        public static Setup Reversal(Ctx c, int d)
        {
            var x = c.X; int i = c.I; var p = c.P;
            var s = new Setup { Code = 'C', Strategy = "Trend reversal (exhaustion)", Tf = c.Tf, Dir = d, Index = i, BarTime = x.S.T[i], ProgressBars = p.ReversalProgressBars };
            if (i < 150 || c.Ju < 130) return s;
            int od = -d;   // the old trend we are fading
            // 1. established trend on the time frame above, which became extended (> 2 ATR from its EMA 50)
            double maxExt = 0; bool aligned = false;
            for (int j = Math.Max(0, c.Ju - 12); j <= c.Ju; j++)
            {
                maxExt = Math.Max(maxExt, od * ((od > 0 ? c.Up.S.H[j] : c.Up.S.L[j]) - c.Up.E50[j]) / c.Up.Atr[j]);
                if (od > 0 ? c.Up.E20[j] > c.Up.E50[j] && c.Up.E50[j] > c.Up.E100[j] : c.Up.E20[j] < c.Up.E50[j] && c.Up.E50[j] < c.Up.E100[j]) aligned = true;
            }
            bool extended = aligned && maxExt >= p.ExtendedAtr;
            s.Checks.Add(new Check("Extended " + c.UpName + " trend", extended, true, aligned ? string.Format("{0} {1}trend stretched {2:0.0} ATR from its EMA 50 (need {3:0.0})", c.UpName, od > 0 ? "up" : "down", maxExt, p.ExtendedAtr) : "no established " + c.UpName + " " + (od > 0 ? "up" : "down") + "trend to reverse"));
            // 2. divergence across two confirmed swing extremes: price makes a new extreme, ROC(14) or EMA20-EMA50 does not
            var ex = x.Known(i, od > 0, 2); bool div = false; string divTxt = "no divergence between the last two swing " + (od > 0 ? "highs" : "lows");
            if (ex.Count == 2 && i - ex[1].Index <= p.DivergenceLookback && od * (ex[1].Price - ex[0].Price) > 0)
            {
                bool rocDiv = od * (ex[1].Roc - ex[0].Roc) < 0, oscDiv = od * (ex[1].Osc - ex[0].Osc) < 0;
                if (rocDiv || oscDiv) { div = true; divTxt = string.Format("{0} {1} at {2} but {3} weaker", od > 0 ? "higher high" : "lower low", "", F(ex[1].Price), rocDiv && oscDiv ? "ROC(14) and EMA20-50 both" : rocDiv ? "ROC(14)" : "EMA20-50 oscillator").Replace("  ", " "); }
            }
            s.Checks.Add(new Check("Momentum divergence", div, true, divTxt));
            // 3. neckline: the latest confirmed swing on the other side after the divergence extreme; a close through it, then a failed retest
            Swing neck = null; if (ex.Count == 2) { var cand = x.Known(i, od < 0, 3).Where(z => z.Index > ex[0].Index).ToList(); if (cand.Count > 0) neck = cand[cand.Count - 1]; }
            int brk = -1; if (neck != null) for (int b = Math.Max(neck.Confirm, i - p.RetestBars - 6); b <= i; b++) if (d * (x.S.C[b] - neck.Price) > 0 && d * (x.S.C[b - 1] - neck.Price) <= 0) { brk = b; }
            s.Checks.Add(new Check("Neckline break", brk >= 0, true, neck == null ? "no neckline yet" : brk >= 0 ? "closed " + (d > 0 ? "above " : "below ") + "the neckline " + F(neck.Price) : "needs a completed close " + (d > 0 ? "above " : "below ") + F(neck.Price)));
            bool retest = false; double retestExt = double.NaN;
            if (brk >= 0 && brk < i && i - brk <= p.RetestBars)
            {
                bool earlier = false;
                for (int b = brk + 1; b < i; b++) if (d > 0 ? x.S.L[b] <= neck.Price + 0.1 * x.Atr[b] && x.S.C[b] > neck.Price : x.S.H[b] >= neck.Price - 0.1 * x.Atr[b] && x.S.C[b] < neck.Price) earlier = true;
                bool tested = d > 0 ? x.S.L[i] <= neck.Price + 0.1 * c.Atr : x.S.H[i] >= neck.Price - 0.1 * c.Atr;
                retest = !earlier && tested && d * (x.S.C[i] - neck.Price) > 0;
                retestExt = d > 0 ? x.S.L[i] : x.S.H[i];
            }
            s.Checks.Add(new Check("Retest fails", retest, true, retest ? "the retest of " + F(neck.Price) + " failed and closed back " + (d > 0 ? "above" : "below") : brk >= 0 ? "waiting for a retest of " + F(neck.Price) + " that closes back " + (d > 0 ? "above" : "below") + " it (no retest within " + p.RetestBars + " bars = pass)" : "comes after the neckline break"));
            bool widen = brk >= 1 && x.BbW[i] > x.BbW[brk - 1];
            s.Checks.Add(new Check("Volatility widening", widen, true, widen ? "band width wider than before the break" : "band width has not widened"));
            // optional evidence (not required): rejection candle
            bool rej = false;
            for (int b = Math.Max(1, i - 12); b <= i; b++) { double r = x.S.H[b] - x.S.L[b]; if (r > 0 && (od > 0 ? x.S.H[b] - Math.Max(x.S.O[b], x.S.C[b]) : Math.Min(x.S.O[b], x.S.C[b]) - x.S.L[b]) >= 0.5 * r) rej = true; }
            s.Checks.Add(new Check("Rejection candle", rej, false, rej ? "a long " + (od > 0 ? "upper" : "lower") + " wick at the extreme" : "no clear rejection candle (optional)"));
            // plan: stop beyond the failed retest or the opposite band (wider) + 0.1 ATR; target = nearest opposing level or 1.5R, whichever closer
            double band = d > 0 ? x.BbLo[i] : x.BbUp[i];
            double rawStop = MathX.Ok(retestExt) ? (d > 0 ? Math.Min(retestExt, band) : Math.Max(retestExt, band)) : band;
            s.Entry = x.S.C[i]; s.Stop = rawStop - d * Buf(c);
            double tR = s.Entry + d * p.ReversalTargetR * s.Risk, lvlT = d > 0 ? c.Lv.NextAbove(s.Entry + 0.2 * c.Atr) : c.Lv.NextBelow(s.Entry - 0.2 * c.Atr);
            s.Target = MathX.Ok(lvlT) && d * (lvlT - tR) < 0 ? lvlT : tR; s.T1 = s.Entry + d * s.Risk; s.Level = neck != null ? F(neck.Price) : "-";
            Finish(s, c, p.MinNetRReversal);
            s.Confirmation = "a close through the neckline, then a retest that closes back " + (d > 0 ? "above" : "below") + " it with widening volatility";
            s.Invalidation.Add("price closes back " + (d > 0 ? "below " : "above ") + (neck != null ? F(neck.Price) : "the neckline"));
            s.Invalidation.Add("no progress within " + p.ReversalProgressBars + " bars after entry - close it");
            s.Exit = "hard stop " + F(s.Stop) + ", target " + F(s.Target) + " (nearest opposing level or 1.5x the stop, whichever is closer); close if not progressing within " + p.ReversalProgressBars + " bars or at the session end. Risk 0.10%.";
            bool warn = extended && div;
            s.State = s.CriticalPass && g0(c, d) ? SetupState.Confirmed : warn ? SetupState.Developing : SetupState.None;
            s.Waiting = s.State == SetupState.Developing ? "exhaustion warning on the old " + (od > 0 ? "up" : "down") + "trend; waiting for " + (brk < 0 ? "a close through the neckline " + (neck != null ? F(neck.Price) : "") : "a failed retest of " + F(neck.Price)) : null;
            return s;
        }
        static bool g0(Ctx c, int d) { return true; }    // reversals are counter-trend by definition: no trend-score gate (playbook p.8)

        public static List<Setup> All(Ctx c)
        {
            var r = new List<Setup>();
            foreach (int d in new[] { 1, -1 })
            {
                if (c.P.UseBreakout && (c.Tf == Tf.H1 || c.P.UseBreakoutM15)) r.Add(Breakout(c, d));
                if (c.P.UseContinuation) r.Add(Continuation(c, d));
                if (c.P.UseReversal) r.Add(Reversal(c, d));
            }
            return r;
        }
    }
}
