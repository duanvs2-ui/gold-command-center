// Gold Command Center - XAU/USD decision-support plugin for cTrader (M15 and H1). It NEVER places, changes or closes trades.
//
// Built from Gregory T. Weldon's "Gold Trading Boot Camp" (2007) and Duan's "Gold Trading Playbook" derived from it:
//   context -> regime -> direction -> trigger -> risk, three setups (A breakout from compression, B first pullback, C exhaustion
//   reversal), a transparent trend-strength model inspired by Weldon's (proprietary) TIMID matrix, and the playbook's risk brakes.
// Architecture: engine/*.cs is pure C# (data in, decision out) and is shared with the offline backtest harness, so the plugin and
// the tests run identical analysis code. This file only collects data, draws the dashboard and raises notifications.
//
// Data used (and how fresh it is):
//   live from your broker: gold M15/H1/H4/D1, spread, silver, dollar index (built from 6 FX pairs), S&P 500, oil, copper,
//                          gold in EUR/JPY/ZAR;
//   daily from Massive (free key, saved on this computer): US 3-month/2-year/10-year yields, 10-year breakeven -> real yield, GLD, GDX;
//   weekly from the CFTC (free, no key): COMEX gold Commitments of Traders and open interest;
//   Forex Factory weekly calendar (free): high-impact USD events.
// Not included (paid): CME FedWatch probabilities, live COMEX volume/order book, actual ETF creations/redemptions.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using cAlgo.API;
using cAlgo.API.Internals;
using FxIntel.GoldCommand;
using FI = FxIntel.Core;

namespace cAlgo.Plugins
{
    [Plugin(AccessRights = AccessRights.None)]
    public class GoldCommandCenter : Plugin
    {
        static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        static readonly Color CGreen = Color.FromHex("#2E7D32"), CRed = Color.FromHex("#C62828"), CAmber = Color.FromHex("#EF6C00"), CGrey = Color.FromHex("#616161"),
            TGreen = Color.FromHex("#66BB6A"), TRed = Color.FromHex("#EF5350"), TAmber = Color.FromHex("#FFA726"), TGrey = Color.FromHex("#9E9E9E"), White = Color.FromHex("#F5F5F5"),
            Muted = Color.FromHex("#B0B0B0"), Gold = Color.FromHex("#FFD54F"), Card = Color.FromHex("#1B1B1B"), Edge = Color.FromHex("#3A3A3A");
        const string KeyStore = "FxIntelMassiveKey", SettingsStore = "GccSettings", SentStore = "GccSent", MapStore = "GccSymbolMap";
        static readonly Tuple<string, double>[] DxyLegs =
        { Tuple.Create("EURUSD", -0.576), Tuple.Create("USDJPY", 0.136), Tuple.Create("GBPUSD", -0.119), Tuple.Create("USDCAD", 0.091), Tuple.Create("USDSEK", 0.042), Tuple.Create("USDCHF", 0.036) };

        // ---------------------------------------------------------------- state
        Settings _p = new Settings(); bool _notify = true; double _manualCommission = -1;
        Symbol _gold; Bars _bM15, _bH1, _bH4, _bD1; Book _book; int _cM15 = -1, _cH1 = -1, _cH4 = -1, _cD1 = -1;
        readonly Dictionary<string, Bars> _daily = new Dictionary<string, Bars>(); readonly Dictionary<string, string> _names = new Dictionary<string, string>();
        FI.CalendarCache _cal; string _key; Dictionary<string, string> _map = new Dictionary<string, string>();
        readonly Queue<Tuple<string, string>> _jobs = new Queue<Tuple<string, string>>(); DateTime _nextCall = DateTime.MinValue, _massiveAt = DateTime.MinValue, _massiveTry = DateTime.MinValue, _cotAt = DateTime.MinValue, _cotTry = DateTime.MinValue;
        string _massiveStatus = "no Massive key saved", _cotStatus = "not loaded yet";
        DailySeries _y2, _y10, _y3m, _be10, _gld, _gldVol, _gdx, _cotNet, _cotOi;
        readonly Queue<double> _spreads = new Queue<double>(); double _lastBid, _lastAsk; DateTime _lastTick = DateTime.MinValue;
        Report _rep; MacroData _macro; DateTime _macroAt = DateTime.MinValue; string _err; int _sec;
        readonly HashSet<string> _sent = new HashSet<string>(); DateTime _sentDay; DateTime _lastPopup = DateTime.MinValue; readonly Queue<Tuple<string, string, PopupNotificationState>> _popups = new Queue<Tuple<string, string, PopupNotificationState>>();
        int _lastH1Lean; string _lastSetupKey, _lastSetupText; readonly Dictionary<string, bool> _open = new Dictionary<string, bool>();
        // UI
        CustomFrame _frame; ScrollViewer _scroll; Border _host, _aspHost; TextBlock _live, _aspLive; Button _notifyBtn, _sessBtn; string _drawn = "";
        TextBox _tbRisk, _tbRiskRev, _tbDaily, _tbScore, _tbKey, _tbComm, _tbMap; TextBlock _setMsg;

        // ================================================================ start / stop
        protected override void OnStart()
        {
            LoadSettings();
            _cal = new FI.CalendarCache(url => { var r = Http.Get(url); return Tuple.Create(r.IsSuccessful, r.StatusCode, r.Body); },
                k => LocalStorage.GetString(k, LocalStorageScope.Device), (k, v) => { LocalStorage.SetString(k, v, LocalStorageScope.Device); LocalStorage.Flush(LocalStorageScope.Device); });
            var g = Resolve("gold", "XAUUSD");
            if (g != null)
            {
                _gold = Symbols.GetSymbol(g);
                _bM15 = MarketData.GetBars(TimeFrame.Minute15, g); _bH1 = MarketData.GetBars(TimeFrame.Hour, g);
                _bH4 = MarketData.GetBars(TimeFrame.Hour4, g); _bD1 = MarketData.GetBars(TimeFrame.Daily, g);
                Load(_bM15, 3000); Load(_bH1, 2000); Load(_bH4, 800); Load(_bD1, 450);
            }
            foreach (var leg in DxyLegs) OpenDaily("fx:" + leg.Item1, leg.Item1);
            OpenDaily("silver", "XAGUSD"); OpenDaily("spx", "US500"); OpenDaily("copper", "XCUUSD"); OpenDaily("fx:USDZAR", "USDZAR");
            foreach (var oil in new[] { "XBRUSD", "XTIUSD", "BRENT", "WTI", "USOIL", "UKOIL", "SPOTCRUDE", "SpotBrent" }) if (!_daily.ContainsKey("oil")) OpenDaily("oil", oil);
            _key = LocalStorage.GetString(KeyStore, LocalStorageScope.Device);
            LoadCaches();
            BuildShell();
            Timer.TimerTick += OnSecond;
            Timer.Start(TimeSpan.FromSeconds(1));
        }
        protected override void OnStop() { Timer.Stop(); }

        static void Load(Bars b, int want) { int g = 0; while (b != null && b.Count < want + 2 && g++ < 40) { if (b.LoadMoreHistory() <= 0) break; } }
        string Resolve(string role, string wanted)
        {
            string m; if (_map.TryGetValue(role, out m) && !string.IsNullOrWhiteSpace(m) && Symbols.Exists(m.Trim())) return m.Trim();
            return FI.SymbolResolver.Resolve(wanted, Symbols);
        }
        void OpenDaily(string role, string wanted)
        {
            try
            {
                string mapRole = role.StartsWith("fx:") ? role.Substring(3) : role;
                var n = Resolve(mapRole, wanted); if (n == null) return;
                var b = MarketData.GetBars(TimeFrame.Daily, n); Load(b, 300); _daily[role] = b; _names[role] = n;
            }
            catch (Exception ex) { _err = "could not open " + wanted + ": " + ex.Message; }
        }

        // ================================================================ settings (saved on this computer)
        void LoadSettings()
        {
            var raw = LocalStorage.GetString(SettingsStore, LocalStorageScope.Device) ?? "";
            foreach (var kv in raw.Split(';').Select(s => s.Split('=')).Where(a => a.Length == 2))
            {
                double v; bool on = kv[1] == "1"; double.TryParse(kv[1], NumberStyles.Float, IC, out v);
                switch (kv[0])
                {
                    case "risk": if (v > 0 && v <= 2) _p.RiskPercentTrend = v; break;
                    case "riskrev": if (v > 0 && v <= 2) _p.RiskPercentReversal = v; break;
                    case "daily": if (v > 0 && v <= 20) _p.DailyLossLimitPercent = v; break;
                    case "score": if (v >= 0 && v <= 10) _p.MinScoreConfirm = v; break;
                    case "comm": _manualCommission = v; break;
                    case "notify": _notify = on; break;
                    case "lny": _p.LondonNewYorkOnly = on; break;
                    case "a": _p.UseBreakout = on; break; case "a15": _p.UseBreakoutM15 = on; break; case "b": _p.UseContinuation = on; break; case "c": _p.UseReversal = on; break;
                    case "reqcal": _p.RequireNewsCalendar = on; break; case "reqy": _p.RequireYields = on; break; case "reqdxy": _p.RequireDollarIndex = on; break; case "reqsil": _p.RequireSilver = on; break;
                }
            }
            _map = (LocalStorage.GetString(MapStore, LocalStorageScope.Device) ?? "").Split(';').Select(s => s.Split('=')).Where(a => a.Length == 2).ToDictionary(a => a[0].Trim().ToLowerInvariant(), a => a[1].Trim());
        }
        void SaveSettings()
        {
            Func<bool, string> b = x => x ? "1" : "0";
            var s = string.Join(";", new[] { "risk=" + _p.RiskPercentTrend.ToString(IC), "riskrev=" + _p.RiskPercentReversal.ToString(IC), "daily=" + _p.DailyLossLimitPercent.ToString(IC), "score=" + _p.MinScoreConfirm.ToString(IC),
                "comm=" + _manualCommission.ToString(IC), "notify=" + b(_notify), "lny=" + b(_p.LondonNewYorkOnly), "a=" + b(_p.UseBreakout), "a15=" + b(_p.UseBreakoutM15), "b=" + b(_p.UseContinuation), "c=" + b(_p.UseReversal),
                "reqcal=" + b(_p.RequireNewsCalendar), "reqy=" + b(_p.RequireYields), "reqdxy=" + b(_p.RequireDollarIndex), "reqsil=" + b(_p.RequireSilver) });
            LocalStorage.SetString(SettingsStore, s, LocalStorageScope.Device); LocalStorage.Flush(LocalStorageScope.Device);
            if (_book != null) _book.P = _p;
        }

        // ================================================================ the 1-second heartbeat
        void OnSecond()
        {
            _sec++;
            try
            {
                if (_gold != null)
                {
                    if (_gold.Bid != _lastBid || _gold.Ask != _lastAsk) { _lastBid = _gold.Bid; _lastAsk = _gold.Ask; _lastTick = DateTime.UtcNow; }
                    if (_sec % 2 == 0) { _spreads.Enqueue(_gold.Ask - _gold.Bid); while (_spreads.Count > 1800) _spreads.Dequeue(); }
                    string live = string.Format(IC, "XAU/USD {0}   spread ${1:0.00}   {2} SAST", _gold.Bid.ToString("F" + _gold.Digits, IC), _gold.Ask - _gold.Bid, Sessions.ToSast(DateTime.UtcNow).ToString("HH:mm:ss", IC));
                    if (_live != null) _live.Text = live; if (_aspLive != null) _aspLive.Text = live;
                }
                RunMassive(); RunCot();
                if (_sec % 60 == 1) _cal.Update(DateTime.UtcNow);
                if (_sec % 5 == 1) { Analyze(); Notify(); Draw(false); }
                FlushPopups();
            }
            catch (Exception ex) { _err = ex.GetType().Name + ": " + ex.Message; if (_sec % 30 == 0) Print("Gold Command Center: " + _err); }
        }

        // ================================================================ analysis (closed bars only)
        static Ser ToSer(Bars b, TimeSpan len, string name)
        {
            int n = Math.Max(0, b.Count - 1); var s = new Ser(n, len, name);     // drop the bar still forming: no repainting
            for (int k = 0; k < n; k++) { s.T[k] = b.OpenTimes[k]; s.O[k] = b.OpenPrices[k]; s.H[k] = b.HighPrices[k]; s.L[k] = b.LowPrices[k]; s.C[k] = b.ClosePrices[k]; s.V[k] = b.TickVolumes[k]; }
            return s;
        }
        void Analyze()
        {
            if (_gold == null) { _rep = null; _err = "gold (XAUUSD) not found at this broker - set it under Settings > Symbol names"; return; }
            // rebuild an indicator set only when its time frame printed a new bar (cheap on the Mac)
            if (_book == null) _book = new Book { P = _p };
            if (_bD1.Count != _cD1) { _book.D1 = new Ind(ToSer(_bD1, TimeSpan.FromDays(1), "D1"), _p); _cD1 = _bD1.Count; _macroAt = DateTime.MinValue; }
            if (_bH4.Count != _cH4) { _book.H4 = new Ind(ToSer(_bH4, TimeSpan.FromHours(4), "H4"), _p); _cH4 = _bH4.Count; }
            if (_bH1.Count != _cH1) { _book.H1 = new Ind(ToSer(_bH1, TimeSpan.FromHours(1), "H1"), _p); _cH1 = _bH1.Count; }
            if (_bM15.Count != _cM15) { _book.M15 = new Ind(ToSer(_bM15, TimeSpan.FromMinutes(15), "M15"), _p); _cM15 = _bM15.Count; }
            var now = DateTime.UtcNow;
            if (now - _macroAt > TimeSpan.FromSeconds(60)) { _macro = BuildMacro(now); _macroAt = now; }
            var m = new MarketNow
            {
                NowUtc = now, LastTickUtc = _lastTick, Bid = _gold.Bid, Ask = _gold.Ask, SpreadMedian = MathX.Median(_spreads), MarketOpen = MarketOpen(now),
                CalendarOk = _cal.News != null && _cal.News.Loaded && now - _cal.FetchedUtc < TimeSpan.FromHours(30), CalendarStatus = _cal.Status,
                News = _cal.News == null ? new List<NewsItem>() : _cal.News.Events.Select(e => new NewsItem { TimeUtc = e.TimeUtc, Title = e.Title, Currency = e.Currency, Impact = e.Impact }).ToList(),
                Macro = _macro, Acct = AccountNow(now), Spec = Spec()
            };
            _rep = Analyst.Analyze(_book, m); _err = null;
        }
        static bool MarketOpen(DateTime utc)
        {
            if (utc.DayOfWeek == DayOfWeek.Saturday) return false;
            var nyc = Analyst.NyClose(utc.AddMinutes(-70)); if (utc >= nyc && utc < nyc.AddMinutes(65)) return false;      // daily maintenance break
            if (utc.DayOfWeek == DayOfWeek.Sunday && utc.Hour < 22) return false;
            if (utc.DayOfWeek == DayOfWeek.Friday && utc >= Analyst.NyClose(utc.Date.AddHours(12))) return false;
            return true;
        }
        SymbolSpec Spec()
        {
            var s = new SymbolSpec { PipSize = _gold.PipSize, PipValue = _gold.PipValue, LotSize = _gold.LotSize, VolMin = _gold.VolumeInUnitsMin, VolStep = _gold.VolumeInUnitsStep, VolMax = _gold.VolumeInUnitsMax,
                AccountCurrency = Account.Asset.Name, ManualCommissionPerLotRoundTrip = _manualCommission };
            try { s.Commission = _gold.Commission; s.CommissionType = (int)_gold.CommissionType; } catch { s.Commission = 0; }
            s.EstimatedMargin = (d, units) => _gold.GetEstimatedMargin(d > 0 ? TradeType.Buy : TradeType.Sell, units);
            return s;
        }
        AccountState AccountNow(DateTime now)
        {
            var a = new AccountState { Equity = Account.Equity, Balance = Account.Balance };
            var dayStart = Sessions.SastDay(now).AddHours(-2);                                  // SAST midnight in UTC
            int dow = ((int)Sessions.ToSast(now).DayOfWeek + 6) % 7; var weekStart = dayStart.AddDays(-dow);
            foreach (var h in History)
            {
                if (h.ClosingTime >= dayStart) { a.TodayPnl += h.NetProfit; if (h.SymbolName == _gold.Name && h.NetProfit < 0) a.StoppedToday++; }
                if (h.ClosingTime >= weekStart) a.WeekPnl += h.NetProfit;
            }
            double accUsd = _gold.PipValue / _gold.PipSize;
            foreach (var p in Positions)
            {
                a.TodayPnl += p.NetProfit; a.WeekPnl += p.NetProfit;
                if (p.SymbolName != _gold.Name) continue;
                a.OpenGoldPositions++;
                if (!p.StopLoss.HasValue) { a.HasUnprotected = true; continue; }
                int d = p.TradeType == TradeType.Buy ? 1 : -1; double dist = d * (p.EntryPrice - p.StopLoss.Value);
                if (dist > 0) a.OpenGoldRiskMoney += dist * p.VolumeInUnits * accUsd;
            }
            return a;
        }

        // ================================================================ macro data assembly
        static DateTime TD(DateTime open) { return open.AddHours(12).Date; }       // trading date of a broker daily bar
        DailySeries FromBars(string role, string name, Freshness fr)
        {
            Bars b; if (!_daily.TryGetValue(role, out b) || b == null || b.Count < 5) return null;
            var s = new DailySeries { Name = name, Fresh = fr }; for (int i = 0; i < b.Count; i++) s.V[TD(b.OpenTimes[i])] = b.ClosePrices[i]; return s;
        }
        MacroData BuildMacro(DateTime now)
        {
            var m = new MacroData { NowUtc = now };
            m.Gold = new DailySeries { Name = "Gold", Fresh = Freshness.RealTime }; for (int i = 0; i < _bD1.Count; i++) m.Gold.V[TD(_bD1.OpenTimes[i])] = _bD1.ClosePrices[i];
            var legs = DxyLegs.Select(l => Tuple.Create(FromBars("fx:" + l.Item1, l.Item1, Freshness.RealTime), l.Item2)).ToList();
            if (legs.All(l => l.Item1 != null))
            {
                m.Dxy = new DailySeries { Name = "DXY", Fresh = Freshness.RealTime };
                foreach (var d in legs[0].Item1.V.Keys) { double v = 50.14348112; bool ok = true; foreach (var l in legs) { double x = l.Item1.At(d); if (!MathX.Ok(x)) { ok = false; break; } v *= Math.Pow(x, l.Item2); } if (ok) m.Dxy.V[d] = v; }
            }
            m.Silver = FromBars("silver", "Silver", Freshness.RealTime); m.Spx = FromBars("spx", "S&P 500", Freshness.RealTime);
            m.Oil = FromBars("oil", "Oil", Freshness.RealTime); m.Copper = FromBars("copper", "Copper", Freshness.RealTime);
            Func<string, bool, DailySeries> inCcy = (role, divide) =>
            {
                var fx = FromBars(role, role, Freshness.RealTime); if (fx == null) return null; var s = new DailySeries { Name = role, Fresh = Freshness.RealTime };
                foreach (var kv in m.Gold.V) { double x = fx.At(kv.Key); if (MathX.Ok(x) && x > 0) s.V[kv.Key] = divide ? kv.Value / x : kv.Value * x; }
                return s;
            };
            m.GoldEur = inCcy("fx:EURUSD", true); m.GoldJpy = inCcy("fx:USDJPY", false); m.GoldZar = inCcy("fx:USDZAR", false);
            m.Y2 = _y2; m.Y10 = _y10; m.Y3m = _y3m; m.Breakeven10 = _be10; m.Gld = _gld; m.GldVolume = _gldVol; m.Miners = _gdx; m.CotNetSpec = _cotNet; m.CotOi = _cotOi;
            return m;
        }

        // ---------------------------------------------------------------- Massive (daily, free key; 13 s between calls on the free plan)
        void LoadCaches()
        {
            ParseMassive("yields", LocalStorage.GetString("GccYields", LocalStorageScope.Device)); ParseMassive("breakeven", LocalStorage.GetString("GccBreakeven", LocalStorageScope.Device));
            ParseMassive("GLD", LocalStorage.GetString("GccGLD", LocalStorageScope.Device)); ParseMassive("GDX", LocalStorage.GetString("GccGDX", LocalStorageScope.Device));
            ParseCot(LocalStorage.GetString("GccCot", LocalStorageScope.Device));
            long t; if (long.TryParse(LocalStorage.GetString("GccMassiveUtc", LocalStorageScope.Device) ?? "", out t)) { _massiveAt = new DateTime(t, DateTimeKind.Utc); _massiveStatus = "saved copy from " + Sessions.ToSast(_massiveAt).ToString("ddd dd MMM HH:mm", IC) + " SAST"; }
            if (long.TryParse(LocalStorage.GetString("GccCotUtc", LocalStorageScope.Device) ?? "", out t)) { _cotAt = new DateTime(t, DateTimeKind.Utc); }
        }
        void RunMassive()
        {
            var now = DateTime.UtcNow; if (string.IsNullOrWhiteSpace(_key)) { _massiveStatus = "no Massive key saved - yields, real yields, GLD and GDX unavailable"; return; }
            if (_jobs.Count == 0 && now - _massiveAt > TimeSpan.FromHours(6) && now - _massiveTry > TimeSpan.FromMinutes(30))
            {
                _massiveTry = now; string d400 = now.AddDays(-420).ToString("yyyy-MM-dd", IC), d500 = now.AddDays(-520).ToString("yyyy-MM-dd", IC), d300 = now.AddDays(-300).ToString("yyyy-MM-dd", IC), to = now.ToString("yyyy-MM-dd", IC);
                _jobs.Enqueue(Tuple.Create("yields", "/fed/v1/treasury-yields?date.gte=" + d400 + "&sort=date.asc&limit=500"));
                _jobs.Enqueue(Tuple.Create("breakeven", "/fed/v1/inflation-expectations?date.gte=" + d500 + "&sort=date.asc&limit=500"));
                _jobs.Enqueue(Tuple.Create("GLD", "/v2/aggs/ticker/GLD/range/1/day/" + d300 + "/" + to + "?adjusted=true&sort=asc&limit=500"));
                _jobs.Enqueue(Tuple.Create("GDX", "/v2/aggs/ticker/GDX/range/1/day/" + d300 + "/" + to + "?adjusted=true&sort=asc&limit=500"));
                _massiveStatus = "updating from Massive (4 calls, about a minute on the free plan)...";
            }
            if (_jobs.Count == 0 || now < _nextCall) return;
            _nextCall = now.AddSeconds(13); var j = _jobs.Peek();
            var r = Http.Get("https://api.massive.com" + j.Item2 + "&apiKey=" + Uri.EscapeDataString(_key.Trim()));
            if (r == null || !r.IsSuccessful)
            {
                int code = r != null ? r.StatusCode : 0; if (code == 429) { _nextCall = now.AddSeconds(60); return; }
                _jobs.Clear(); _massiveStatus = code == 401 ? "Massive rejected the key" : code == 403 ? "your Massive plan does not include " + j.Item1 : "Massive request failed (HTTP " + code + ") - retry in 30 min"; return;
            }
            _jobs.Dequeue();
            if (ParseMassive(j.Item1, r.Body)) LocalStorage.SetString(j.Item1 == "yields" ? "GccYields" : j.Item1 == "breakeven" ? "GccBreakeven" : "Gcc" + j.Item1, r.Body, LocalStorageScope.Device);
            if (_jobs.Count == 0)
            {
                _massiveAt = now; LocalStorage.SetString("GccMassiveUtc", now.Ticks.ToString(IC), LocalStorageScope.Device); LocalStorage.Flush(LocalStorageScope.Device);
                _massiveStatus = "updated " + Sessions.ToSast(now).ToString("ddd HH:mm", IC) + " SAST"; _macroAt = DateTime.MinValue;
            }
        }
        static readonly Regex ObjRx = new Regex(@"\{[^{}]*\}"), FieldRx = new Regex("\"([A-Za-z0-9_]+)\"\\s*:\\s*(\"[^\"]*\"|-?[0-9][0-9.eE+\\-]*|null)");
        static List<Dictionary<string, string>> Objects(string body)
        {
            var list = new List<Dictionary<string, string>>(); if (string.IsNullOrEmpty(body)) return list;
            foreach (Match m in ObjRx.Matches(body)) { var d = new Dictionary<string, string>(); foreach (Match f in FieldRx.Matches(m.Value)) d[f.Groups[1].Value] = f.Groups[2].Value.Trim('"'); list.Add(d); }
            return list;
        }
        static double Num(Dictionary<string, string> d, string k) { string s; double v; return d.TryGetValue(k, out s) && double.TryParse(s, NumberStyles.Float, IC, out v) ? v : double.NaN; }
        bool ParseMassive(string kind, string body)
        {
            var rows = Objects(body); if (rows.Count == 0) return false;
            if (kind == "yields" || kind == "breakeven")
            {
                var a = new DailySeries { Name = kind == "yields" ? "US 2-year" : "Breakeven 10y", Fresh = Freshness.Daily }; var b = new DailySeries { Name = "US 10-year", Fresh = Freshness.Daily }; var c = new DailySeries { Name = "US 3-month", Fresh = Freshness.Daily };
                foreach (var r in rows)
                {
                    string ds; DateTime d; if (!r.TryGetValue("date", out ds) || !DateTime.TryParseExact(ds, "yyyy-MM-dd", IC, DateTimeStyles.None, out d)) continue;
                    if (kind == "yields") { double y2 = Num(r, "yield_2_year"), y10 = Num(r, "yield_10_year"), y3 = Num(r, "yield_3_month"); if (MathX.Ok(y2)) a.V[d] = y2; if (MathX.Ok(y10)) b.V[d] = y10; if (MathX.Ok(y3)) c.V[d] = y3; }
                    else { double be = Num(r, "market_10_year"); if (MathX.Ok(be)) a.V[d] = be; }
                }
                if (kind == "yields") { if (a.V.Count > 0) _y2 = a; if (b.V.Count > 0) _y10 = b; if (c.V.Count > 0) _y3m = c; return a.V.Count > 0; }
                if (a.V.Count > 0) _be10 = a; return a.V.Count > 0;
            }
            var px = new DailySeries { Name = kind, Fresh = Freshness.Daily }; var vol = new DailySeries { Name = kind + " volume", Fresh = Freshness.Daily };
            foreach (var r in rows) { double t = Num(r, "t"), c = Num(r, "c"), v = Num(r, "v"); if (!MathX.Ok(t) || !MathX.Ok(c)) continue; var d = DateTimeOffset.FromUnixTimeMilliseconds((long)t).UtcDateTime.AddHours(6).Date; px.V[d] = c; if (MathX.Ok(v)) vol.V[d] = v; }
            if (px.V.Count == 0) return false;
            if (kind == "GLD") { _gld = px; _gldVol = vol; } else _gdx = px; return true;
        }
        // ---------------------------------------------------------------- CFTC Commitments of Traders (weekly, free, no key)
        void RunCot()
        {
            var now = DateTime.UtcNow; if (now - _cotAt < TimeSpan.FromHours(12) || now - _cotTry < TimeSpan.FromMinutes(60)) { if (_cotNet != null) _cotStatus = "report of " + _cotNet.Last.ToString("dd MMM", IC); return; }
            _cotTry = now;
            var r = Http.Get("https://publicreporting.cftc.gov/resource/6dca-aqww.json?cftc_contract_market_code=088691&$order=report_date_as_yyyy_mm_dd%20DESC&$limit=170");
            if (r == null || !r.IsSuccessful) { _cotStatus = "CFTC request failed (HTTP " + (r != null ? r.StatusCode : 0) + ") - retry in 1 hour"; return; }
            if (ParseCot(r.Body)) { _cotAt = now; LocalStorage.SetString("GccCot", r.Body, LocalStorageScope.Device); LocalStorage.SetString("GccCotUtc", now.Ticks.ToString(IC), LocalStorageScope.Device); LocalStorage.Flush(LocalStorageScope.Device); _macroAt = DateTime.MinValue; }
        }
        bool ParseCot(string body)
        {
            var net = new DailySeries { Name = "COT net speculators", Fresh = Freshness.Weekly }; var oi = new DailySeries { Name = "COMEX open interest", Fresh = Freshness.Weekly };
            foreach (var r in Objects(body))
            {
                string ds; DateTime d; if (!r.TryGetValue("report_date_as_yyyy_mm_dd", out ds) || ds.Length < 10 || !DateTime.TryParseExact(ds.Substring(0, 10), "yyyy-MM-dd", IC, DateTimeStyles.None, out d)) continue;
                double l = Num(r, "noncomm_positions_long_all"), s = Num(r, "noncomm_positions_short_all"), o = Num(r, "open_interest_all");
                if (MathX.Ok(l) && MathX.Ok(s)) net.V[d] = l - s; if (MathX.Ok(o)) oi.V[d] = o;
            }
            if (net.V.Count < 10) return false; _cotNet = net; _cotOi = oi; _cotStatus = "report of " + net.Last.ToString("dd MMM", IC); return true;
        }

        // ================================================================ notifications (each event once; at most one popup every 8 s)
        void Notify()
        {
            if (_rep == null) return;
            var today = Sessions.SastDay(DateTime.UtcNow);
            if (today != _sentDay) { _sentDay = today; _sent.Clear(); foreach (var k in (LocalStorage.GetString(SentStore, LocalStorageScope.Device) ?? "").Split('|')) if (k.StartsWith(today.ToString("yyyyMMdd", IC))) _sent.Add(k); }
            var ev = new List<Tuple<string, string, string, PopupNotificationState>>();
            foreach (var e in _rep.Events) ev.Add(Tuple.Create(e.Item1, e.Item2, e.Item3, e.Item1.StartsWith("conf") ? PopupNotificationState.Success : PopupNotificationState.Information));
            if (_rep.H1 != null && _rep.H1.C != null)
            {
                int lean = _rep.H1.Lean; if (lean != 0 && lean != _lastH1Lean && _lastH1Lean != 0)
                    ev.Add(Tuple.Create("trend:" + lean + ":" + _rep.H1.C.X.S.T[_rep.H1.C.I].Ticks, "1-hour trend changed " + (lean > 0 ? "UP ▲" : "DOWN ▼"), _rep.H1.C.Rg.Text + " - " + _rep.H1.C.Rg.Why, PopupNotificationState.Information));
                if (lean != 0) _lastH1Lean = lean;
                foreach (var t in new[] { _rep.H1, _rep.M15 })
                    if (t.Rev != null && t.Rev.Rank >= 2) ev.Add(Tuple.Create("rev:" + t.Name + ":" + t.Rev.Level + ":" + t.Rev.TrendDir, t.Name + " reversal warning: " + t.Rev.Level, t.Rev.Summary, PopupNotificationState.Error));
            }
            string key = _rep.Chosen != null && (_rep.Status == Status.BuyConfirmed || _rep.Status == Status.SellConfirmed || _rep.Status == Status.Wait) ? _rep.Chosen.Tf + ":" + _rep.Chosen.Code + ":" + _rep.Chosen.Dir : null;
            if (_lastSetupKey != null && key != _lastSetupKey && (_rep.Status == Status.NoTrade || _rep.Status == Status.Wait))
                ev.Add(Tuple.Create("inval:" + _lastSetupKey + ":" + DateTime.UtcNow.ToString("HH", IC), "Opportunity no longer valid", _lastSetupText + " - " + _rep.Reason, PopupNotificationState.Error));
            _lastSetupKey = key; _lastSetupText = _rep.Chosen != null ? _rep.Chosen.Side + " " + _rep.Chosen.Strategy + " (" + _rep.Chosen.Tf + ")" : null;
            foreach (var n in _rep.Upcoming.Where(n => n.TimeUtc > DateTime.UtcNow && n.TimeUtc <= DateTime.UtcNow.AddMinutes(30)))
                ev.Add(Tuple.Create("news:" + n.TimeUtc.Ticks + ":" + n.Title, "High-impact news at " + Sessions.ToSast(n.TimeUtc).ToString("HH:mm", IC) + " SAST", n.Title + " - no new gold trades from 15 min before to 15 min after.", PopupNotificationState.Error));
            bool changed = false;
            foreach (var e in ev)
            {
                string k = today.ToString("yyyyMMdd", IC) + ":" + e.Item1; if (_sent.Contains(k)) continue; _sent.Add(k); changed = true;
                if (_notify) _popups.Enqueue(Tuple.Create("Gold Command Center: " + e.Item2, e.Item3, e.Item4));
            }
            if (changed) { LocalStorage.SetString(SentStore, string.Join("|", _sent.Skip(Math.Max(0, _sent.Count - 200))), LocalStorageScope.Device); LocalStorage.Flush(LocalStorageScope.Device); }
        }
        void FlushPopups()
        {
            if (_popups.Count == 0 || DateTime.UtcNow - _lastPopup < TimeSpan.FromSeconds(8)) return;
            var p = _popups.Dequeue(); _lastPopup = DateTime.UtcNow;
            try { Notifications.ShowPopup(p.Item1, p.Item2, p.Item3); } catch (Exception ex) { _err = "popup failed: " + ex.Message; }
        }

        // ================================================================ dashboard
        void BuildShell()
        {
            _scroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _host = new Border { Child = T("Loading gold history (M15, H1, H4, D1)...", 14, Muted) }; _scroll.Content = _host;
            OpenFrame();
            var block = Asp.SymbolTab.AddBlock("Gold Command Center"); var sp = new StackPanel { Margin = 4 };
            _aspLive = T("", 11, Muted); _aspHost = new Border { Child = T("Loading...", 12, Muted) };
            var open = new Button { Text = "Open the full Gold Command Center", Margin = "0 6 0 0" }; open.Click += a => { OpenFrame(); Draw(true); };
            sp.AddChild(_aspLive); sp.AddChild(_aspHost); sp.AddChild(open); block.Child = sp;
        }
        bool FrameOpen() { return _frame != null && ChartManager.OfType<CustomFrame>().Any(x => x.Id == _frame.Id); }
        void OpenFrame()
        {
            if (FrameOpen()) return;
            _frame = ChartManager.AddCustomFrame("Gold Command Center");
            var grid = new Grid(3, 1); grid.Rows[0].SetHeightToAuto(); grid.Rows[1].SetHeightToAuto(); grid.Rows[2].SetHeightInStars(1);
            _live = T("", 12, Muted); _live.Margin = "12 6 12 0";
            grid.AddChild(_live, 0, 0); grid.AddChild(SettingsBar(), 1, 0); grid.AddChild(_scroll, 2, 0);
            _frame.Child = grid; _drawn = "";
        }

        static TextBlock T(string s, double size, Color c, bool bold = false) { return new TextBlock { Text = s, FontSize = size, ForegroundColor = c, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal, TextWrapping = TextWrapping.Wrap }; }
        static Border Box(ControlBase child, Color edge, Color bg = null) { return new Border { Child = child, Padding = "12 10 12 10", Margin = "0 0 0 10", BorderThickness = 1, BorderColor = edge, CornerRadius = 6, BackgroundColor = bg ?? Card }; }
        static Color StatusBg(Status s) { return s == Status.BuyConfirmed || s == Status.SellConfirmed ? CGreen : s == Status.Wait ? CAmber : s == Status.InsufficientData ? CGrey : CRed; }
        static Color FactorColor(FactorStatus s) { return s == FactorStatus.Supportive ? TGreen : s == FactorStatus.Contradictory ? TRed : s == FactorStatus.Neutral ? TGrey : TAmber; }
        string P(double v) { return !MathX.Ok(v) ? "-" : v.ToString("F" + (_gold != null ? _gold.Digits : 2), IC); }
        static string Arrow(int d) { return d > 0 ? "▲" : d < 0 ? "▼" : "◆"; }

        /// <summary>A section title with a "?" button that shows a plain-English explanation (cTrader controls have no hover tooltips).</summary>
        StackPanel Section(string title, string help, Color c)
        {
            var sp = new StackPanel(); var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.AddChild(T(title, 15, c, true));
            bool open; _open.TryGetValue("help:" + title, out open);
            var hb = new Button { Text = open ? "hide" : "?", Margin = "8 0 0 0" };
            var ht = T(help, 12, Muted); ht.IsVisible = open; ht.Margin = "0 4 0 6";
            hb.Click += a => { bool o = !ht.IsVisible; ht.IsVisible = o; hb.Text = o ? "hide" : "?"; _open["help:" + title] = o; };
            row.AddChild(hb); sp.AddChild(row); sp.AddChild(ht); return sp;
        }
        ControlBase Expander(string title, Func<ControlBase> body)
        {
            var sp = new StackPanel(); bool open; _open.TryGetValue("exp:" + title, out open);
            var btn = new Button { Text = (open ? "▾ " : "▸ ") + title, HorizontalAlignment = HorizontalAlignment.Left };
            var holder = new Border { Child = open ? body() : null, Margin = "0 6 0 0" }; holder.IsVisible = open;
            btn.Click += a => { bool o = !holder.IsVisible; _open["exp:" + title] = o; if (o && holder.Child == null) holder.Child = body(); holder.IsVisible = o; btn.Text = (o ? "▾ " : "▸ ") + title; };
            sp.AddChild(btn); sp.AddChild(holder); return sp;
        }

        ControlBase SettingsBar()
        {
            var outer = new StackPanel { Margin = "12 4 12 4" };
            var r1 = new StackPanel { Orientation = Orientation.Horizontal };
            _notifyBtn = new Button { Text = _notify ? "🔔 Notifications ON" : "🔕 Notifications OFF" }; _notifyBtn.Click += a => { _notify = !_notify; _notifyBtn.Text = _notify ? "🔔 Notifications ON" : "🔕 Notifications OFF"; SaveSettings(); };
            _sessBtn = new Button { Text = _p.LondonNewYorkOnly ? "Window: London/New York only" : "Window: all sessions", Margin = "6 0 0 0" };
            _sessBtn.Click += a => { _p.LondonNewYorkOnly = !_p.LondonNewYorkOnly; _sessBtn.Text = _p.LondonNewYorkOnly ? "Window: London/New York only" : "Window: all sessions"; SaveSettings(); };
            r1.AddChild(_notifyBtn); r1.AddChild(_sessBtn);
            var more = new Button { Text = "⚙ Settings", Margin = "6 0 0 0" }; r1.AddChild(more); outer.AddChild(r1);
            var panel = new StackPanel { Margin = "0 6 0 0" }; panel.IsVisible = false; more.Click += a => panel.IsVisible = !panel.IsVisible;
            Func<string, TextBox, StackPanel> field = (lab, tb) => { var s = new StackPanel { Orientation = Orientation.Horizontal, Margin = "0 2 0 2" }; s.AddChild(new TextBlock { Text = lab, Width = 260, ForegroundColor = Muted }); s.AddChild(tb); return s; };
            _tbRisk = new TextBox { Width = 70, Text = _p.RiskPercentTrend.ToString(IC) }; _tbRiskRev = new TextBox { Width = 70, Text = _p.RiskPercentReversal.ToString(IC) };
            _tbDaily = new TextBox { Width = 70, Text = _p.DailyLossLimitPercent.ToString(IC) }; _tbScore = new TextBox { Width = 70, Text = _p.MinScoreConfirm.ToString(IC) };
            _tbComm = new TextBox { Width = 70, Text = _manualCommission < 0 ? "" : _manualCommission.ToString(IC) }; _tbKey = new TextBox { Width = 260, Text = "" };
            _tbMap = new TextBox { Width = 380, Text = string.Join(";", _map.Select(kv => kv.Key + "=" + kv.Value)) };
            panel.AddChild(field("Risk per trend trade (% of equity)", _tbRisk)); panel.AddChild(field("Risk per reversal trade (%)", _tbRiskRev));
            panel.AddChild(field("Daily loss brake (%)", _tbDaily)); panel.AddChild(field("Minimum opportunity score to confirm", _tbScore));
            panel.AddChild(field("Commission per lot, round trip (account ccy; blank = broker)", _tbComm));
            panel.AddChild(field("Massive API key (saved on this Mac only)", _tbKey));
            panel.AddChild(field("Symbol names, e.g. gold=XAUUSD;oil=XBRUSD", _tbMap));
            var toggles = new StackPanel { Orientation = Orientation.Horizontal, Margin = "0 4 0 0" };
            Action<string, Func<bool>, Action<bool>> tog = (lab, get, set) => { var b = new Button { Text = (get() ? "✓ " : "✗ ") + lab, Margin = "0 0 6 0" }; b.Click += a => { set(!get()); b.Text = (get() ? "✓ " : "✗ ") + lab; SaveSettings(); }; toggles.AddChild(b); };
            tog("A breakout", () => _p.UseBreakout, v => _p.UseBreakout = v); tog("A on M15", () => _p.UseBreakoutM15, v => _p.UseBreakoutM15 = v);
            tog("B pullback", () => _p.UseContinuation, v => _p.UseContinuation = v); tog("C reversal", () => _p.UseReversal, v => _p.UseReversal = v);
            panel.AddChild(toggles);
            var req = new StackPanel { Orientation = Orientation.Horizontal, Margin = "0 4 0 0" }; req.AddChild(new TextBlock { Text = "Essential data (missing = no confirmation): ", ForegroundColor = Muted, Margin = "0 4 6 0" });
            Action<string, Func<bool>, Action<bool>> rq = (lab, get, set) => { var b = new Button { Text = (get() ? "✓ " : "✗ ") + lab, Margin = "0 0 6 0" }; b.Click += a => { set(!get()); b.Text = (get() ? "✓ " : "✗ ") + lab; SaveSettings(); }; req.AddChild(b); };
            rq("calendar", () => _p.RequireNewsCalendar, v => _p.RequireNewsCalendar = v); rq("dollar index", () => _p.RequireDollarIndex, v => _p.RequireDollarIndex = v);
            rq("silver", () => _p.RequireSilver, v => _p.RequireSilver = v); rq("US yields", () => _p.RequireYields, v => _p.RequireYields = v);
            panel.AddChild(req);
            var save = new Button { Text = "Save settings", Margin = "0 6 0 0", HorizontalAlignment = HorizontalAlignment.Left }; _setMsg = T("", 12, Muted);
            save.Click += a =>
            {
                var msgs = new List<string>(); double v;
                Func<TextBox, double> num = tb => double.TryParse((tb.Text ?? "").Replace(',', '.'), NumberStyles.Float, IC, out v) ? v : double.NaN;
                v = num(_tbRisk); if (v > 0 && v <= 2) _p.RiskPercentTrend = v; else msgs.Add("trend risk must be 0-2%");
                v = num(_tbRiskRev); if (v > 0 && v <= 2) _p.RiskPercentReversal = v; else msgs.Add("reversal risk must be 0-2%");
                v = num(_tbDaily); if (v > 0 && v <= 20) _p.DailyLossLimitPercent = v; else msgs.Add("daily brake must be 0-20%");
                v = num(_tbScore); if (v >= 0 && v <= 10) _p.MinScoreConfirm = v; else msgs.Add("score must be 0-10");
                v = num(_tbComm); _manualCommission = MathX.Ok(v) && v >= 0 ? v : -1;
                var k = (_tbKey.Text ?? "").Trim(); if (k.Length > 0) { if (k.Length < 10) msgs.Add("that doesn't look like a Massive key"); else { _key = k; LocalStorage.SetString(KeyStore, k, LocalStorageScope.Device); _tbKey.Text = ""; _massiveAt = DateTime.MinValue; _massiveTry = DateTime.MinValue; } }
                var mp = (_tbMap.Text ?? "").Trim(); LocalStorage.SetString(MapStore, mp, LocalStorageScope.Device);
                _map = mp.Split(';').Select(s => s.Split('=')).Where(x => x.Length == 2).ToDictionary(x => x[0].Trim().ToLowerInvariant(), x => x[1].Trim());
                SaveSettings(); _setMsg.Text = msgs.Count == 0 ? "saved (symbol name changes apply after restarting the plugin)" : string.Join("; ", msgs); _drawn = "";
            };
            panel.AddChild(save); panel.AddChild(_setMsg);
            panel.AddChild(T("Defaults come from your Gold Trading Playbook: 0.25% per trend trade, 0.10% per reversal, 0.25% total open gold risk, daily brake 0.75% or 3 losing trades, weekly pause 2%, no new trades 15 min either side of high-impact US news. These are test settings, not proven values.", 11, Muted));
            outer.AddChild(panel); return outer;
        }

        // ---------------------------------------------------------------- drawing (only when something visible changed)
        void Draw(bool force)
        {
            if (_rep == null && _err == null) return;
            string sig = _rep == null ? _err : _rep.Status + "|" + _rep.Reason + "|" + _rep.WhatToChange + "|" + (_rep.Score != null ? _rep.Score.Total.ToString(IC) : "") + "|" + (_rep.Chosen != null ? _rep.Chosen.Entry + ":" + _rep.Chosen.State : "") + "|" + _rep.M15?.Status + _rep.H1?.Status + "|" + _rep.Factors.Count(f => f.Status == FactorStatus.Supportive) + "|" + _massiveStatus + _cotStatus + _cal.Status + "|" + (DateTime.UtcNow.Minute / 2);
            if (!force && sig == _drawn) return; _drawn = sig;
            _aspHost.Child = Compact();
            if (FrameOpen()) _host.Child = Full();
        }

        ControlBase Compact()
        {
            var sp = new StackPanel();
            if (_rep == null) { sp.AddChild(T(_err ?? "loading", 12, TAmber)); return sp; }
            var b = new Border { BackgroundColor = StatusBg(_rep.Status), CornerRadius = 4, Padding = "8 6 8 6", Margin = "0 4 0 4", Child = T(Arrow(_rep.Dir) + " " + _rep.Headline, 15, White, true) };
            sp.AddChild(b); sp.AddChild(T(_rep.Reason, 11, White)); if (_rep.Score != null) sp.AddChild(T(string.Format(IC, "Score {0:0.0}/10 · {1}", _rep.Score.Total, _rep.Score.Class), 11, Muted));
            return sp;
        }

        ControlBase Full()
        {
            var root = new StackPanel { Margin = "12 6 12 12", MaxWidth = 1100 };
            if (_rep == null) { root.AddChild(Box(T(_err ?? "loading", 14, TAmber), CAmber)); return root; }
            var r = _rep;
            // ---------- 1. the decision
            var st = new StackPanel();
            st.AddChild(T(Arrow(r.Dir) + "  " + r.Headline, 28, White, true));
            st.AddChild(T("Why: " + r.Reason, 15, White)); st.AddChild(T((r.Status == Status.BuyConfirmed || r.Status == Status.SellConfirmed ? "Invalid if: " : "What has to change: ") + r.WhatToChange, 14, White));
            root.AddChild(new Border { Child = st, BackgroundColor = StatusBg(r.Status), CornerRadius = 8, Padding = "16 12 16 12", Margin = "0 4 0 10" });
            if (r.DataWarnings.Count > 0) root.AddChild(Box(T("⚠ Data: " + string.Join(" · ", r.DataWarnings), 13, TAmber), CAmber));
            if (_err != null) root.AddChild(Box(T("⚠ " + _err, 12, TAmber), CAmber));
            // ---------- 2. score
            if (r.Score != null)
            {
                var sc = Section(string.Format(IC, "Opportunity score  {0:0.0} / 10  ·  {1}", r.Score.Total, r.Score.Class), "Counts how many of the rule-book conditions line up (trend strength, time-frame agreement, structure, momentum, macro, intermarket, timing, volatility, reward:risk, risk flags). It is NOT a win probability. In testing on 2022-2026 gold the score did not separate winners from losers, so treat it as a checklist summary. Any critical failure (news, spread, stale data, no trigger) overrides it.", Gold);
                var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = "0 4 0 4" };
                for (int k = 1; k <= 10; k++) bar.AddChild(new Border { Width = 26, Height = 10, Margin = "0 0 3 0", CornerRadius = 2, BackgroundColor = k <= Math.Round(r.Score.Total) ? (r.Score.Total >= 8 ? CGreen : r.Score.Total >= 6 ? CAmber : CRed) : Edge });
                sc.AddChild(bar); root.AddChild(Box(sc, Edge));
            }
            // ---------- 3. trade plan
            if (r.Chosen != null) root.AddChild(PlanCard(r));
            // ---------- 4. M15 and H1 side by side
            var g = new Grid(1, 2); g.Columns[0].SetWidthInStars(1); g.Columns[1].SetWidthInStars(1);
            g.AddChild(TfCard(r.M15), 0, 0); g.AddChild(TfCard(r.H1), 0, 1); root.AddChild(g);
            // ---------- 5. reversal warning
            root.AddChild(ReversalCard(r));
            // ---------- 6. drivers
            root.AddChild(DriversCard(r));
            // ---------- 7. news and sessions
            root.AddChild(NewsCard(r));
            // ---------- 8. advanced
            root.AddChild(Box(Expander("Technical details (score breakdown, every rule check, levels, indicator values)", () => Details(r)), Edge));
            root.AddChild(Box(Expander("Glossary", Glossary), Edge));
            root.AddChild(T("Decision support only - this plugin never places, changes or closes trades. Rules adapted from Weldon (2007) and your playbook; past test results are no guarantee. " + (r.Status == Status.InsufficientData ? "" : "Updated " + Sessions.ToSast(DateTime.UtcNow).ToString("HH:mm:ss", IC) + " SAST."), 11, Muted));
            return root;
        }

        ControlBase PlanCard(Report r)
        {
            var s = r.Chosen; bool conf = r.Status == Status.BuyConfirmed || r.Status == Status.SellConfirmed;
            var sp = Section(conf ? "Trade plan" : s.State == SetupState.Confirmed ? "Triggered but NOT confirmed - do not enter" : "Potential trade plan (NOT confirmed yet)", "Levels come from the closed chart bars. Entry is only valid near the signal price (within 0.5 ATR). Position size is worked out from the stop distance plus estimated costs, using your broker's symbol settings and your account currency.", conf ? TGreen : TAmber);
            Action<string, string, Color> row = (a, b, c) => { var h = new StackPanel { Orientation = Orientation.Horizontal, Margin = "0 2 0 2" }; h.AddChild(new TextBlock { Text = a, Width = 190, ForegroundColor = Muted, FontSize = 13 }); h.AddChild(new TextBlock { Text = b, ForegroundColor = c, FontSize = 13, TextWrapping = TextWrapping.Wrap, MaxWidth = 820 }); sp.AddChild(h); };
            row("Direction", Arrow(s.Dir) + " " + s.Side, s.Dir > 0 ? TGreen : TRed);
            row("Strategy · timeframe", s.Strategy + " · " + (s.Tf == Tf.M15 ? "15-minute" : "1-hour"), White);
            row("Entry zone", P(s.Entry) + " to " + P(s.MaxEntry) + " (do not chase beyond)", White);
            row("Entry confirmation", s.Confirmation ?? "-", White);
            row("Stop loss", P(s.Stop) + string.Format(IC, "  ({0:0.00} away, {1:0.0} ATR)", s.Risk, s.Atr > 0 ? s.Risk / s.Atr : 0), TRed);
            row("Targets", "T1 " + P(s.T1) + " (1R)   ·   Target " + P(s.Target) + (s.Reversal ? " (nearest level or 1.5R)" : " (2R)"), TGreen);
            row("Reward:risk after costs", string.Format(IC, "{0:0.00} R  (costs ≈ ${1:0.00}/oz spread + commission + slippage)", s.NetR, s.CostPerOz), White);
            if (r.Size != null)
            {
                row("Position size", r.Size.Ok ? string.Format(IC, "{0:0.00} lots at {1:0.##}% risk", r.Size.Lots, r.RiskPctUsed) : r.Size.Note, r.Size.Ok ? White : TAmber);
                if (r.Size.Ok) row("Loss if stopped", string.Format(IC, "{0:0.00} {1} (incl. costs){2}", r.Size.LossAtStop, Account.Asset.Name, MathX.Ok(r.Size.MarginEstimate) ? string.Format(IC, " · margin ≈ {0:0.00} {1}", r.Size.MarginEstimate, Account.Asset.Name) : ""), TAmber);
            }
            else if (s.State != SetupState.Confirmed) row("Position size", "worked out once the setup is confirmed", Muted);
            row("Exit plan", s.Exit ?? "-", White);
            row("Invalid if", string.Join("; ", s.Invalidation), TAmber);
            var checks = new StackPanel { Margin = "0 6 0 0" };
            foreach (var c in s.Checks) checks.AddChild(T((c.Pass ? "✓ " : c.Critical ? "✗ " : "○ ") + c.Name + ": " + c.Text, 12, c.Pass ? TGreen : c.Critical ? TRed : TGrey));
            sp.AddChild(checks);
            return Box(sp, conf ? CGreen : CAmber);
        }

        ControlBase TfCard(TfReport t)
        {
            var sp = new StackPanel();
            if (t == null || t.C == null) { sp.AddChild(T((t != null ? t.Name : "") + ": " + (t != null ? t.Status + " - " + t.Detail : "loading"), 13, Muted)); return Box(sp, Edge); }
            var c = t.C; int dir = Direction.Sign(c.Dir); var col = t.Best != null && t.Best.State == SetupState.Confirmed ? TGreen : t.Best != null ? TAmber : TGrey;
            sp.AddChild(T((t.Tf == Tf.M15 ? "15-MINUTE" : "1-HOUR") + "   " + Arrow(dir) + " " + Direction.Word(dir).ToUpper(), 16, White, true));
            sp.AddChild(T(t.Status, 14, col, true));
            sp.AddChild(T("Market: " + c.Rg.Text, 13, White)); sp.AddChild(T("   " + c.Rg.Why, 11, Muted));
            sp.AddChild(T(string.Format(IC, "Trend Health {0:0}  ({1})   short-term {2:+0.00;-0.00} · long-term {3:+0.00;-0.00}", c.Th.Index, c.Th.Class, c.Th.St, c.Th.Lt), 12, White));
            sp.AddChild(T(string.Format(IC, "Trend score  buy {0}/4 + {1}/4 {2}   ·   sell {3}/4 + {4}/4 {5}", t.GateBuy.ScoreUp, t.GateBuy.ScoreX, t.GateBuy.Pass ? "✓" : "✗", t.GateSell.ScoreUp, t.GateSell.ScoreX, t.GateSell.Pass ? "✓" : "✗"), 12, t.GateBuy.Pass ? TGreen : t.GateSell.Pass ? TRed : Muted));
            sp.AddChild(T("Structure: " + c.S.Text, 12, Muted));
            if (t.Best != null && t.Best.Waiting != null) sp.AddChild(T("Waiting for: " + t.Best.Waiting, 12, TAmber));
            return new Border { Child = sp, Padding = "12 10 12 10", Margin = t.Tf == Tf.M15 ? "0 0 5 10" : "5 0 0 10", BorderThickness = 1, BorderColor = Edge, CornerRadius = 6, BackgroundColor = Card };
        }

        ControlBase ReversalCard(Report r)
        {
            var w = r.H1 != null ? r.H1.Rev : null; var sp = Section("Trend reversal watch", "Separates an ordinary pullback from a real reversal. Low/Moderate = normal noise or early warning. Elevated = real pressure but NOT confirmed. Structurally confirmed = the neckline broke and the retest failed (Weldon: divergence is a warning; the break and failed retest are the evidence).", White);
            if (w == null) { sp.AddChild(T("loading", 12, Muted)); return Box(sp, Edge); }
            foreach (var t in new[] { r.H1, r.M15 })
            {
                if (t == null || t.Rev == null) continue; var x = t.Rev; var c = x.Rank >= 3 ? TRed : x.Rank == 2 ? TAmber : x.Rank == 1 ? Gold : TGreen;
                sp.AddChild(T(string.Format("{0}: reversal risk {1} - trend health: {2}", t.Name, x.Level.ToUpper(), x.Health), 14, c, true));
                sp.AddChild(T(x.Summary, 12, White));
                if (t.Tf == Tf.H1 || x.Rank >= 2) foreach (var it in x.Items) sp.AddChild(T((it.Item1 ? "⚠ " : "· ") + it.Item2, 11, it.Item1 ? TAmber : Muted));
            }
            return Box(sp, Edge);
        }

        ControlBase DriversCard(Report r)
        {
            var sp = Section("What is driving gold", "Each factor is judged for the trade direction shown above: Supportive, Contradictory or Neutral. A factor whose usual link with gold is not holding right now (60-day correlation) is treated as Neutral - correlations change. 'live' = broker prices, 'daily' = end-of-day data, 'weekly' = CFTC report. Unavailable data is never guessed.", White);
            foreach (var grp in new[] { "Fundamental", "Intermarket", "Positioning" })
            {
                sp.AddChild(T(grp, 13, Gold, true));
                foreach (var f in r.Factors.Where(f => f.Group == grp))
                {
                    var h = new Grid(1, 3); h.Columns[0].SetWidthInPixels(250); h.Columns[1].SetWidthInPixels(120); h.Columns[2].SetWidthInStars(1);
                    h.AddChild(new TextBlock { Text = f.Name + (f.Essential ? " *" : ""), ForegroundColor = White, FontSize = 12 }, 0, 0);
                    h.AddChild(new TextBlock { Text = "● " + f.StatusText, ForegroundColor = FactorColor(f.Status), FontSize = 12, FontWeight = FontWeight.Bold }, 0, 1);
                    h.AddChild(new TextBlock { Text = f.Text + "  [" + f.FreshText + (f.AsOf > DateTime.MinValue && f.Fresh != Freshness.RealTime ? ", " + f.AsOf.ToString("dd MMM", IC) : "") + "]", ForegroundColor = Muted, FontSize = 11, TextWrapping = TextWrapping.Wrap }, 0, 2);
                    sp.AddChild(h);
                }
            }
            sp.AddChild(T("* essential: if missing or stale, no setup can be fully confirmed.   Massive: " + _massiveStatus + "   ·   CFTC: " + _cotStatus, 11, Muted));
            return Box(sp, Edge);
        }

        ControlBase NewsCard(Report r)
        {
            var sp = Section("News and sessions (South African time)", "SAST is UTC+2 all year. London and New York change their clocks, so their session times in SAST move by an hour in March/April and October/November - worked out automatically. No new trades from 15 minutes before to 15 minutes after a high-impact US release (playbook test rule).", White);
            sp.AddChild(T("Now: " + r.Session + "   ·   " + r.SessionTable, 12, White));
            if (r.Upcoming.Count == 0) sp.AddChild(T("No high-impact US events in the next 48 hours" + (_cal.News == null ? " (calendar not loaded: " + _cal.Status + ")" : ""), 12, Muted));
            foreach (var n in r.Upcoming.Take(8))
            {
                double mins = (n.TimeUtc - DateTime.UtcNow).TotalMinutes;
                sp.AddChild(T(string.Format(IC, "{0} SAST  {1}  ({2})", Sessions.ToSast(n.TimeUtc).ToString("ddd HH:mm", IC), n.Title, mins < 0 ? "just released" : mins < 60 ? "in " + mins.ToString("0") + " min" : "in " + (mins / 60).ToString("0.0") + " h"), 12, mins < 60 ? TRed : White));
            }
            sp.AddChild(T("Calendar: " + _cal.Status, 11, Muted));
            return Box(sp, Edge);
        }

        ControlBase Details(Report r)
        {
            var sp = new StackPanel();
            if (r.Score != null)
            {
                sp.AddChild(T("Score breakdown", 13, Gold, true));
                foreach (var l in r.Score.Lines) sp.AddChild(T(string.Format(IC, "{0,-28} {1:0.00} / {2:0.00}   {3}", l.Name, l.Pts, l.Max, l.Why), 12, White));
            }
            foreach (var t in new[] { r.H1, r.M15 })
            {
                if (t == null || t.C == null) continue; var c = t.C; var x = c.X; int i = c.I;
                sp.AddChild(T("\n" + t.Name + " - every rule check (closed bar " + Sessions.ToSast(x.S.T[i]).ToString("ddd HH:mm", IC) + " SAST)", 13, Gold, true));
                foreach (var s in t.Setups)
                {
                    sp.AddChild(T(s.Side + " " + s.Strategy + ": " + s.State, 12, s.State == SetupState.Confirmed ? TGreen : s.State == SetupState.Developing ? TAmber : Muted, true));
                    foreach (var ck in s.Checks) sp.AddChild(T("    " + (ck.Pass ? "✓ " : ck.Critical ? "✗ " : "○ ") + ck.Name + ": " + ck.Text, 11, ck.Pass ? TGreen : Muted));
                }
                sp.AddChild(T(string.Format(IC, "EMA20 {0}  EMA50 {1}  EMA100 {2}  ·  ATR(21) {3:0.00}  ·  ADX {4:0.0} (+DI {5:0.0} / -DI {6:0.0})  ·  ROC(14) {7:+0.00;-0.00}%  ·  BB width {8:0.0000} (median {9:0.0000})  ·  20-bar high {10} low {11}",
                    P(x.E20[i]), P(x.E50[i]), P(x.E100[i]), x.Atr[i], x.Adx[i], x.Pdi[i], x.Mdi[i], x.RocF[i], x.BbW[i], x.BbWMed[i], P(x.HiN[i]), P(x.LoN[i])), 11, White));
                sp.AddChild(T("Buy gate: " + t.GateBuy.TextUp + "  |  " + t.GateBuy.TextX + "        Sell gate: " + t.GateSell.TextUp + "  |  " + t.GateSell.TextX, 11, Muted));
                var lv = c.Lv; sp.AddChild(T(string.Format(IC, "Previous day {0}-{1}  ·  Asia {2}-{3}  ·  London {4}-{5}  ·  resistance {6}  ·  support {7}", P(lv.PrevDayLow), P(lv.PrevDayHigh), P(lv.AsiaLow), P(lv.AsiaHigh), P(lv.LondonLow), P(lv.LondonHigh),
                    string.Join(", ", lv.Resistance.Take(3).Select(P)), string.Join(", ", lv.Support.Take(3).Select(P))), 11, Muted));
                if (c.Dv.Dir != 0) sp.AddChild(T("Divergence: " + c.Dv.Text, 11, TAmber));
                sp.AddChild(T(string.Format(IC, "Daily EMA 50/100/200 ladder: {0}", c.Ladder > 0 ? "up" : c.Ladder < 0 ? "down" : "mixed"), 11, Muted));
            }
            return sp;
        }

        ControlBase Glossary()
        {
            var sp = new StackPanel(); var items = new[] {
                "ATR (Average True Range): the normal size of one bar's move. Stops and 'too far' limits are measured in ATRs (21 bars).",
                "EMA 20/50/100: exponential moving averages. Stacked 20 > 50 > 100 = uptrend order; the reverse = downtrend.",
                "ADX / DMI: ADX measures trend strength (25+ = trending); +DI above -DI = buyers in control.",
                "ROC(14): rate of change - the % move over the last 14 bars. Used for momentum and divergence.",
                "Bollinger Bands (20, 2): a channel 2 standard deviations around the 20-bar average. Narrow = compression, widening = expansion.",
                "Trend score (playbook): one point each for EMA order, EMA 50 rising, ROC positive and rising, ADX 25+ with DI. 3/4 on both time frames = trend gate passes.",
                "Trend Health Index: this plugin's own, open version of Weldon's idea behind TIMID (his formula is secret). Measures HOW STRONGLY gold trends, not which way: below 0 none, 0-100 emerging, 100-300 dominant, above 300 extended.",
                "Market structure: higher highs and higher lows (uptrend), lower highs and lower lows (downtrend), using swings confirmed 2 bars later.",
                "Divergence: price makes a new high (or low) but momentum does not - a warning, not a signal.",
                "Neckline / failed retest: the swing level whose break, followed by a failed return to it, confirms a reversal.",
                "R: one unit of risk (entry to stop). 2R = a target twice as far as the stop. 'Net' = after spread, commission and slippage.",
                "Real yield: 10-year Treasury yield minus expected inflation (breakeven). Falling real yields have historically helped gold.",
                "COT: the CFTC's weekly Commitments of Traders report - how speculators are positioned in COMEX gold futures (Tuesday data, released Friday).",
                "SAST: South African Standard Time, UTC+2, no daylight saving." };
            foreach (var s in items) sp.AddChild(T("• " + s, 12, White));
            return sp;
        }
    }
}
