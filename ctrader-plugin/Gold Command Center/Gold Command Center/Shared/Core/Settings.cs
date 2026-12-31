using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace FxIntel.Core
{
    /// <summary>
    /// Every tunable number in the engine. Defaults are starting hypotheses (see the methodology doc),
    /// not proven values. Loaded from / saved to a simple key=value text file so it can be edited by hand.
    /// </summary>
    public sealed class Settings
    {
        // ---- Host (plugin / indicator)
        public string Symbols = "EURUSD,GBPUSD,USDJPY";   // broker names, e.g. EURUSD.m if your broker uses suffixes
        public string AlertSoundFile = @"C:\Windows\Media\Windows Notify.wav"; // empty = no sound
        public int HistoryBarsM15 = 1500, HistoryBarsH1 = 800, HistoryBarsH4 = 500;

        // ---- Indicators
        public int EmaFast = 20, EmaMid = 50, EmaSlow = 200;
        public int RsiPeriod = 14, AtrPeriod = 14, AdxPeriod = 14;
        public int BbPeriod = 20; public double BbStdDev = 2.0;
        public int PercentileLookback = 100;

        // ---- Structure and zones
        public int SwingStrength = 3;              // bars each side of a fractal pivot
        public double MinSwingAtr = 0.5;           // minimum swing size in ATR
        public int ZoneLookbackBars = 300;
        public double ZoneClusterAtr = 0.3;        // swings closer than this merge into one zone
        public double ZoneTouchToleranceAtr = 0.25;// trigger must be within this distance of a zone
        public double PatternZoneMinStrength = 0.35; // breakouts / failed breakouts only count at zones this strong
        public double TargetZoneMinStrength = 0.45;  // weaker zones don't cap targets or block room checks
        public double StopZoneExtraAtr = 0.5;        // use the zone edge for the stop only if it is this close beyond the trigger
        public double AdxWeak = 18, AdxTrend = 25;
        public int RangeMinBars = 20; public double RangeMaxWidthAtr = 3.0;

        // ---- Patterns
        public double PinShadowToBody = 2.0, PinOppositeShadowMax = 0.25, PinMinRangeAtr = 0.7;
        public double EngulfBigBodyRatio = 1.5, PriorMoveAtr = 2.0;
        public double StarLongBodyAtr = 0.8, StarSmallBodyRatio = 0.3;
        public double BreakoutCloseAtr = 0.25; public int FailedBreakoutBars = 3; public int RetestLookbackBars = 12;

        // ---- Scoring thresholds
        public double ThresholdWithTrend = 70, ThresholdCounterTrend = 80;

        // ---- Trade construction
        public double EntryOffsetPips = 1.0;
        public double StopBufferAtr = 0.25, MinStopAtr = 0.8, MaxStopAtr = 2.0;
        public double TargetMaxR = 2.0, MinRewardRisk = 1.5;
        public double MaxCostShareOfStop = 0.15;
        public double H4RoomMultipleOfStop = 1.5;

        // ---- Gates
        public double AtrPercentileMin = 15, AtrPercentileMax = 95;
        public int SessionStartUtcHour = 7, SessionEndUtcHour = 20;  // ~London open to NY afternoon (UTC)
        public bool TradeFridayAfter18Utc = false;
        public int NewsBlackoutMinutesBefore = 30, NewsBlackoutMinutesAfter = 15;
        public bool AutoNewsFeed = true;                 // download the Forex Factory weekly calendar
        public string NewsFeedUrl = "https://nfs.faireconomy.media/ff_calendar_thisweek.json";
        public int NewsFeedRefreshHours = 4, NewsFeedRetryMinutes = 30;
        public bool BlockWhenNewsUnavailable = false;   // false = warn only, true = treat as NO TRADE
        public Dictionary<string, double> MaxSpreadPips = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
        { { "EURUSD", 1.5 }, { "GBPUSD", 2.0 }, { "USDJPY", 1.5 } };
        public double DefaultMaxSpreadPips = 2.0;

        // ---- Risk
        public double RiskPercentPerTrade = 0.5;
        public int MaxOpenPositions = 2;
        public double MaxRiskPercentPerCurrency = 1.0;
        public double DailyLossLimitPercent = 1.5;
        public double MaxDrawdownPercent = 10.0;
        public int PauseAfterConsecutiveLosses = 2; public int PauseMinutes = 60;
        public int MaxTradesPerDay = 4;
        public double CommissionPipsRoundTrip = 0.7;   // set to your broker; 0 for spread-only accounts

        public string[] SymbolArray()
        {
            var parts = Symbols.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return parts;
        }

        /// <summary>Strip broker suffixes/prefixes so "EURUSD.m" matches the "EURUSD" spread cap and currency split.</summary>
        public static string Canonical(string brokerName)
        {
            var letters = new System.Text.StringBuilder();
            foreach (var ch in brokerName) if (char.IsLetter(ch)) letters.Append(char.ToUpperInvariant(ch));
            var l = letters.ToString();
            return l.Length >= 6 ? l.Substring(0, 6) : l;
        }

        public double SpreadCap(string symbol)
        {
            double v;
            return MaxSpreadPips.TryGetValue(Canonical(symbol), out v) ? v : DefaultMaxSpreadPips;
        }

        // ---------------- persistence (key=value, '#' comments) ----------------
        public void Save(string path)
        {
            var lines = new List<string>();
            lines.Add("# FxIntel settings. Edit values and restart the plugin. Lines starting with # are ignored.");
            foreach (var f in typeof(Settings).GetFields())
            {
                if (f.FieldType == typeof(Dictionary<string, double>))
                {
                    var d = (Dictionary<string, double>)f.GetValue(this);
                    foreach (var kv in d) lines.Add(f.Name + "." + kv.Key + "=" + kv.Value.ToString(CultureInfo.InvariantCulture));
                }
                else
                {
                    var v = f.GetValue(this);
                    lines.Add(f.Name + "=" + Convert.ToString(v, CultureInfo.InvariantCulture));
                }
            }
            File.WriteAllLines(path, lines.ToArray());
        }

        public static Settings Load(string path, List<string> warnings)
        {
            var s = new Settings();
            if (!File.Exists(path)) return s;
            foreach (var raw in File.ReadAllLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim(), val = line.Substring(eq + 1).Trim();
                try { s.Apply(key, val); }
                catch (Exception ex) { if (warnings != null) warnings.Add("Setting '" + key + "' ignored: " + ex.Message); }
            }
            return s;
        }

        public void Apply(string key, string val)
        {
            int dot = key.IndexOf('.');
            string name = dot > 0 ? key.Substring(0, dot) : key;
            var f = typeof(Settings).GetField(name);
            if (f == null) throw new ArgumentException("unknown key");
            if (f.FieldType == typeof(Dictionary<string, double>))
            {
                var d = (Dictionary<string, double>)f.GetValue(this);
                d[key.Substring(dot + 1)] = double.Parse(val, CultureInfo.InvariantCulture);
            }
            else if (f.FieldType == typeof(int)) f.SetValue(this, int.Parse(val, CultureInfo.InvariantCulture));
            else if (f.FieldType == typeof(double)) f.SetValue(this, double.Parse(val, CultureInfo.InvariantCulture));
            else if (f.FieldType == typeof(bool)) f.SetValue(this, bool.Parse(val));
            else if (f.FieldType == typeof(string)) f.SetValue(this, val);
            else throw new ArgumentException("unsupported type");
        }
    }
}
