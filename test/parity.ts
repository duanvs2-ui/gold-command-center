// Parity test: the TypeScript engine must reproduce the C# engine's results on the same bars.
import * as fs from "fs";
import { Ser, Settings, Ind, Book, MarketNow, SymbolSpec, AccountState, Analyst, Tf, DailySeries, MacroData, TfReport, dayOf } from "../src/engine";

const CSV = "/mnt/user-data/uploads/cAlgo/Data/cBots/FxIntel Data Export/XAUUSD_M15.csv";
const lines = fs.readFileSync(CSV, "utf8").split("\n").slice(1).filter(l => l.length > 10);
const s = new Ser(lines.length, 15 * 60000, "XAUUSD");
lines.forEach((l, i) => { const f = l.split(","); s.T[i] = Date.parse(f[0].replace(" ", "T") + ":00Z"); s.O[i] = +f[1]; s.H[i] = +f[2]; s.L[i] = +f[3]; s.C[i] = +f[4]; s.V[i] = +f[5]; });
const P = new Settings(); P.RequireNewsCalendar = false; P.RequireYields = false;
const h1 = s.resample(3600000, "H1"), h4 = s.resample(4 * 3600000, "H4"), d1 = s.resample(86400000, "D1", 22);
const t0 = Date.now();
const b = new Book(); b.P = P; b.M15 = new Ind(s, P); b.H1 = new Ind(h1, P); b.H4 = new Ind(h4, P); b.D1 = new Ind(d1, P);
console.log(`indicators built in ${Date.now() - t0} ms for ${s.N} M15 bars`);
const raw = JSON.parse(fs.readFileSync("/home/claude/gccweb/test/macro_series.json", "utf8"));
const series: Record<string, DailySeries> = {};
for (const k of Object.keys(raw)) { const ds = new DailySeries(k, raw[k].fresh); raw[k].d.forEach((d: string, j: number) => { ds.keys.push(Date.parse(d + "T00:00:00Z")); ds.vals.push(raw[k].v[j]); }); series[k] = ds; }
const cut = (x: DailySeries | undefined, now: number, today: number) => { if (!x) return null; const r = new DailySeries(x.Name, x.Fresh); const day = dayOf(now); for (let j = 0; j < x.keys.length; j++) { if (x.keys[j] >= day) break; r.keys.push(x.keys[j]); r.vals.push(x.vals[j]); } if (Number.isFinite(today)) r.set(day, today); return r; };
const macroAt = (now: number, g: number): MacroData => ({ NowUtc: now, Gold: cut(series.Gold, now, g), Dxy: cut(series.Dxy, now, NaN), Silver: cut(series.Silver, now, NaN), Spx: cut(series.Spx, now, NaN), GoldEur: cut(series.GoldEur, now, NaN), GoldJpy: cut(series.GoldJpy, now, NaN), Miners: cut(series.Miners, now, NaN) });

const close = (a: any, b2: any) => (a === null && b2 === null) || (a !== null && b2 !== null && Math.abs(a - b2) <= 1e-7 * Math.max(1, Math.abs(a)));
function tfJson(r: TfReport) {
  if (!r.C) return null; const c = r.C;
  return { rg: c.Rg.R, thi: Number.isFinite(c.Th.Index) ? c.Th.Index : null, st: Number.isFinite(c.Th.St) ? c.Th.St : null, lt: Number.isFinite(c.Th.Lt) ? c.Th.Lt : null, state: c.S.State, dir: Number.isFinite(c.Dir) ? c.Dir : null,
    gb: [r.GateBuy.ScoreX, r.GateBuy.ScoreUp, r.GateBuy.Pass ? 1 : 0, r.GateBuy.BackOk ? 1 : 0], gs: [r.GateSell.ScoreX, r.GateSell.ScoreUp, r.GateSell.Pass ? 1 : 0, r.GateSell.BackOk ? 1 : 0], rev: r.Rev.Level, lean: r.Lean,
    best: r.Best ? r.Best.Code + r.Best.Dir + r.Best.State : "", setups: r.Setups.map(z => ({ code: z.Code, dir: z.Dir, state: z.State, entry: z.Entry, stop: z.Stop, target: z.Target, netr: Number.isFinite(z.NetR) ? z.NetR : null, checks: z.Checks.map(k => k.Pass ? "1" : "0").join("") })) };
}
function diffObj(a: any, c: any, path: string, out: string[]) {
  if (typeof a === "number" || typeof c === "number" || a === null || c === null) { if (!close(a, c)) out.push(`${path}: ts=${a} cs=${c}`); return; }
  if (Array.isArray(a)) { if (a.length !== c.length) { out.push(`${path}: length ts=${a.length} cs=${c.length}`); return; } a.forEach((x, k) => diffObj(x, c[k], `${path}[${k}]`, out)); return; }
  if (typeof a === "object") { for (const k of Object.keys(c)) diffObj(a[k], c[k], path + "." + k, out); return; }
  if (a !== c) out.push(`${path}: ts=${a} cs=${c}`);
}
const ref = fs.readFileSync("/home/claude/gccweb/test/parity_cs.jsonl", "utf8").trim().split("\n").map(l => JSON.parse(l));
let bad = 0, compared = 0, conf = 0, statusCounts: Record<number, number> = {}; const examples: string[] = [];
for (const r of ref) {
  const i = r.i, closeT = s.closeTime(i), i1 = b.H1.S.lastClosedAt(closeT);
  const mn = new MarketNow(); Object.assign(mn, { NowUtc: closeT, LastTickUtc: closeT, Bid: s.C[i] - 0.175, Ask: s.C[i] + 0.175, SpreadMedian: 0.35, CalendarOk: true, MarketOpen: true });
  mn.Spec = new SymbolSpec(); mn.Acct = new AccountState(); mn.Acct.Equity = 10000; mn.Acct.Balance = 10000;
  if (r.macro) mn.Macro = macroAt(closeT, s.C[i]);
  const a = Analyst.tfAt(b, Tf.M15, i, mn), h = Analyst.tfAt(b, Tf.H1, i1, mn), rep = Analyst.analyze(b, mn, i, i1);
  const mine: any = { i, i1, m15: tfJson(a), h1: tfJson(h), status: rep.Status, dirr: rep.Dir, score: rep.Score ? rep.Score.Total : null, chosen: rep.Chosen ? (rep.Chosen.Tf === Tf.M15 ? "M15" : "H1") + ":" + rep.Chosen.Code + rep.Chosen.Dir : "", events: rep.Events.length,
    facs: r.macro ? rep.Factors.map(f => ({ n: f.Name, s: f.Status, i: f.Implied })) : null };
  const theirs = { ...r }; delete theirs.t; delete theirs.macro;
  const out: string[] = []; diffObj(mine, theirs, "", out); compared++; statusCounts[rep.Status] = (statusCounts[rep.Status] || 0) + 1;
  if (rep.Status <= 1) conf++;
  if (out.length > 0) { bad++; if (examples.length < 8) examples.push(r.t + " " + out.slice(0, 4).join(" | ")); }
}
console.log(`compared ${compared} bars (every 7th M15 bar, May 2022 - Dec 2026; ${ref.filter(r => r.macro).length} with macro data): ${bad} with any difference`);
console.log("status counts", statusCounts, "confirmed", conf);
examples.forEach(e => console.log("  " + e));
process.exit(bad === 0 ? 0 : 1);
