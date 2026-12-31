// Gold Command Center - the analyst: combines regime, strategies, macro, score and risk into ONE plain-English decision.
// Order of authority (playbook): context -> regime -> direction -> trigger -> risk. Critical failures always override the score.
using System;
using System.Collections.Generic;
using System.Linq;

namespace FxIntel.GoldCommand
{
    public enum Status { BuyConfirmed, SellConfirmed, Wait, NoTrade, HighRisk, InsufficientData }

    public sealed class NewsItem { public DateTime TimeUtc; public string Title, Currency, Impact; }

    public sealed class Book { public Ind M15, H1, H4, D1; public Settings P; }

    /// <summary>What the plugin (or the harness) knows right now besides the bars.</summary>
    public sealed class MarketNow
    {
        public DateTime NowUtc, LastTickUtc; public double Bid, Ask, SpreadMedian = double.NaN;
        public List<NewsItem> News = new List<NewsItem>(); public bool CalendarOk; public string CalendarStatus = "";
        public MacroData Macro; public AccountState Acct; public SymbolSpec Spec; public bool MarketOpen = true;
        public double Mid { get { return (Bid + Ask) / 2; } }
        public double Spread { get { return Ask - Bid; } }
    }

    public sealed class ScoreLine { public string Name, Why; public double Pts, Max; }
    public sealed class ScoreCard
    {
        public List<ScoreLine> Lines = new List<ScoreLine>(); public double Total;
        public string Class { get { return Total < 4 ? "Avoid" : Total < 6 ? "Weak opportunity" : Total < 8 ? "Developing opportunity" : Total < 9.5 ? "Strong setup, subject to confirmation" : "Exceptional rule alignment"; } }
    }

    public sealed class ReversalWarning
    {
        public int TrendDir; public string Level = "Low"; public List<Tuple<bool, string>> Items = new List<Tuple<bool, string>>(); public string Summary, Health;
        public int Rank { get { return Level == "Low" ? 0 : Level == "Moderate" ? 1 : Level == "Elevated" ? 2 : 3; } }
    }

    public sealed class TfReport
    {
        public Tf Tf; public Ctx C; public List<Setup> Setups = new List<Setup>(); public Setup Best; public Gate GateBuy, GateSell; public ReversalWarning Rev;
        public string Status, Detail; public int Lean;
        public string Name { get { return Tf == Tf.M15 ? "M15" : "H1"; } }
    }

    public sealed class Report
    {
        public Status Status; public string Headline, Reason, WhatToChange; public int Dir;
        public ScoreCard Score; public Setup Chosen; public SizeResult Size; public TfReport M15, H1;
        public List<Factor> Factors = new List<Factor>(); public List<string> DataWarnings = new List<string>(), RiskWarnings = new List<string>();
        public List<NewsItem> Upcoming = new List<NewsItem>(); public string Session, SessionTable; public double RiskPctUsed;
        public List<Tuple<string, string, string>> Events = new List<Tuple<string, string, string>>();   // key, title, message
        public static string Text(Status s)
        {
            switch (s)
            {
                case Status.BuyConfirmed: return "BUY SETUP CONFIRMED";
                case Status.SellConfirmed: return "SELL SETUP CONFIRMED";
                case Status.Wait: return "WAIT FOR CONFIRMATION";
                case Status.NoTrade: return "NO TRADE";
                case Status.HighRisk: return "HIGH-RISK CONDITIONS";
                default: return "INSUFFICIENT MARKET DATA";
            }
        }
    }

    public static class Analyst
    {
        static string F(double v) { return MathX.Ok(v) ? v.ToString("F2") : "-"; }
        static string Sast(DateTime utc) { return Sessions.ToSast(utc).ToString("HH:mm"); }

        public static DateTime NyClose(DateTime utc)
        {
            double off = Sessions.NewYorkOffset(utc); var ny = utc.AddHours(off); var close = ny.Date.AddHours(17).AddHours(-off);
            return close <= utc.AddMinutes(-1) ? close.AddDays(1) : close;
        }
        /// <summary>No new entries in the last hour before the New York close (trades are liquidated there), on weekends, or Friday late.</summary>
        public static string SessionBlock(DateTime utc)
        {
            if (utc.DayOfWeek == DayOfWeek.Saturday || (utc.DayOfWeek == DayOfWeek.Sunday && utc.Hour < 22)) return "market closed for the weekend";
            var close = NyClose(utc); double mins = (close - utc).TotalMinutes;
            if (mins >= 0 && mins < 60) return "less than an hour before the New York close (" + Sast(close) + " SAST), when open trades are closed";
            if (mins > 22 * 60) return "between the New York close and the Asian open";
            return null;
        }

        public static bool NewsWindow(MarketNow m, Settings p, DateTime utc, out NewsItem hit)
        {
            hit = null; if (m.News == null) return false;
            foreach (var n in m.News)
            {
                if (n.Currency != "USD" || !string.Equals(n.Impact, "High", StringComparison.OrdinalIgnoreCase)) continue;
                double mins = (n.TimeUtc - utc).TotalMinutes;
                if (mins <= p.NewsBlackoutBeforeMin && mins >= -p.NewsBlackoutAfterMin) { hit = n; return true; }
            }
            return false;
        }

        // ------------------------------------------------------------------ one time frame
        public static TfReport TfAt(Book b, Tf tf, int i, MarketNow m)
        {
            var p = b.P; var X = tf == Tf.M15 ? b.M15 : b.H1; var Up = tf == Tf.M15 ? b.H1 : b.H4; var Back = tf == Tf.M15 ? b.H4 : b.D1;
            var r = new TfReport { Tf = tf };
            if (i < X.WarmBars) { r.Status = "Loading history"; r.Detail = "needs " + X.WarmBars + " closed bars"; return r; }
            var closeT = X.S.CloseTime(i);
            var c = new Ctx { Tf = tf, X = X, I = i, Up = Up, Ju = Up.S.LastClosedAt(closeT), Back = Back, Jb = Back.S.LastClosedAt(closeT), D1 = b.D1, Jd = b.D1.S.LastClosedAt(closeT), P = p };
            c.CostPerOz = m != null && m.Spec != null ? Math.Max(0, m.Spread) + m.Spec.CommissionUsdPerOzRoundTrip(X.S.C[i]) + p.SlippageUsd : 0.35 + p.SlippageUsd;
            c.Th = TrendHealth.At(X, i, Back, c.Jb, p); c.S = Structure.At(X, i); c.Dir = Direction.Of(X, i, c.S);
            c.UpDir = c.Ju >= 120 ? Direction.Of(Up, c.Ju, Structure.At(Up, c.Ju)) : double.NaN; c.Dv = Divergence.At(X, i, p);
            NewsItem nh; bool news = m != null && NewsWindow(m, p, m.NowUtc, out nh);
            c.Rg = RegimeInfo.At(X, i, c.Th, c.Dir, c.S, c.Dv, news, p); c.Lv = Levels.At(X, i, b.D1.S, c.Jd); c.Ladder = Direction.Ladder(b.D1, c.Jd);
            r.C = c; r.Setups = Strategies.All(c); r.GateBuy = Gate.For(c, 1); r.GateSell = Gate.For(c, -1);
            r.Best = r.Setups.Where(s => s.State == SetupState.Confirmed).OrderByDescending(s => s.NetR).FirstOrDefault()
                  ?? r.Setups.Where(s => s.State == SetupState.Developing).OrderBy(s => s.Code == 'C' ? 1 : 0).ThenByDescending(s => s.Checks.Count(z => z.Pass)).FirstOrDefault();
            r.Lean = r.GateBuy.Pass && !r.GateSell.Pass ? 1 : r.GateSell.Pass && !r.GateBuy.Pass ? -1 : Direction.Sign(c.Dir);
            r.Rev = Reversal(r);
            r.Status = r.Best == null ? "No setup" : r.Best.State == SetupState.Confirmed ? r.Best.Side + " " + r.Best.Strategy + " confirmed" : r.Best.Side + " " + r.Best.Strategy + " developing";
            return r;
        }

        // ------------------------------------------------------------------ reversal warning system
        static ReversalWarning Reversal(TfReport r)
        {
            var c = r.C; var x = c.X; int i = c.I; var w = new ReversalWarning();
            int td = Direction.Sign(c.Dir) != 0 ? Direction.Sign(c.Dir) : Direction.Sign(c.UpDir); w.TrendDir = td;
            if (td == 0) { w.Summary = "no clear trend, so there is nothing to reverse"; w.Health = "No trend"; return w; }
            double thNow = c.Th.Index; var th10 = i >= 12 ? TrendHealth.At(x, i - 10, c.Back, c.Back.S.LastClosedAt(x.S.CloseTime(i - 10)), c.P) : null;
            bool healthFalling = th10 != null && MathX.Ok(th10.Index) && MathX.Ok(thNow) && thNow < th10.Index - 60;
            bool momWeak = td * (x.RocF[i] - x.RocF[i - 5]) < 0 && td * x.RocF[i] < td * x.RocF[Math.Max(0, i - 10)];
            bool div = c.Dv.Dir == -td;
            double ext = td * (x.S.C[i] - x.E50[i]) / x.Atr[i]; bool over = ext >= c.P.ExtendedAtr;
            bool failedCont = false; for (int k = Math.Max(22, i - 10); k <= i - 1; k++) { double piv = td > 0 ? x.HiN[k] : x.LoN[k]; if (td * (x.S.C[k] - piv) > 0) { for (int q = k + 1; q <= Math.Min(i, k + 3); q++) if (td * (x.S.C[q] - piv) < 0) failedCont = true; } }
            bool srBreak = td > 0 ? c.S.BrokeDown : c.S.BrokeUp;
            int against = 0; for (int k = i - 4; k <= i; k++) if (td * (x.S.C[k] - x.S.O[k]) < 0) against++;
            bool pressure = td * (x.Pdi[i] - x.Mdi[i]) < 0 || against >= 4;
            string tw = td > 0 ? "uptrend" : "downtrend";
            w.Items.Add(Tuple.Create(healthFalling, healthFalling ? string.Format("trend health fell from {0:0} to {1:0} over 10 bars", th10.Index, thNow) : "trend health steady"));
            w.Items.Add(Tuple.Create(momWeak, momWeak ? "momentum (ROC 14) is fading" : "momentum still with the trend"));
            w.Items.Add(Tuple.Create(div, div ? c.Dv.Text : "no divergence against the " + tw));
            w.Items.Add(Tuple.Create(over, string.Format("price {0:0.0} ATR from its EMA 50{1}", ext, over ? " - overextended" : "")));
            w.Items.Add(Tuple.Create(failedCont, failedCont ? "a recent push to a new " + (td > 0 ? "high" : "low") + " failed and fell back" : "no failed continuation"));
            w.Items.Add(Tuple.Create(srBreak, srBreak ? "closed through the last swing " + (td > 0 ? "low" : "high") + " (support/resistance break)" : "last swing " + (td > 0 ? "low" : "high") + " still holding"));
            w.Items.Add(Tuple.Create(pressure, pressure ? "counter-trend pressure: " + (td * (x.Pdi[i] - x.Mdi[i]) < 0 ? "the opposite DMI line is on top" : "4 of the last 5 bars closed against the trend") : "no unusual counter-trend pressure"));
            int n = w.Items.Count(t => t.Item1);
            var rev = r.Setups.FirstOrDefault(s => s.Code == 'C' && s.Dir == -td && s.State == SetupState.Confirmed);
            w.Level = rev != null ? "Structurally confirmed" : srBreak && (div || failedCont || over) ? "Elevated" : n >= 3 ? "Elevated" : n == 2 ? "Moderate" : "Low";
            w.Health = c.Th.Class;
            w.Summary = w.Level == "Structurally confirmed" ? "the " + tw + " has reversed: neckline broken and the retest failed"
                      : w.Level == "Elevated" ? "the " + tw + " is under real pressure, but a reversal is NOT confirmed until the neckline breaks and a retest fails"
                      : w.Level == "Moderate" ? "early warning signs in the " + tw + "; a normal pullback is still the likelier reading" : "the " + tw + " looks healthy";
            return w;
        }

        // ------------------------------------------------------------------ opportunity score (0-10)
        public static ScoreCard Score(Book b, TfReport r, Setup s, int d, List<Factor> fs, MarketNow m, ReversalWarning rw)
        {
            var sc = new ScoreCard(); var c = r.C; var p = b.P; bool rev = s != null && s.Code == 'C';
            Action<string, double, double, string> add = (n, v, max, wy) => sc.Lines.Add(new ScoreLine { Name = n, Pts = Math.Round(Math.Max(0, Math.Min(1, v)) * max, 2), Max = max, Why = wy });
            // 1 trend strength (Trend Health Index)
            string cls = c.Th.Class; double ts = rev ? (cls == "Extended trend" ? 1 : cls == "Dominant trend" ? 0.6 : 0.3) : s != null && s.Code == 'A' ? (cls == "Emerging trend" ? 1 : cls == "Dominant trend" ? 0.9 : cls == "Extended trend" ? 0.3 : 0.2) : (cls == "Dominant trend" ? 1 : cls == "Emerging trend" ? 0.6 : cls == "Extended trend" ? 0.4 : 0.1);
            add("Trend strength", ts, 1.25, string.Format("Trend Health {0:0} ({1}){2}", c.Th.Index, cls, c.Th.InSync ? ", short and long term in sync" : ""));
            // 2 multi-time-frame alignment (D1 ladder, H4, H1, M15)
            var dirs = new List<Tuple<string, int>> { Tuple.Create("D1", c.Ladder) };
            int j4 = b.H4.S.LastClosedAt(c.X.S.CloseTime(c.I)), j1 = b.H1.S.LastClosedAt(c.X.S.CloseTime(c.I)), j15 = b.M15.S.LastClosedAt(c.X.S.CloseTime(c.I));
            Func<Ind, int, int> dirOf = (x, j) => j >= 120 ? Direction.Sign(Direction.Of(x, j, Structure.At(x, j))) : 0;
            dirs.Add(Tuple.Create("H4", dirOf(b.H4, j4))); dirs.Add(Tuple.Create("H1", dirOf(b.H1, j1))); dirs.Add(Tuple.Create("M15", dirOf(b.M15, j15)));
            double[] wts = { 0.3, 0.3, 0.2, 0.2 }; double al = 0; for (int k = 0; k < 4; k++) al += wts[k] * (dirs[k].Item2 == d ? 1 : dirs[k].Item2 == 0 ? 0.4 : 0);
            if (rev) al = 0.5 * (dirs[3].Item2 == d ? 1 : 0) + 0.5 * (dirs[2].Item2 != -d ? 1 : 0);
            add("Time-frame alignment", al, 1.25, string.Join("  ", dirs.Select(t => t.Item1 + " " + Direction.Arrow(t.Item2))));
            // 3 structure
            double st = rev ? (s.Checks.Any(z => z.Name == "Neckline break" && z.Pass) ? 1 : 0.2) : c.S.State == d ? 1 : c.S.State == 0 ? 0.4 : 0;
            add("Market structure", st, 1.25, c.S.Text);
            // 4 momentum (playbook 4-point scores, not double-counting the EMA order used above more than once)
            var g = d > 0 ? r.GateBuy : r.GateSell; double mo = rev ? ((c.Dv.Dir == d ? 0.5 : 0) + (d * c.X.RocF[c.I] > 0 ? 0.5 : 0)) : (g.ScoreX + g.ScoreUp) / 8.0;
            add("Momentum", mo, 1.0, rev ? (c.Dv.Dir == d ? "divergence in its favour" : "no divergence") + ", ROC " + c.X.RocF[c.I].ToString("+0.00;-0.00") + "%" : string.Format("trend score {0}/4 ({1}) and {2}/4 ({3})", g.ScoreUp, r.Tf == Tf.M15 ? "H1" : "H4", g.ScoreX, r.Name));
            // 5-6 fundamental / intermarket
            double fn = Macro.Net(fs, "Fundamental"), im = Macro.Net(fs.Where(f => f.Group != "Fundamental"), "Intermarket"), po = Macro.Net(fs, "Positioning");
            add("Fundamental backdrop", MathX.Ok(fn) ? (fn + 1) / 2 : 0.5, 0.75, MathX.Ok(fn) ? string.Format("{0} supportive, {1} contradictory", fs.Count(f => f.Group == "Fundamental" && f.Status == FactorStatus.Supportive), fs.Count(f => f.Group == "Fundamental" && f.Status == FactorStatus.Contradictory)) : "fundamental data unavailable - counted as neutral");
            double imAll = MathX.Ok(im) && MathX.Ok(po) ? 0.75 * im + 0.25 * po : MathX.Ok(im) ? im : po;
            add("Intermarket confirmation", MathX.Ok(imAll) ? (imAll + 1) / 2 : 0.5, 0.75, MathX.Ok(im) ? string.Format("{0} supportive, {1} contradictory", fs.Count(f => f.Group != "Fundamental" && f.Status == FactorStatus.Supportive), fs.Count(f => f.Group != "Fundamental" && f.Status == FactorStatus.Contradictory)) : "intermarket data unavailable - counted as neutral");
            // 7 entry timing
            double et = 0; string ew = "no entry trigger";
            if (s != null && s.State == SetupState.Confirmed) { bool fresh = m == null || d * (m.Mid - s.MaxEntry) <= 0; et = fresh ? 1 : 0.2; ew = fresh ? "trigger confirmed on the last closed bar, price still near it" : "trigger confirmed but price has already run away"; }
            else if (s != null && s.State == SetupState.Developing) { et = 0.4; ew = "setup developing, trigger not yet confirmed"; }
            add("Entry timing", et, 1.25, ew);
            // 8 volatility
            double ar = MathX.Ok(c.X.AtrMed[c.I]) ? c.X.Atr[c.I] / c.X.AtrMed[c.I] : 1, vs = ar >= 0.7 && ar <= 1.6 ? 1 : ar < 0.5 || ar > p.HighVolAtrRatio ? 0 : 0.5;
            if (s != null && s.Code == 'A' && c.X.BbW[c.I] > c.X.BbW[c.I - 1]) vs = Math.Min(1, vs + 0.2);
            add("Volatility", vs, 0.75, string.Format("ATR {0:0.0}x its normal level", ar));
            // 9 reward:risk after costs
            double rr = s != null ? s.NetR : double.NaN, need = rev ? p.MinNetRReversal : p.MinNetRTrend;
            add("Reward to risk (net)", !MathX.Ok(rr) ? 0 : rr >= need + 0.4 ? 1 : rr >= need ? 0.7 : rr >= 1 ? 0.3 : 0, 1.0, MathX.Ok(rr) ? rr.ToString("0.00") + " R after costs" : "no plan yet");
            // 10 reversal and execution risk
            double ex = 1; var why = new List<string>();
            if (rw != null && rw.TrendDir == d && rw.Rank >= 2) { ex -= 0.5; why.Add("reversal warning " + rw.Level.ToLower()); }
            if (m != null && MathX.Ok(m.SpreadMedian) && m.Spread > 1.5 * m.SpreadMedian) { ex -= 0.5; why.Add("spread wider than usual"); }
            NewsItem nx = m == null ? null : m.News.Where(n => n.Currency == "USD" && string.Equals(n.Impact, "High", StringComparison.OrdinalIgnoreCase) && n.TimeUtc > m.NowUtc && n.TimeUtc < m.NowUtc.AddHours(2)).OrderBy(n => n.TimeUtc).FirstOrDefault();
            if (nx != null) { ex -= 0.25; why.Add("high-impact news at " + Sast(nx.TimeUtc) + " SAST"); }
            add("Reversal & execution risk", ex, 0.75, why.Count == 0 ? "no extra risk flags" : string.Join(", ", why));
            sc.Total = Math.Round(sc.Lines.Sum(l => l.Pts), 1);
            return sc;
        }

        // ------------------------------------------------------------------ the decision
        public static Report Analyze(Book b, MarketNow m) { return Analyze(b, m, b.M15.S.N - 1, b.H1.S.N - 1); }

        public static Report Analyze(Book b, MarketNow m, int i15, int i1)
        {
            var p = b.P; var rep = new Report(); var now = m.NowUtc;
            rep.Session = Sessions.Of(now); rep.SessionTable = Sessions.Table(now);
            rep.Upcoming = (m.News ?? new List<NewsItem>()).Where(n => n.Currency == "USD" && string.Equals(n.Impact, "High", StringComparison.OrdinalIgnoreCase) && n.TimeUtc >= now.AddMinutes(-p.NewsBlackoutAfterMin) && n.TimeUtc <= now.AddHours(48)).OrderBy(n => n.TimeUtc).ToList();
            // ---------- data quality
            bool barsOk = i15 >= b.M15.WarmBars && i1 >= b.H1.WarmBars && b.H4.S.N >= b.H4.WarmBars && b.D1.S.N >= 210;
            if (!barsOk) rep.DataWarnings.Add(string.Format("not enough closed bars yet (M15 {0}, H1 {1}, H4 {2}, D1 {3}; need about 220 each, D1 210)", i15 + 1, i1 + 1, b.H4.S.N, b.D1.S.N));
            bool quoteOk = m.Bid > 0 && m.Ask > m.Bid * 0.99 && (!m.MarketOpen || (now - m.LastTickUtc).TotalMinutes <= 5);
            if (!quoteOk) rep.DataWarnings.Add("no fresh gold quote for " + (now - m.LastTickUtc).TotalMinutes.ToString("0") + " minutes");
            if (barsOk && m.MarketOpen && (now - b.M15.S.CloseTime(i15)).TotalMinutes > 35) { rep.DataWarnings.Add("15-minute bars are not up to date (last close " + Sast(b.M15.S.CloseTime(i15)) + " SAST)"); quoteOk = false; }
            if (!barsOk || !quoteOk)
            {
                rep.Status = Status.InsufficientData; rep.Headline = Report.Text(rep.Status);
                rep.Reason = string.Join("; ", rep.DataWarnings); rep.WhatToChange = "wait for cTrader to load more history / reconnect the price feed"; return rep;
            }
            rep.M15 = TfAt(b, Tf.M15, i15, m); rep.H1 = TfAt(b, Tf.H1, i1, m);
            // ---------- macro (judged for the lean of the higher time frame; re-judged for a setup's direction below)
            int lean = rep.H1.Lean != 0 ? rep.H1.Lean : rep.M15.Lean;
            rep.Factors = m.Macro != null ? Macro.Evaluate(m.Macro, lean, p) : new List<Factor>();
            var missing = Macro.MissingEssential(rep.Factors).Select(f => f.Name + " (" + f.StatusText.ToLower() + ")").ToList();
            if (p.RequireNewsCalendar && !m.CalendarOk) missing.Add("economic calendar (" + (string.IsNullOrEmpty(m.CalendarStatus) ? "not loaded" : m.CalendarStatus) + ")");
            if (missing.Count > 0) rep.DataWarnings.Add("essential data missing: " + string.Join(", ", missing));
            // ---------- high-risk conditions
            NewsItem hit; if (NewsWindow(m, p, now, out hit)) rep.RiskWarnings.Add(string.Format("high-impact US news: {0} at {1} SAST (no new trades {2:0} min before to {3:0} min after)", hit.Title, Sast(hit.TimeUtc), p.NewsBlackoutBeforeMin, p.NewsBlackoutAfterMin));
            if (m.Spread > p.MaxSpreadUsd) rep.RiskWarnings.Add(string.Format("spread ${0:0.00} is above the ${1:0.00} limit", m.Spread, p.MaxSpreadUsd));
            else if (MathX.Ok(m.SpreadMedian) && m.SpreadMedian > 0 && m.Spread > p.MaxSpreadVsMedian * m.SpreadMedian) rep.RiskWarnings.Add(string.Format("spread ${0:0.00} is {1:0.0}x its normal ${2:0.00}", m.Spread, m.Spread / m.SpreadMedian, m.SpreadMedian));
            foreach (var t in new[] { rep.H1, rep.M15 }) if (t.C != null && t.C.Rg.R == Regime.HighVolatility && (hit == null)) rep.RiskWarnings.Add(t.Name + " volatility: " + t.C.Rg.Why);
            string brake = m.Acct != null ? m.Acct.Brake(p) : null; if (brake != null) rep.RiskWarnings.Add(brake);
            if (rep.RiskWarnings.Count > 0)
            {
                rep.Status = Status.HighRisk; rep.Headline = Report.Text(rep.Status); rep.Reason = string.Join("; ", rep.RiskWarnings.Distinct());
                rep.WhatToChange = hit != null ? "wait until " + Sast(hit.TimeUtc.AddMinutes(p.NewsBlackoutAfterMin)) + " SAST and let the market show its reaction" : brake != null ? "no new trades until the brake resets" : "wait for spreads and volatility to return to normal";
                string why = rep.Reason, what = rep.WhatToChange; rep.Dir = lean;
                Pick(b, rep, m, missing);                                   // still show the plan that is being blocked
                rep.Status = Status.HighRisk; rep.Headline = Report.Text(rep.Status); rep.Reason = why + (rep.Chosen != null && rep.Chosen.State == SetupState.Confirmed ? " - a " + rep.Chosen.Side.ToLower() + " " + rep.Chosen.Strategy.ToLower() + " triggered but is blocked by this" : "");
                rep.WhatToChange = what; rep.Events.Clear(); return rep;
            }
            Pick(b, rep, m, missing);
            return rep;
        }

        static void Pick(Book b, Report rep, MarketNow m, List<string> missing)
        {
            var p = b.P; var now = m.NowUtc; string sessBlock = SessionBlock(now);
            if (sessBlock == null && p.LondonNewYorkOnly && !(rep.Session == "London" || rep.Session == "New York" || rep.Session == "London/New York")) sessBlock = "outside the London / New York trading window (" + rep.Session.ToLower() + ")";
            var cands = new List<Tuple<TfReport, Setup, ScoreCard, List<Factor>, string>>();
            foreach (var t in new[] { rep.H1, rep.M15 })
                foreach (var s in t.Setups.Where(z => z.State == SetupState.Confirmed))
                {
                    var fs = m.Macro != null ? Macro.Evaluate(m.Macro, s.Dir, p) : new List<Factor>();
                    var sc = Score(b, t, s, s.Dir, fs, m, t.Rev); string block = null;
                    double macroNet = MathX.Mean(new[] { Macro.Net(fs, "Fundamental"), Macro.Net(fs, "Intermarket") });
                    if (s.Dir * (m.Mid - s.MaxEntry) > 0) block = "price has already run more than 0.5 ATR past the signal (beyond " + F(s.MaxEntry) + ") - do not chase; wait for a pullback";
                    else if (s.Dir * (m.Mid - s.Stop) <= 0) block = "price is already beyond the stop - the setup failed";
                    else if (s.Code != 'C' && MathX.Ok(macroNet) && macroNet <= -0.34) block = "the macro backdrop is clearly against it";
                    else if (sc.Total < p.MinScoreConfirm) block = string.Format("opportunity score {0:0.0} is below the {1:0.0} needed", sc.Total, p.MinScoreConfirm);
                    else if (sessBlock != null) block = sessBlock;
                    cands.Add(Tuple.Create(t, s, sc, fs, block));
                }
            var ok = cands.Where(c => c.Item5 == null).OrderByDescending(c => c.Item3.Total).ToList();
            if (ok.Count > 0)
            {
                if (ok.Select(c => c.Item2.Dir).Distinct().Count() > 1)
                {
                    rep.Status = Status.Wait; rep.Headline = Report.Text(rep.Status); rep.Dir = 0;
                    rep.Reason = "the 15-minute and 1-hour charts are giving opposite confirmed signals"; rep.WhatToChange = "wait until both time frames agree on one direction"; rep.Score = ok[0].Item3; return;
                }
                var best = ok[0]; rep.Chosen = best.Item2; rep.Score = best.Item3; rep.Factors = best.Item4; rep.Dir = best.Item2.Dir;
                double riskPct = best.Item2.Reversal ? p.RiskPercentReversal : p.RiskPercentTrend; rep.RiskPctUsed = riskPct;
                if (m.Spec != null && m.Acct != null)
                {
                    double room = p.MaxOpenGoldRiskPercent - (m.Acct.Balance > 0 ? 100 * m.Acct.OpenGoldRiskMoney / m.Acct.Balance : 0); riskPct = Math.Min(riskPct, Math.Max(0, room)); rep.RiskPctUsed = riskPct;
                    rep.Size = Risk.Size(m.Spec, m.Acct.Equity, riskPct, m.Mid, best.Item2.Stop, best.Item2.CostPerOz, best.Item2.Dir);
                }
                if (missing.Count > 0)
                {
                    rep.Status = Status.InsufficientData; rep.Headline = Report.Text(rep.Status);
                    rep.Reason = best.Item2.Side + " " + best.Item2.Strategy + " on " + best.Item1.Name + " passed its chart rules, but it cannot be fully confirmed because essential data is missing: " + string.Join(", ", missing);
                    rep.WhatToChange = "restore the missing feed(s) (see Data status) - or switch that requirement off in Settings if you accept trading without it"; return;
                }
                if (rep.Size != null && !rep.Size.Ok)
                {
                    rep.Status = Status.Wait; rep.Headline = Report.Text(rep.Status); rep.Reason = "the setup is valid but " + rep.Size.Note; rep.WhatToChange = "a closer stop or a larger account is needed for this setup"; return;
                }
                rep.Status = best.Item2.Dir > 0 ? Status.BuyConfirmed : Status.SellConfirmed; rep.Headline = Report.Text(rep.Status);
                rep.Reason = string.Format("{0} on the {1} chart: {2}. Score {3:0.0}/10 ({4}).", best.Item2.Strategy, best.Item1.Name, string.Join("; ", best.Item2.Checks.Where(z => z.Pass && z.Critical).Take(3).Select(z => z.Text)), rep.Score.Total, rep.Score.Class);
                rep.WhatToChange = "it stops being valid if " + string.Join(", or ", best.Item2.Invalidation);
                rep.Events.Add(Tuple.Create("conf:" + best.Item1.Name + ":" + best.Item2.Code + ":" + best.Item2.Dir + ":" + best.Item2.BarTime.Ticks, best.Item2.Side + " setup confirmed (" + best.Item1.Name + ")", best.Item2.Strategy + ": entry about " + F(m.Mid) + ", stop " + F(best.Item2.Stop) + ", target " + F(best.Item2.Target)));
                return;
            }
            if (cands.Count > 0)
            {
                var c = cands.OrderByDescending(z => z.Item3.Total).First(); rep.Chosen = c.Item2; rep.Score = c.Item3; rep.Factors = c.Item4; rep.Dir = c.Item2.Dir;
                rep.Status = Status.Wait; rep.Headline = Report.Text(rep.Status);
                rep.Reason = c.Item2.Side + " " + c.Item2.Strategy + " on " + c.Item1.Name + " triggered, but " + c.Item5;
                rep.WhatToChange = c.Item5.StartsWith("opportunity score") ? "more of the score items need to line up (see the score breakdown)" : c.Item5.Contains("run") ? "wait for the first pullback (setup B) instead of chasing" : "conditions must change before entering";
                return;
            }
            // developing
            var dev = new[] { rep.H1, rep.M15 }.Where(t => t.Best != null && t.Best.State == SetupState.Developing).Select(t => Tuple.Create(t, t.Best)).ToList();
            if (dev.Count > 0)
            {
                var dv = dev.OrderBy(z => z.Item2.Code == 'C' ? 1 : 0).First(); var fs = m.Macro != null ? Macro.Evaluate(m.Macro, dv.Item2.Dir, p) : new List<Factor>();
                rep.Chosen = dv.Item2; rep.Score = Score(b, dv.Item1, dv.Item2, dv.Item2.Dir, fs, m, dv.Item1.Rev); rep.Factors = fs; rep.Dir = dv.Item2.Dir;
                rep.Status = Status.Wait; rep.Headline = Report.Text(rep.Status);
                rep.Reason = "a possible " + dv.Item2.Side.ToLower() + " (" + dv.Item2.Strategy.ToLower() + ") is forming on the " + dv.Item1.Name + " chart";
                var missingChecks = dv.Item2.Failed.Where(z => z.Critical).Select(z => z.Text).ToList();
                rep.WhatToChange = "it needs " + (dv.Item2.Waiting ?? string.Join("; ", missingChecks)) + (missingChecks.Count > 0 ? ". Still missing: " + string.Join("; ", missingChecks.Take(3)) : "");
                if (rep.Score.Total >= p.MinScoreConfirm) rep.Events.Add(Tuple.Create("dev:" + dv.Item1.Name + ":" + dv.Item2.Code + ":" + dv.Item2.Dir + ":" + Sessions.SastDay(dv.Item2.BarTime).Ticks + ":" + (dv.Item2.Level ?? ""), "Setup developing (" + dv.Item1.Name + ")", dv.Item2.Side + " " + dv.Item2.Strategy + " - score " + rep.Score.Total.ToString("0.0") + "/10. " + (dv.Item2.Waiting ?? "")));
                return;
            }
            // nothing: explain why
            rep.Status = Status.NoTrade; rep.Headline = Report.Text(rep.Status); rep.Dir = rep.H1.Lean;
            var h = rep.H1; var g = h.GateBuy.ScoreX + h.GateBuy.ScoreUp >= h.GateSell.ScoreX + h.GateSell.ScoreUp ? h.GateBuy : h.GateSell; int gd = g == h.GateBuy ? 1 : -1;
            rep.Reason = h.C.Rg.Text + " on the 1-hour chart (" + h.C.Rg.Why + "); " + (sessBlock != null ? sessBlock : "no setup is forming");
            rep.WhatToChange = g.Pass ? "the trend gate passes for " + (gd > 0 ? "buys" : "sells") + " - wait for compression then a breakout, or the first pullback after one"
                : "for " + (gd > 0 ? "buys" : "sells") + ": " + g.Why + " (needs 3/4 on both, EMAs 20/50/100 stacked)";
            rep.Score = Score(b, h, null, gd, rep.Factors, m, h.Rev);
        }
    }
}
