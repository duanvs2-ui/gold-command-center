// Live data from cTrader through the official plugin SDK: symbols, history, live quotes, account, positions, deals, calendar.
// Everything here only READS. The dashboard never sends orders.
import {
  handshake, symbols, symbolById, trendbars, subscribeQuotes, accountInfo, positions, dealHistory, economicCalendar, expectedMargin, serverTime,
} from "@spotware-web-team/sdk";
import { createClientAdapter } from "@spotware-web-team/sdk-external-api";
import { firstValueFrom, Subscription } from "rxjs";
import { resolve } from "./symbols";
import { Ser, DailySeries, Freshness, NewsItem } from "./engine";

export type Period = "m5" | "m15" | "h1" | "h4" | "d1";
export const PERIOD_MS: Record<Period, number> = { m5: 300000, m15: 900000, h1: 3600000, h4: 14400000, d1: 86400000 };
export interface Bar { t: number; o: number; h: number; l: number; c: number; v: number; }
export interface SymInfo { id: number; name: string; digits: number; lotSize: number; volumeStep: number; minVolume: number; maxVolume: number; }
export interface Quote { bid: number; ask: number; t: number; }

const WANT: Record<Period, number> = { m5: 600, m15: 3000, h1: 2000, h4: 800, d1: 450 };
const MARKETS: [string, string][] = [
  ["silver", "XAGUSD"], ["spx", "US500"], ["copper", "XCUUSD"], ["oil", "XBRUSD"], ["oil2", "XTIUSD"],
  ["EURUSD", "EURUSD"], ["USDJPY", "USDJPY"], ["GBPUSD", "GBPUSD"], ["USDCAD", "USDCAD"], ["USDSEK", "USDSEK"], ["USDCHF", "USDCHF"], ["USDZAR", "USDZAR"],
];

export class Live {
  adapter = createClientAdapter();
  host = ""; connected = false; error: string | null = null; status = "connecting to cTrader...";
  gold: SymInfo | null = null; bars = new Map<Period, Bar[]>(); quote: Quote | null = null; lastTick = 0; serverOffset = 0;
  daily = new Map<string, { name: string; id: number; bars: Bar[]; q?: Quote }>();
  spreads: number[] = []; account: any = null; positions: any[] = []; deals: any[] = []; news: NewsItem[] = []; newsAt = 0; newsStatus = "not loaded";
  margin = new Map<string, number>();
  private subs: Subscription[] = []; private refetching = new Set<Period>();
  onTick: () => void = () => {}; onBarClosed: (p: Period) => void = () => {};

  now() { return Date.now() + this.serverOffset; }

  async connect(overrides: Record<string, string>) {
    const hello = await firstValueFrom(handshake(this.adapter));
    this.host = (hello as any).hostKind ?? ""; this.connected = true;
    try { const st = await firstValueFrom(serverTime(this.adapter, {})); const t = Date.parse(String((st as any).timestamp ?? (st as any).serverTime ?? "")); if (Number.isFinite(t)) this.serverOffset = t - Date.now(); } catch { /* optional */ }
    this.status = "loading symbols...";
    const list = await firstValueFrom(symbols(this.adapter, {}));
    const light: { id: number; name: string }[] = (list.symbols ?? []).filter(s => !!s.name).map(s => ({ id: s.id, name: s.name as string }));
    const names = light.map(s => s.name); const idOf = (n: string | null) => (n ? light.find(s => s.name === n)?.id ?? null : null);
    const gname = resolve("XAUUSD", names, overrides.gold); const gid = idOf(gname);
    if (gid === null) throw new Error("gold (XAUUSD) not found at this broker - set its name in Settings");
    const det = await firstValueFrom(symbolById(this.adapter, { symbolId: [gid] }));
    const d = det.symbols[0];
    this.gold = { id: gid, name: d.name, digits: d.digits, lotSize: d.lotSize, volumeStep: d.volumeStep, minVolume: d.minVolume ?? d.volumeStep, maxVolume: d.maxVolume ?? 1e12 };
    for (const [role, wanted] of MARKETS) { const n = resolve(wanted, names, overrides[role]); const id = idOf(n); if (n && id !== null) this.daily.set(role, { name: n, id, bars: [] }); }
    // gold history on every time frame
    for (const p of ["d1", "h4", "h1", "m15", "m5"] as Period[]) { this.status = `loading gold ${p.toUpperCase()} history...`; this.bars.set(p, await this.history(gid, p, WANT[p])); }
    this.status = "loading other markets...";
    await Promise.all(Array.from(this.daily.values()).map(async m => { try { m.bars = await this.history(m.id, "d1", 300); } catch { m.bars = []; } }));
    // live quotes: gold + every intermarket symbol
    const ids = [gid, ...Array.from(this.daily.values()).map(m => m.id)];
    this.subs.push(subscribeQuotes(this.adapter, { symbolIds: ids }).subscribe({
      next: (e: any) => this.onQuote(e),
      error: (err: any) => { this.error = "quote stream stopped: " + (err?.code ?? err?.message ?? err); },
    }));
    this.status = "live";
    await this.refreshAccount(); await this.refreshNews();
  }

  /** Paged history: the host returns at most 1000 bars per request. Bars whose period has not ended yet are kept (the last one is still forming). */
  async history(symbolId: number, p: Period, want: number): Promise<Bar[]> {
    let out: Bar[] = []; let to: string | undefined = undefined;
    for (let guard = 0; guard < 10 && out.length < want; guard++) {
      const count = Math.min(1000, want - out.length);
      const r = await firstValueFrom(trendbars(this.adapter, to ? { symbolId, period: p, count, toTimestamp: to } : { symbolId, period: p, count }, { timeoutMs: 30000 }));
      const bars: Bar[] = (r.bars ?? []).map(b => ({ t: Date.parse(b.timestamp), o: b.open, h: b.high, l: b.low, c: b.close, v: b.volume }));
      if (bars.length === 0) break;
      bars.sort((a, b) => a.t - b.t);
      out = bars.filter(b => out.length === 0 || b.t < out[0].t).concat(out);
      to = new Date(bars[0].t - 1).toISOString();
      if (bars.length < Math.min(1000, want)) break;
    }
    return out;
  }

  private onQuote(e: any) {
    if (e.bid == null || e.ask == null) return;
    const t = e.timestamp ? Date.parse(e.timestamp) : this.now();
    if (this.gold && e.symbolId === this.gold.id) {
      this.quote = { bid: e.bid, ask: e.ask, t }; this.lastTick = Date.now();
      this.spreads.push(e.ask - e.bid); if (this.spreads.length > 1800) this.spreads.shift();
      const mid = (e.bid + e.ask) / 2;
      for (const p of Object.keys(PERIOD_MS) as Period[]) this.touch(p, mid, t);
      this.onTick();
      return;
    }
    for (const m of this.daily.values()) if (m.id === e.symbolId) { m.q = { bid: e.bid, ask: e.ask, t }; upd(m.bars, PERIOD_MS.d1, (e.bid + e.ask) / 2, t); }
  }

  /** Update the forming bar of a time frame with a live price; when its period is over, fetch the official closed bar. */
  private touch(p: Period, price: number, t: number) {
    const arr = this.bars.get(p); if (!arr || arr.length === 0) return;
    if (upd(arr, PERIOD_MS[p], price, t)) this.refetch(p);
  }
  private async refetch(p: Period) {
    if (!this.gold || this.refetching.has(p)) return; this.refetching.add(p);
    try {
      await new Promise(r => setTimeout(r, 1500));                      // give the server a moment to finalise the bar
      const fresh = await this.history(this.gold.id, p, 5); const arr = this.bars.get(p)!;
      for (const b of fresh) { const k = arr.findIndex(x => x.t === b.t); if (k >= 0) arr[k] = b; else if (b.t > arr[arr.length - 1].t) arr.push(b); }
      arr.sort((a, b) => a.t - b.t); while (arr.length > WANT[p] + 50) arr.shift();
    } catch (err: any) { this.error = `could not refresh ${p.toUpperCase()} bars: ${err?.code ?? err?.message ?? err}`; }
    finally { this.refetching.delete(p); this.onBarClosed(p); }
  }

  /** Closed bars only, as an engine series (drops the bar still forming). */
  ser(p: Period): Ser {
    const arr = this.bars.get(p) ?? []; const len = PERIOD_MS[p], now = this.now();
    const closed = arr.filter(b => b.t + len <= now);
    const s = new Ser(closed.length, len, p.toUpperCase());
    closed.forEach((b, i) => { s.T[i] = b.t; s.O[i] = b.o; s.H[i] = b.h; s.L[i] = b.l; s.C[i] = b.c; s.V[i] = b.v; });
    return s;
  }
  /** Daily closes keyed by trading date (a broker daily bar that opens late on day X belongs to day X+1). */
  dailySeries(role: string, name: string): DailySeries | null {
    const m = role === "gold" ? { bars: this.bars.get("d1") ?? [] } : this.daily.get(role); if (!m || m.bars.length < 5) return null;
    const s = new DailySeries(name, Freshness.RealTime); for (const b of m.bars) s.set(b.t + 12 * 3600000, b.c); return s;
  }
  mid(role: string) { const m = this.daily.get(role); if (!m) return NaN; if (m.q) return (m.q.bid + m.q.ask) / 2; const b = m.bars[m.bars.length - 1]; return b ? b.c : NaN; }

  async refreshAccount() {
    try { this.account = await firstValueFrom(accountInfo(this.adapter, {})); } catch (e: any) { this.error = "account info unavailable: " + (e?.code ?? e?.message ?? e); }
    try { const r = await firstValueFrom(positions(this.adapter, {})); this.positions = (r as any).positions ?? []; } catch { /* web may restrict */ }
    try {
      const to = new Date(this.now()).toISOString(), from = new Date(this.now() - 8 * 86400000).toISOString();
      const r = await firstValueFrom(dealHistory(this.adapter, { fromTimestamp: from, toTimestamp: to })); this.deals = r.deals ?? [];
    } catch { /* optional */ }
  }

  async refreshNews() {
    try {
      const from = new Date(this.now() - 86400000).toISOString(), to = new Date(this.now() + 8 * 86400000).toISOString();
      const r = await firstValueFrom(economicCalendar(this.adapter, { currencies: ["USD"], fromTimestamp: from, toTimestamp: to }));
      const ev = r.events ?? [];
      this.news = ev.filter(e => !e.isAllDay).map(e => ({ TimeUtc: Date.parse(e.utcTimestamp), Title: e.name, Currency: e.currency, Impact: isHighImpact(e) ? "High" : "Low", Actual: e.actualResult, Consensus: e.consensusResult, Previous: e.previousResult }));
      this.newsAt = Date.now(); this.newsStatus = `cTrader calendar, ${ev.length} US events loaded`;
    } catch (e: any) { this.newsStatus = "cTrader calendar unavailable (" + (e?.code ?? e?.message ?? e) + ")"; }
  }

  async refreshDaily() { await Promise.all(Array.from(this.daily.values()).map(async m => { try { const b = await this.history(m.id, "d1", 300); if (b.length > 0) m.bars = b; } catch { /* keep old */ } })); }

  async margin1(units: number): Promise<{ buy: number; sell: number } | null> {
    if (!this.gold) return null;
    try { const r = await firstValueFrom(expectedMargin(this.adapter, { symbolId: this.gold.id, volume: units })); return { buy: r.buyMargin, sell: r.sellMargin }; } catch { return null; }
  }
}

/** Put a live price into the forming bar; returns true when a new bar had to be started (the previous one has closed). */
function upd(arr: Bar[], len: number, price: number, t: number): boolean {
  const last = arr[arr.length - 1]; if (!last) return false;
  if (t < last.t + len) { last.h = Math.max(last.h, price); last.l = Math.min(last.l, price); last.c = price; last.v++; return false; }
  arr.push({ t: t - ((t - last.t) % len), o: price, h: price, l: price, c: price, v: 1 }); return true;
}

/** cTrader rates events by 'volatility'; the scale is not documented, so the plugin also treats the big US releases as high impact by name. */
const KEY_US = /(non[- ]?farm|nonfarm|payroll|\bcpi\b|consumer price|\bpce\b|personal consumption|fomc|fed(eral)? (funds|interest)|interest rate decision|powell|gdp|retail sales|ism (manufacturing|services|non)|jolts|unemployment rate|ppi|producer price)/i;
export function isHighImpact(e: any) { return (typeof e.volatility === "number" && e.volatility >= 3) || KEY_US.test(e.name ?? ""); }
