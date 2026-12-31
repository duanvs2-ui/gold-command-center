// Scenario tests: data failures, spreads, news, conflicting signals, risk/currency maths, DST, regime coverage.
using System;
using System.Collections.Generic;
using System.Linq;
using FxIntel.GoldCommand;

static class Scenarios
{
    static int pass, fail;
    static void Ok(bool c, string name, string detail = "") { if (c) pass++; else fail++; Console.WriteLine((c ? "PASS " : "FAIL ") + name + (detail != "" ? "  -> " + detail : "")); }

    public static void Run()
    {
        var P = new Settings { RequireNewsCalendar = false, RequireYields = false, RequireDollarIndex = false, RequireSilver = false, LondonNewYorkOnly = false };
        var m15 = Backtest.LoadM15("XAUUSD"); var b = Backtest.Build(m15, P); var S = b.M15.S;
        Func<int, MarketNow> now = i => new MarketNow { NowUtc = S.CloseTime(i).AddSeconds(5), LastTickUtc = S.CloseTime(i), Bid = S.C[i] - 0.17, Ask = S.C[i] + 0.18, SpreadMedian = 0.35, CalendarOk = true,
            Spec = new SymbolSpec { PipSize = 0.01, PipValue = 0.01, LotSize = 100, VolMin = 1, VolStep = 1 }, Acct = new AccountState { Equity = 10000, Balance = 10000 } };
        Func<int, int> h1 = i => b.H1.S.LastClosedAt(S.CloseTime(i));
        // find a bar with a confirmed BUY/SELL from the full analyst (all sessions, no external data required)
        int conf = -1; Report rc = null;
        for (int i = S.N - 1; i > S.N - 30000 && conf < 0; i--) { var m = now(i); if (Analyst.SessionBlock(m.NowUtc) != null) continue; var r15 = Analyst.TfAt(b, Tf.M15, i, m); if (!r15.Setups.Any(s => s.State == SetupState.Confirmed)) continue; var r = Analyst.Analyze(b, m, i, h1(i)); if (r.Status == Status.BuyConfirmed || r.Status == Status.SellConfirmed) { conf = i; rc = r; } }
        Ok(conf > 0, "found a confirmed setup in recent history", conf > 0 ? S.T[conf] + " " + rc.Headline + " " + rc.Chosen.Strategy + " score " + rc.Score.Total : "");
        // 1 stale quote
        var ms = now(conf); ms.LastTickUtc = ms.NowUtc.AddMinutes(-12); Ok(Analyst.Analyze(b, ms, conf, h1(conf)).Status == Status.InsufficientData, "stale quote -> INSUFFICIENT MARKET DATA");
        // 2 not enough bars
        Ok(Analyst.Analyze(b, now(150), 150, h1(150)).Status == Status.InsufficientData, "too little history -> INSUFFICIENT MARKET DATA");
        // 3 spread too wide
        var mw = now(conf); mw.Ask = mw.Bid + 0.95; var rw = Analyst.Analyze(b, mw, conf, h1(conf)); Ok(rw.Status == Status.HighRisk, "spread $0.95 -> HIGH-RISK", rw.Reason);
        var mw2 = now(conf); mw2.SpreadMedian = 0.15; mw2.Ask = mw2.Bid + 0.45; Ok(Analyst.Analyze(b, mw2, conf, h1(conf)).Status == Status.HighRisk, "spread 3x its median -> HIGH-RISK");
        // 4 news inside blackout, and just outside it
        var mn = now(conf); mn.News.Add(new NewsItem { TimeUtc = mn.NowUtc.AddMinutes(10), Title = "CPI m/m", Currency = "USD", Impact = "High" }); var rn = Analyst.Analyze(b, mn, conf, h1(conf));
        Ok(rn.Status == Status.HighRisk, "CPI in 10 minutes -> HIGH-RISK", rn.WhatToChange);
        var mn2 = now(conf); mn2.News.Add(new NewsItem { TimeUtc = mn2.NowUtc.AddMinutes(20), Title = "CPI m/m", Currency = "USD", Impact = "High" }); Ok(Analyst.Analyze(b, mn2, conf, h1(conf)).Status != Status.HighRisk, "CPI in 20 minutes -> not blocked (outside 15 min)");
        var mn3 = now(conf); mn3.News.Add(new NewsItem { TimeUtc = mn3.NowUtc.AddMinutes(5), Title = "ECB speech", Currency = "EUR", Impact = "High" }); Ok(Analyst.Analyze(b, mn3, conf, h1(conf)).Status == rc.Status, "non-USD news -> no block");
        // 5 essential data missing with a confirmed setup
        var P2 = P.Clone(); P2.RequireYields = true; var b2 = new Book { M15 = b.M15, H1 = b.H1, H4 = b.H4, D1 = b.D1, P = P2 };
        var me = now(conf); me.Macro = new MacroData { NowUtc = me.NowUtc }; var re = Analyst.Analyze(b2, me, conf, h1(conf));
        Ok(re.Status == Status.InsufficientData, "confirmed chart setup but US yields missing -> INSUFFICIENT MARKET DATA", re.Reason);
        var P3 = P.Clone(); P3.RequireNewsCalendar = true; var b3 = new Book { M15 = b.M15, H1 = b.H1, H4 = b.H4, D1 = b.D1, P = P3 }; var mc = now(conf); mc.CalendarOk = false;
        Ok(Analyst.Analyze(b3, mc, conf, h1(conf)).Status == Status.InsufficientData, "calendar required but not loaded -> INSUFFICIENT");
        // 6 brakes
        var mb = now(conf); mb.Acct.TodayPnl = -80; Ok(Analyst.Analyze(b, mb, conf, h1(conf)).Status == Status.HighRisk, "daily loss 0.80% (> 0.75%) -> HIGH-RISK");
        var mb2 = now(conf); mb2.Acct.StoppedToday = 3; Ok(Analyst.Analyze(b, mb2, conf, h1(conf)).Status == Status.HighRisk, "3 losing trades today -> HIGH-RISK");
        var mb3 = now(conf); mb3.Acct.OpenGoldPositions = 1; mb3.Acct.HasUnprotected = true; Ok(Analyst.Analyze(b, mb3, conf, h1(conf)).Status == Status.HighRisk, "open gold position without stop -> HIGH-RISK");
        // 7 price ran away / beyond stop
        var mr = now(conf); int d = rc.Chosen.Dir; mr.Bid = rc.Chosen.MaxEntry + d * 2; mr.Ask = mr.Bid + 0.35; var rr = Analyst.Analyze(b, mr, conf, h1(conf));
        Ok(rr.Status == Status.Wait, "price ran beyond the entry zone -> WAIT (no chasing)", rr.Reason);
        // 8 score threshold raised above the score -> WAIT not CONFIRMED
        var P4 = P.Clone(); P4.MinScoreConfirm = 10; var b4 = new Book { M15 = b.M15, H1 = b.H1, H4 = b.H4, D1 = b.D1, P = P4 }; var r4 = Analyst.Analyze(b4, now(conf), conf, h1(conf));
        Ok(r4.Status == Status.Wait, "high indicator score never overrides: score below threshold -> WAIT", r4.Reason);
        // 9 conflicting confirmed signals (force by searching for a bar where M15 and H1 confirm opposite directions)
        int found = 0;
        for (int i = 3000; i < S.N && found == 0; i++)
        {
            if (S.T[i].Minute != 45) continue; var m = now(i); var a = Analyst.TfAt(b, Tf.M15, i, m); var c = Analyst.TfAt(b, Tf.H1, h1(i), m);
            var sa = a.Setups.Where(s => s.State == SetupState.Confirmed).Select(s => s.Dir).Distinct().ToList(); var sc = c.Setups.Where(s => s.State == SetupState.Confirmed).Select(s => s.Dir).Distinct().ToList();
            if (sa.Count > 0 && sc.Count > 0 && sa[0] != sc[0]) { var r = Analyst.Analyze(b, m, i, h1(i)); found = 1; Ok(r.Status != Status.BuyConfirmed && r.Status != Status.SellConfirmed || r.Chosen != null, "opposite M15/H1 triggers handled", r.Headline + ": " + r.Reason); }
        }
        if (found == 0) Console.WriteLine("INFO no bar with opposite M15/H1 confirmed triggers in the data");
        // 10 risk sizing and currency conversion
        var usd = new SymbolSpec { PipSize = 0.01, PipValue = 0.01, LotSize = 100, VolMin = 1, VolStep = 1, AccountCurrency = "USD", ManualCommissionPerLotRoundTrip = 0 };
        var z = Risk.Size(usd, 10000, 0.25, 4003, 3998, 0.5, 1); Ok(z.Units == 4 && Math.Abs(z.LossAtStop - 22) < 1e-9, "playbook worked example: $10k, 0.25%, $5 stop + $0.50 cost -> 4 oz, $22 loss", z.Note);
        var zar = new SymbolSpec { PipSize = 0.01, PipValue = 0.01 * 18.0, LotSize = 100, VolMin = 1, VolStep = 1, AccountCurrency = "ZAR", ManualCommissionPerLotRoundTrip = 0 };
        var zz = Risk.Size(zar, 100000, 0.25, 4003, 3998, 0.5, 1); Ok(zz.Units == 2 && Math.Abs(zz.LossAtStop - 198) < 1e-6, "ZAR account (USDZAR 18): R250 budget -> 2 oz, R198 loss", zz.Note);
        var tiny = Risk.Size(usd, 500, 0.25, 4003, 3990, 0.5, 1); Ok(!tiny.Ok, "minimum volume above budget -> rejected", tiny.Note);
        var c0 = new SymbolSpec { CommissionType = 0, Commission = 30, LotSize = 100, PipSize = 0.01, PipValue = 0.01 }; Ok(Math.Abs(c0.CommissionUsdPerOzRoundTrip(4000) - 0.24) < 1e-9, "commission $30 per $1M at $4000 -> $0.24/oz round trip");
        var c1 = new SymbolSpec { CommissionType = 1, Commission = 3, LotSize = 100, PipSize = 0.01, PipValue = 0.01 }; Ok(Math.Abs(c1.CommissionUsdPerOzRoundTrip(4000) - 0.06) < 1e-9, "commission $3 per lot per side -> $0.06/oz round trip");
        var c2 = new SymbolSpec { ManualCommissionPerLotRoundTrip = 108, LotSize = 100, PipSize = 0.01, PipValue = 0.18 }; Ok(Math.Abs(c2.CommissionUsdPerOzRoundTrip(4000) - 0.06) < 1e-9, "manual R108/lot round trip in a ZAR account (USDZAR 18) -> $0.06/oz");
        Ok(Math.Abs(Strategies.NetR(4003, 3997, 4015, 0.5) - (11.5 / 6.5)) < 1e-12, "net R after costs: (12-0.5)/(6+0.5) = 1.77");
        // 11 DST / SAST sessions
        Ok(Sessions.UkDst(new DateTime(2026, 3, 29, 1, 0, 0)) && !Sessions.UkDst(new DateTime(2026, 3, 29, 0, 59, 0)), "UK summer time starts 29 Mar 2026 01:00 UTC");
        Ok(Sessions.UsDst(new DateTime(2026, 3, 8, 7, 0, 0)) && !Sessions.UsDst(new DateTime(2026, 3, 8, 6, 59, 0)), "US daylight time starts 8 Mar 2026 07:00 UTC");
        Ok(!Sessions.UsDst(new DateTime(2026, 11, 1, 6, 0, 0)) && Sessions.UsDst(new DateTime(2026, 11, 1, 5, 59, 0)), "US daylight time ends 1 Nov 2026 06:00 UTC");
        Console.WriteLine("INFO sessions January: " + Sessions.Table(new DateTime(2027, 1, 12, 10, 0, 0)));
        Console.WriteLine("INFO sessions July:    " + Sessions.Table(new DateTime(2026, 7, 14, 10, 0, 0)));
        Console.WriteLine("INFO sessions mid-March gap (US moved, UK not yet): " + Sessions.Table(new DateTime(2026, 3, 17, 10, 0, 0)));
        Ok(Analyst.NyClose(new DateTime(2026, 7, 14, 12, 0, 0)) == new DateTime(2026, 7, 14, 21, 0, 0) && Analyst.NyClose(new DateTime(2027, 1, 12, 12, 0, 0)) == new DateTime(2027, 1, 12, 22, 0, 0), "New York close = 23:00 SAST in summer, 00:00 SAST in winter");
        // 12 regime coverage over history (H1)
        var cnt = new Dictionary<Regime, int>(); var ex = new Dictionary<Regime, DateTime>();
        for (int j = 400; j < b.H1.S.N; j += 3) { var t = Analyst.TfAt(b, Tf.H1, j, null); var rg = t.C.Rg.R; int v; cnt.TryGetValue(rg, out v); cnt[rg] = v + 1; ex[rg] = b.H1.S.T[j]; }
        foreach (var kv in cnt.OrderByDescending(k => k.Value)) Console.WriteLine(string.Format("INFO H1 regime {0,-22} {1,5:0.0}% of bars (e.g. {2:yyyy-MM-dd HH:mm})", RegimeInfo.Name(kv.Key), 100.0 * kv.Value / cnt.Values.Sum(), ex[kv.Key]));
        Ok(cnt.Keys.Count >= 7, "all main regimes occur in the data (" + cnt.Keys.Count + " of 8)");
        // 13 duplicate-signal guard: identical events on consecutive refreshes have identical keys
        var e1 = Analyst.Analyze(b, now(conf), conf, h1(conf)).Events.Select(e => e.Item1).ToList(); var e2 = Analyst.Analyze(b, now(conf), conf, h1(conf)).Events.Select(e => e.Item1).ToList();
        Ok(e1.SequenceEqual(e2) && e1.Count > 0, "same bar re-analysed -> same notification key (sent once)", string.Join(",", e1));
        Console.WriteLine(string.Format("\n{0} passed, {1} failed", pass, fail));
    }
}
