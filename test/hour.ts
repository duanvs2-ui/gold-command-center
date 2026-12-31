// How often did the next-hour lean match the next 1-hour bar's direction? (FP gold, 2022-2026, every H1 close)
import * as fs from "fs";
import { Ser, Settings, Ind, Book, MarketNow, Analyst, nextHourOutlook, Tf } from "../src/engine";
const lines = fs.readFileSync("/mnt/user-data/uploads/cAlgo/Data/cBots/FxIntel Data Export/XAUUSD_M15.csv", "utf8").split("\n").slice(1).filter(l => l.length > 10);
const s = new Ser(lines.length, 900000, "XAUUSD"); lines.forEach((l, i) => { const f = l.split(","); s.T[i] = Date.parse(f[0].replace(" ", "T") + ":00Z"); s.O[i] = +f[1]; s.H[i] = +f[2]; s.L[i] = +f[3]; s.C[i] = +f[4]; s.V[i] = +f[5]; });
const P = new Settings(); P.RequireNewsCalendar = false; P.RequireYields = false; P.RequireDollarIndex = false; P.RequireSilver = false;
const h1 = s.resample(3600000, "H1"), b = new Book(); b.P = P; b.M15 = new Ind(s, P); b.H1 = new Ind(h1, P); b.H4 = new Ind(s.resample(4 * 3600000, "H4"), P); b.D1 = new Ind(s.resample(86400000, "D1", 22), P);
const res: Record<string, { n: number; hit: number; move: number }> = {};
for (let j = 400; j < h1.N - 1; j++) {
  const closeT = h1.closeTime(j), i15 = s.lastClosedAt(closeT); if (h1.T[j + 1] !== closeT) continue;
  const mn = new MarketNow(); Object.assign(mn, { NowUtc: closeT, LastTickUtc: closeT, Bid: h1.C[j] - 0.17, Ask: h1.C[j] + 0.18, SpreadMedian: 0.35, CalendarOk: true });
  const rep = new (Analyst as any).constructor(); void rep;
  const r = Analyst.analyze(b, mn, i15, j); const bk = { ...b, H1: b.H1 } as Book;
  // outlook uses the last H1 bar for the range; give it the H1 indicator truncated by index via a shallow view
  const o = nextHourOutlook(r, { ...bk, H1: { ...b.H1, S: { ...b.H1.S, N: j + 1 } } as any } as Book, closeT);
  const key = o.Lean === 0 ? "no lean" : o.Strength; const nx = h1.C[j + 1] - h1.C[j];
  res[key] = res[key] || { n: 0, hit: 0, move: 0 }; res[key].n++; if (o.Lean !== 0 && Math.sign(nx) === o.Lean) res[key].hit++; res[key].move += o.Lean * nx;
}
for (const [k, v] of Object.entries(res)) console.log(`${k.padEnd(8)} hours ${v.n}  ${k === "no lean" ? "" : `lean matched next hour ${(100 * v.hit / v.n).toFixed(1)}%  avg move in lean direction $${(v.move / v.n).toFixed(3)}`}`);
