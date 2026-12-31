// Gold Command Center (web) - wires live cTrader data into the shared engine and redraws the dashboard.
import {
  Settings, Ind, Book, MarketNow, SymbolSpec, AccountState, Analyst, Report, Status, DailySeries, Freshness, MacroData, NewsItem,
  m5Timing, nextHourOutlook, median, Sessions, dayOf, Setup,
} from "./engine";
import { Live, Period } from "./live";
import { render, Ui, toast } from "./ui";

// ---------------------------------------------------------------- settings (saved on this device)
export interface Prefs {
  risk: number; riskRev: number; daily: number; minScore: number; commUsdPerLotRt: number; lny: boolean; notify: boolean; sound: boolean;
  a: boolean; a15: boolean; b: boolean; c: boolean; reqCal: boolean; reqY: boolean; reqDxy: boolean; reqSil: boolean; macroUrl: string; map: Record<string, string>;
}
const DEF: Prefs = { risk: 0.25, riskRev: 0.10, daily: 0.75, minScore: 6, commUsdPerLotRt: 0, lny: true, notify: true, sound: true, a: true, a15: true, b: true, c: true, reqCal: true, reqY: true, reqDxy: true, reqSil: true, macroUrl: "/api/macro", map: {} };
export function loadPrefs(): Prefs { try { return { ...DEF, ...JSON.parse(localStorage.getItem("gcc.prefs") || "{}") }; } catch { return { ...DEF }; } }
export function savePrefs(p: Prefs) { try { localStorage.setItem("gcc.prefs", JSON.stringify(p)); } catch { /* private mode */ } }
function settingsFrom(pr: Prefs): Settings {
  const s = new Settings();
  Object.assign(s, { RiskPercentTrend: pr.risk, RiskPercentReversal: pr.riskRev, DailyLossLimitPercent: pr.daily, MinScoreConfirm: pr.minScore, LondonNewYorkOnly: pr.lny,
    UseBreakout: pr.a, UseBreakoutM15: pr.a15, UseContinuation: pr.b, UseReversal: pr.c, RequireNewsCalendar: pr.reqCal, RequireYields: pr.reqY, RequireDollarIndex: pr.reqDxy, RequireSilver: pr.reqSil });
  return s;
}

// ---------------------------------------------------------------- state
let prefs = loadPrefs(); let P = settingsFrom(prefs);
const live = new Live(); const ind = new Map<Period, Ind>(); let dirty = true;
let dxyLegs = 0; let macro: any = null, macroAt = 0, macroStatus = "not loaded yet"; let report: Report | null = null;
const ui: Ui = { prefs, setPrefs: (p: Prefs) => { prefs = p; savePrefs(p); P = settingsFrom(p); ind.clear(); dirty = true; }, live, report: null, extra: null };

function rebuild(p: Period) { const s = live.ser(p); if (s.N > 0) ind.set(p, new Ind(s, P)); }

// ---------------------------------------------------------------- macro service (yields, breakevens, GLD, GDX, COT, backup calendar)
async function loadMacro() {
  if (!prefs.macroUrl) { macroStatus = "no macro service set"; return; }
  try {
    const r = await fetch(prefs.macroUrl, { cache: "no-store" }); if (!r.ok) throw new Error("HTTP " + r.status);
    macro = await r.json(); macroAt = Date.now(); macroStatus = macro.status ?? "loaded"; dirty = true;
  } catch (e: any) { macroStatus = "macro service unreachable (" + (e?.message ?? e) + ") - yields, COT and ETF data unavailable"; }
}
function ds(name: string, rows: [string, number][] | undefined, fr: Freshness): DailySeries | null {
  if (!rows || rows.length === 0) return null; const s = new DailySeries(name, fr); for (const [d, v] of rows) if (Number.isFinite(v)) s.set(Date.parse(d + "T00:00:00Z"), v); return s;
}
/** Massive publishes 10-year breakeven inflation monthly; carry the latest monthly value onto each daily yield date (up to 70 days, since each month is published with a lag) so the real-yield factor can be computed. */
function fillMonthly(be: DailySeries | null, onto: DailySeries | null | undefined): DailySeries | null {
  if (!be || !onto || be.count === 0) return be;
  const out = new DailySeries(be.Name, be.Fresh); let j = -1;
  for (const k of onto.keys) { while (j + 1 < be.keys.length && be.keys[j + 1] <= k) j++; if (j >= 0 && k - be.keys[j] <= 70 * 86400000) out.set(k, be.vals[j]); }
  return out;
}

function macroData(now: number): MacroData {
  const m: MacroData = { NowUtc: now };
  m.Gold = live.dailySeries("gold", "Gold");
  const legs: [string, number][] = [["EURUSD", -0.576], ["USDJPY", 0.136], ["GBPUSD", -0.119], ["USDCAD", 0.091], ["USDSEK", 0.042], ["USDCHF", 0.036]];
  const ser = legs.map(([r, w]) => [live.dailySeries(r, r), w] as [DailySeries | null, number]);
  // ICE dollar-index formula from the broker's FX pairs; if a small leg (SEK, CHF, CAD) is missing at this broker it is left out (direction only)
  const avail = ser.filter(([s]) => s); dxyLegs = avail.length;
  if (ser[0][0] && ser[1][0] && avail.length >= 4) { const dxy = new DailySeries("DXY", Freshness.RealTime); for (const k of ser[0][0].keys) { let v = 50.14348112, okk = true; for (const [s, w] of avail) { const x = s!.at(k); if (!Number.isFinite(x)) { okk = false; break; } v *= Math.pow(x, w); } if (okk) dxy.set(k, v); } m.Dxy = dxy; }
  m.Silver = live.dailySeries("silver", "Silver"); m.Spx = live.dailySeries("spx", "S&P 500"); m.Copper = live.dailySeries("copper", "Copper");
  m.Oil = live.dailySeries("oil", "Oil") ?? live.dailySeries("oil2", "Oil");
  const inCcy = (role: string, divide: boolean) => { const fx = live.dailySeries(role, role); if (!fx || !m.Gold) return null; const s = new DailySeries(role, Freshness.RealTime); for (let k = 0; k < m.Gold.keys.length; k++) { const x = fx.at(m.Gold.keys[k]); if (Number.isFinite(x) && x > 0) s.set(m.Gold.keys[k], divide ? m.Gold.vals[k] / x : m.Gold.vals[k] * x); } return s; };
  m.GoldEur = inCcy("EURUSD", true); m.GoldJpy = inCcy("USDJPY", false); m.GoldZar = inCcy("USDZAR", false);
  if (macro) {
    m.Y2 = ds("US 2-year", macro.y2, Freshness.Daily); m.Y10 = ds("US 10-year", macro.y10, Freshness.Daily); m.Y3m = ds("US 3-month", macro.y3m, Freshness.Daily);
    m.Breakeven10 = fillMonthly(ds("Breakeven 10y", macro.be10, Freshness.Daily), m.Y10); m.Gld = ds("GLD", macro.gld, Freshness.Daily); m.GldVolume = ds("GLD volume", macro.gldVol, Freshness.Daily);
    m.Miners = ds("GDX", macro.gdx, Freshness.Daily); m.CotNetSpec = ds("COT net", macro.cotNet, Freshness.Weekly); m.CotOi = ds("COT OI", macro.cotOi, Freshness.Weekly);
  }
  return m;
}

// ---------------------------------------------------------------- account
function accPerUsd(ccy: string): number {
  if (!ccy || ccy === "USD") return 1;
  const direct = live.mid("USD" + ccy); if (Number.isFinite(direct)) return direct;          // e.g. USDZAR
  const inv = live.mid(ccy + "USD"); if (Number.isFinite(inv) && inv > 0) return 1 / inv;    // e.g. EURUSD
  return NaN;
}
function accountState(now: number): AccountState {
  const a = new AccountState(); const ai = live.account; if (!ai) return a;
  a.Balance = ai.balance; a.Equity = ai.equity ?? ai.balance;
  const dayStart = Sessions.sastDay(now) - 2 * 3600000; const dow = (new Date(Sessions.toSast(now)).getUTCDay() + 6) % 7; const weekStart = dayStart - dow * 86400000;
  const gname = live.gold?.name;
  for (const d of live.deals) {
    if (!d.closingTime || d.netProfit == null) continue; const t = Date.parse(d.closingTime);
    if (t >= dayStart) { a.TodayPnl += d.netProfit; if (d.symbolName === gname && d.netProfit < 0) a.StoppedToday++; }
    if (t >= weekStart) a.WeekPnl += d.netProfit;
  }
  const unreal = ai.unrealizedNetPnl ?? 0; a.TodayPnl += unreal; a.WeekPnl += unreal;
  const k = accPerUsd(ai.depositCurrency ?? "USD");
  for (const p of live.positions) {
    if (p.symbolName !== gname) continue; a.OpenGoldPositions++;
    if (p.stopLoss == null) { a.HasUnprotected = true; continue; }
    const d = p.side === "buy" ? 1 : -1, dist = d * (p.entryPrice - p.stopLoss); if (dist > 0 && Number.isFinite(k)) a.OpenGoldRiskMoney += dist * p.volume * k;
  }
  return a;
}

// ---------------------------------------------------------------- the analysis tick
let lastSetupKey: string | null = null, lastSetupText = "", lastLean = 0;
function analyse() {
  if (!live.gold || !live.quote) return;
  for (const p of ["m5", "m15", "h1", "h4", "d1"] as Period[]) if (!ind.has(p)) rebuild(p);
  const b = new Book(); b.P = P; b.M15 = ind.get("m15")!; b.H1 = ind.get("h1")!; b.H4 = ind.get("h4")!; b.D1 = ind.get("d1")!; b.M5 = ind.get("m5");
  if (!b.M15 || !b.H1 || !b.H4 || !b.D1) return;
  const now = live.now(); const ccy = live.account?.depositCurrency ?? "USD";
  const spec = new SymbolSpec(); const g = live.gold;
  Object.assign(spec, { AccPerUsdPerUnit: accPerUsd(ccy), LotSize: g.lotSize, VolMin: g.minVolume, VolStep: g.volumeStep, VolMax: g.maxVolume, CommissionUsdPerOzRoundTrip: prefs.commUsdPerLotRt / g.lotSize, AccountCurrency: ccy });
  const m = new MarketNow();
  const news: NewsItem[] = live.news.length > 0 ? live.news : (macro?.news ?? []).map((n: any) => ({ TimeUtc: Date.parse(n.t), Title: n.title, Currency: n.ccy, Impact: n.impact }));
  Object.assign(m, { NowUtc: now, LastTickUtc: live.lastTick + live.serverOffset, Bid: live.quote.bid, Ask: live.quote.ask, SpreadMedian: median(live.spreads), MarketOpen: marketOpen(now),
    News: news, CalendarOk: live.news.length > 0 ? Date.now() - live.newsAt < 6 * 3600000 : !!macro?.news?.length, CalendarStatus: live.news.length > 0 ? live.newsStatus : (macro?.newsStatus ?? live.newsStatus),
    Macro: macroData(now), Acct: accountState(now), Spec: spec });
  const rep = Analyst.analyze(b, m);
  const chosen: Setup | null = rep.Chosen;
  ui.report = rep;
  ui.extra = { m5: m5Timing(b.M5, chosen, now, m.Mid), outlook: nextHourOutlook(rep, b, now), macroStatus, macroAt, now, spreadMedian: m.SpreadMedian, ccy, host: live.host, gold: g, accPerUsd: spec.AccPerUsdPerUnit, newsSource: m.CalendarStatus, dxyLegs };
  report = rep; notify(rep, now);
}
function marketOpen(utc: number) {
  const d = new Date(utc), dow = d.getUTCDay(); if (dow === 6) return false;
  const nyc = Analyst.nyClose(utc - 70 * 60000); if (utc >= nyc && utc < nyc + 65 * 60000) return false;
  if (dow === 0 && d.getUTCHours() < 22) return false;
  if (dow === 5 && utc >= Analyst.nyClose(dayOf(utc) + 12 * 3600000)) return false;
  return true;
}

// ---------------------------------------------------------------- notifications (once per event per day)
function notify(rep: Report, now: number) {
  const day = String(Sessions.sastDay(now)); let sent: string[] = [];
  try { sent = JSON.parse(localStorage.getItem("gcc.sent") || "[]"); } catch { /* */ }
  const ev: [string, string, string, string][] = rep.Events.map(e => [e[0], e[1], e[2], e[0].startsWith("conf") ? "good" : "info"]);
  if (rep.H1?.C) {
    const lean = rep.H1.Lean; if (lean !== 0 && lastLean !== 0 && lean !== lastLean) ev.push(["trend:" + lean + ":" + rep.H1.C.X.S.T[rep.H1.C.I], "1-hour trend changed " + (lean > 0 ? "UP ▲" : "DOWN ▼"), rep.H1.C.Rg.Text, "info"]);
    if (lean !== 0) lastLean = lean;
    for (const t of [rep.H1, rep.M15]) if (t?.Rev && t.Rev.Rank >= 2) ev.push([`rev:${t.Name}:${t.Rev.Level}:${t.Rev.TrendDir}`, `${t.Name} reversal warning: ${t.Rev.Level}`, t.Rev.Summary, "bad"]);
  }
  const key = rep.Chosen && (rep.Status === Status.BuyConfirmed || rep.Status === Status.SellConfirmed || rep.Status === Status.Wait) ? `${rep.Chosen.Tf}:${rep.Chosen.Code}:${rep.Chosen.Dir}` : null;
  if (lastSetupKey && key !== lastSetupKey && (rep.Status === Status.NoTrade || rep.Status === Status.Wait)) ev.push([`inval:${lastSetupKey}:${new Date(now).getUTCHours()}`, "Opportunity no longer valid", lastSetupText + " - " + rep.Reason, "bad"]);
  lastSetupKey = key; lastSetupText = rep.Chosen ? `${rep.Chosen.Side} ${rep.Chosen.Strategy}` : "";
  for (const n of rep.Upcoming) if (n.TimeUtc > now && n.TimeUtc <= now + 30 * 60000) ev.push([`news:${n.TimeUtc}:${n.Title}`, `High-impact news at ${hm(Sessions.toSast(n.TimeUtc))} SAST`, n.Title + " - no new gold trades from 15 min before to 15 min after.", "bad"]);
  let changed = false;
  for (const e of ev) { const k = day + ":" + e[0]; if (sent.includes(k)) continue; sent.push(k); changed = true; if (prefs.notify) toast(e[1], e[2], e[3], prefs.sound); }
  if (changed) try { localStorage.setItem("gcc.sent", JSON.stringify(sent.slice(-300))); } catch { /* */ }
}
const hm = (ms: number) => { const d = new Date(ms); return String(d.getUTCHours()).padStart(2, "0") + ":" + String(d.getUTCMinutes()).padStart(2, "0"); };

// ---------------------------------------------------------------- start
async function start() {
  render(ui, "Connecting to cTrader...");
  live.onTick = () => { dirty = true; };
  live.onBarClosed = (p) => { rebuild(p); dirty = true; };
  try { await live.connect(prefs.map); }
  catch (e: any) {
    render(ui, live.connected ? "Could not load gold: " + (e?.message ?? e) : "This dashboard runs inside cTrader (Web, Mobile, Windows or Mac) as a plugin. Open it from cTrader's plugin bar; a plain browser has no price feed. (" + (e?.code ?? e?.message ?? e) + ")");
    return;
  }
  await loadMacro();
  setInterval(() => { if (dirty) { dirty = false; try { analyse(); } catch (e: any) { live.error = "analysis error: " + (e?.message ?? e); } render(ui); } }, 1000);
  setInterval(() => { live.refreshAccount(); dirty = true; }, 15000);
  setInterval(() => { live.refreshNews(); }, 30 * 60000);
  setInterval(() => { live.refreshDaily(); }, 30 * 60000);
  setInterval(() => { loadMacro(); }, 30 * 60000);
  setInterval(() => { dirty = true; }, 5000);                                  // keep clocks, countdowns and staleness checks current
}
start();
