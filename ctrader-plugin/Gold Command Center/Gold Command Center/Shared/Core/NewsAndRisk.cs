using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace FxIntel.Core
{
    public sealed class NewsEvent
    {
        public DateTime TimeUtc;
        public string Currency;
        public string Impact; // High / Medium / Low
        public string Title;
    }

    /// <summary>
    /// Economic calendar from a CSV the user maintains (or an external feed writing the same file).
    /// Format per line: yyyy-MM-dd HH:mm,CUR,Impact,Title   (time in UTC). Lines starting with # are ignored.
    /// The engine never pretends to know about news: if nothing is loaded, Status says so.
    /// </summary>
    public sealed class NewsCalendar
    {
        public readonly List<NewsEvent> Events = new List<NewsEvent>();
        public string Source = "none";
        public bool Loaded { get { return Events.Count > 0; } }

        /// <summary>Union of two calendars (e.g. the automatic feed plus the user's manual CSV), de-duplicated.</summary>
        public static NewsCalendar Combine(NewsCalendar a, NewsCalendar b)
        {
            var c = new NewsCalendar();
            var seen = new HashSet<string>();
            foreach (var cal in new[] { a, b })
            {
                if (cal == null) continue;
                foreach (var e in cal.Events)
                    if (seen.Add(e.TimeUtc.ToString("yyyyMMddHHmm") + e.Currency + e.Title)) c.Events.Add(e);
            }
            c.Events.Sort((x, y) => x.TimeUtc.CompareTo(y.TimeUtc));
            var names = new List<string>();
            if (a != null && a.Loaded) names.Add(a.Source);
            if (b != null && b.Loaded) names.Add(b.Source);
            c.Source = names.Count == 0 ? "none" : string.Join(" + ", names.ToArray());
            return c;
        }

        public static NewsCalendar FromEvents(List<NewsEvent> events, string source)
        {
            var c = new NewsCalendar { Source = source };
            c.Events.AddRange(events);
            c.Events.Sort((x, y) => x.TimeUtc.CompareTo(y.TimeUtc));
            return c;
        }

        public static NewsCalendar FromCsv(string path, List<string> warnings)
        {
            var cal = new NewsCalendar();
            if (path == null || !File.Exists(path)) return cal;
            cal.Source = Path.GetFileName(path);
            int ln = 0;
            foreach (var raw in File.ReadAllLines(path))
            {
                ln++;
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                var p = line.Split(new[] { ',' }, 4);
                if (p.Length < 3) { if (warnings != null) warnings.Add("news line " + ln + " skipped"); continue; }
                DateTime t;
                if (!DateTime.TryParseExact(p[0].Trim(), "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out t))
                { if (warnings != null) warnings.Add("news line " + ln + ": bad time"); continue; }
                cal.Events.Add(new NewsEvent { TimeUtc = t, Currency = p[1].Trim().ToUpperInvariant(), Impact = p[2].Trim(), Title = p.Length > 3 ? p[3].Trim() : "" });
            }
            cal.Events.Sort((a, b) => a.TimeUtc.CompareTo(b.TimeUtc));
            return cal;
        }

        /// <summary>"OK", "OFF" (nothing loaded) or "STALE" (no events after now: file not updated).</summary>
        public string Status(DateTime nowUtc)
        {
            if (!Loaded) return "OFF";
            return Events[Events.Count - 1].TimeUtc < nowUtc ? "STALE" : "OK";
        }

        public NewsEvent BlockingEvent(SymbolInfo sym, DateTime nowUtc, int minutesBefore, int minutesAfter)
        {
            foreach (var e in Events)
            {
                if (!string.Equals(e.Impact, "High", StringComparison.OrdinalIgnoreCase)) continue;
                if (e.Currency != sym.BaseCurrency && e.Currency != sym.QuoteCurrency) continue;
                if (nowUtc >= e.TimeUtc.AddMinutes(-minutesBefore) && nowUtc <= e.TimeUtc.AddMinutes(minutesAfter)) return e;
            }
            return null;
        }

        public NewsEvent NextEvent(SymbolInfo sym, DateTime nowUtc)
        {
            foreach (var e in Events)
                if (e.TimeUtc >= nowUtc && string.Equals(e.Impact, "High", StringComparison.OrdinalIgnoreCase) &&
                    (e.Currency == sym.BaseCurrency || e.Currency == sym.QuoteCurrency)) return e;
            return null;
        }
    }

    public sealed class OpenRisk
    {
        public string Symbol, BaseCurrency, QuoteCurrency;
        public Direction Direction;
        public double RiskPercent; // % of equity at risk to the stop (if no stop: treated as the full per-trade risk)
    }

    /// <summary>
    /// Account state supplied by the host (plugin or cBot). The engine uses it to enforce
    /// discipline rules that never loosen after losses: no recovery sizing, daily limits, pauses.
    /// </summary>
    public sealed class RiskState
    {
        public bool AccountDataAvailable;
        public double Equity, PeakEquity;
        public double RealisedTodayPercent;  // negative = loss
        public int ConsecutiveLosses;
        public DateTime LastLossTimeUtc = DateTime.MinValue;
        public int TradesToday;
        public List<OpenRisk> Open = new List<OpenRisk>();

        public List<GateResult> Gates(Settings s, DateTime nowUtc)
        {
            var g = new List<GateResult>();
            if (!AccountDataAvailable) { g.Add(new GateResult("Risk limits", true, "account data unavailable, limits not checked")); return g; }
            g.Add(new GateResult("Daily loss", RealisedTodayPercent > -s.DailyLossLimitPercent,
                string.Format("{0:0.00}% today (limit -{1:0.0}%)", RealisedTodayPercent, s.DailyLossLimitPercent)));
            double dd = PeakEquity > 0 ? 100 * (PeakEquity - Equity) / PeakEquity : 0;
            g.Add(new GateResult("Drawdown", dd < s.MaxDrawdownPercent, string.Format("{0:0.0}% from peak (halt at {1:0}%)", dd, s.MaxDrawdownPercent)));
            bool paused = ConsecutiveLosses >= s.PauseAfterConsecutiveLosses && nowUtc < LastLossTimeUtc.AddMinutes(s.PauseMinutes);
            g.Add(new GateResult("Loss-streak pause", !paused, paused
                ? string.Format("{0} losses in a row, paused until {1:HH:mm} UTC", ConsecutiveLosses, LastLossTimeUtc.AddMinutes(s.PauseMinutes))
                : ConsecutiveLosses + " consecutive losses"));
            g.Add(new GateResult("Trades today", TradesToday < s.MaxTradesPerDay, TradesToday + " of " + s.MaxTradesPerDay));
            g.Add(new GateResult("Open positions", Open.Count < s.MaxOpenPositions, Open.Count + " of " + s.MaxOpenPositions));
            return g;
        }

        /// <summary>
        /// Risk already carried on each currency, signed: +x means long that currency by x% of equity at risk.
        /// Long EURUSD = long EUR, short USD.
        /// </summary>
        public Dictionary<string, double> CurrencyRisk()
        {
            var d = new Dictionary<string, double>();
            foreach (var o in Open)
            {
                Add(d, o.BaseCurrency, (int)o.Direction * o.RiskPercent);
                Add(d, o.QuoteCurrency, -(int)o.Direction * o.RiskPercent);
            }
            return d;
        }

        public string ExposureBreach(SymbolInfo sym, Direction dir, Settings s)
        {
            var d = CurrencyRisk();
            double add = s.RiskPercentPerTrade;
            double b = Get(d, sym.BaseCurrency) + (int)dir * add;
            double q = Get(d, sym.QuoteCurrency) - (int)dir * add;
            if (Math.Abs(b) > s.MaxRiskPercentPerCurrency + 1e-9) return string.Format("{0} exposure would be {1:0.0}% (cap {2:0.0}%)", sym.BaseCurrency, b, s.MaxRiskPercentPerCurrency);
            if (Math.Abs(q) > s.MaxRiskPercentPerCurrency + 1e-9) return string.Format("{0} exposure would be {1:0.0}% (cap {2:0.0}%)", sym.QuoteCurrency, q, s.MaxRiskPercentPerCurrency);
            return null;
        }

        /// <summary>Position size from the stop distance (Foo: stop first, then size). Never increased after losses.</summary>
        public double Units(SymbolInfo sym, double stopPips, Settings s, out double riskAmount)
        {
            riskAmount = 0;
            if (!AccountDataAvailable || Equity <= 0 || stopPips <= 0 || sym.PipValuePerUnit <= 0) return 0;
            riskAmount = Equity * s.RiskPercentPerTrade / 100.0;
            double units = riskAmount / (stopPips * sym.PipValuePerUnit);
            double step = sym.VolumeStep > 0 ? sym.VolumeStep : 1000;
            units = Math.Floor(units / step) * step;
            return units < sym.VolumeMin ? 0 : units;
        }

        static void Add(Dictionary<string, double> d, string k, double v) { double c; d.TryGetValue(k, out c); d[k] = c + v; }
        static double Get(Dictionary<string, double> d, string k) { double c; return d.TryGetValue(k, out c) ? c : 0; }
    }
}
