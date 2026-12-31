// Test host: plays the role of cTrader for the plugin page, using the SDK's own host-side handlers and recorded FP data.
import {
  helloHandler, symbolsHandler, symbolByIdHandler, trendbarsHandler, subscribeQuotesHandler, accountInfoHandler, positionsHandler, dealHistoryHandler,
  economicCalendarHandler, serverTimeHandler, expectedMarginHandler,
} from "@spotware-web-team/sdk";
import { createHostAdapter } from "@spotware-web-team/sdk-external-api";
import { Observable } from "rxjs";

declare const DATA: any;
(async () => {
  const data = await (await fetch("/test/host/data.json")).json();
  const nowMs = Date.parse(data.now), offset = nowMs - Date.now();
  const sym = (id: number) => data.symbols.find((s: any) => s.id === id);
  const iframe = document.getElementById("plugin") as HTMLIFrameElement;
  const adapter = createHostAdapter({ id: "test-host", frame: iframe as any, window });
  const sub = (o: Observable<any>) => o.subscribe({ error: (e: any) => console.error("handler error", e) });
  sub(helloHandler(adapter, () => [{ hostKind: "desktop", hostVersion: "test" } as any]));
  sub(serverTimeHandler(adapter, () => [{ serverTime: new Date(Date.now() + offset).toISOString() }]));
  sub(symbolsHandler(adapter, () => [{ symbols: data.symbols.map((s: any) => ({ id: s.id, name: s.name })) }]));
  sub(symbolByIdHandler(adapter, (req: any) => [{ symbols: req.symbolId.map((id: number) => { const s = sym(id); return { symbolId: id, name: s.name, digits: s.digits, pipPosition: s.digits === 2 ? 2 : 4, volumeStep: 1, lotSize: 100, minVolume: 1, maxVolume: 100000, pnlConversionFeeRate: 0 }; }) }]));
  sub(trendbarsHandler(adapter, (req: any) => {
    const s = sym(req.symbolId); const all = (s.bars[req.period] ?? []).map((b: any) => ({ timestamp: b[0], open: b[1], high: b[2], low: b[3], close: b[4], volume: b[5] }));
    const to = req.toTimestamp ? Date.parse(req.toTimestamp) : Date.now() + offset;
    const upto = all.filter((b: any) => Date.parse(b.timestamp) <= to);
    return [{ symbolId: req.symbolId, period: req.period, bars: upto.slice(Math.max(0, upto.length - (req.count ?? 1000))) }];
  }));
  sub(subscribeQuotesHandler(adapter, (req: any) => new Observable<any>(obs => {
    const tick = () => { for (const id of req.symbolIds) { const s = sym(id); const k = s.bars.m15 ? s.bars.m15 : s.bars.d1; const last = k[k.length - 1]; const mid = last[1] + (Math.random() - 0.5) * (s.digits === 2 ? 0.4 : 0.0002); const half = s.digits === 2 ? 0.17 : 0.00005;
      obs.next({ type: "quoteEvent", data: { symbolId: id, bid: +(mid - half).toFixed(s.digits), ask: +(mid + half).toFixed(s.digits), timestamp: new Date(Date.now() + offset).toISOString() } }); } };
    tick(); const h = setInterval(tick, 700); return () => clearInterval(h);
  })));
  sub(accountInfoHandler(adapter, () => [{ userId: 1, traderId: 1, login: 1, accountType: "hedged", environmentType: "demo", depositCurrency: "USD", leverage: 500, registrationTimestamp: "2024-01-01T00:00:00Z", isSwapFree: false, isLimitedRisk: false, balance: 10000, equity: 10000, margin: 0, freeMargin: 10000, unrealizedNetPnl: 0 } as any]));
  sub(positionsHandler(adapter, () => [{ positions: [] }]));
  sub(dealHistoryHandler(adapter, () => [{ deals: [], hasMore: false }]));
  sub(economicCalendarHandler(adapter, () => [{ events: [
    { currency: "USD", countryCode: "US", name: "CPI m/m", type: "inflation", volatility: 3, utcTimestamp: new Date(nowMs + 2.5 * 3600000).toISOString(), isAllDay: false, consensusResult: 0.3, previousResult: 0.4 },
    { currency: "USD", countryCode: "US", name: "Initial Jobless Claims", type: "employment", volatility: 2, utcTimestamp: new Date(nowMs + 26 * 3600000).toISOString(), isAllDay: false } ] }]));
  sub(expectedMarginHandler(adapter, (req: any) => [{ symbolId: req.symbolId, volume: req.volume, buyMargin: req.volume * 4000 / 500, sellMargin: req.volume * 4000 / 500 }]));
  localStorage.removeItem("gcc.sent"); if (location.search.includes("noyields")) localStorage.setItem("gcc.prefs", JSON.stringify({ reqY: false })); else localStorage.removeItem("gcc.prefs");
  iframe.src = "/index.html";
})();
