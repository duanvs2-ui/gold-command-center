// Gold Command Center - analysis engine (TypeScript port of the tested C# engine in engine/*.cs).
// A line-by-line translation: the parity test (test/parity.ts) runs both on the same bars and requires identical results.
// Times are UTC milliseconds. Bars are CLOSED bars only (the live app drops the bar that is still forming).

/* eslint-disable @typescript-eslint/no-explicit-any */
export const NaNv = Number.NaN;
const MS_MIN = 60000, MS_H = 3600000, MS_D = 86400000;

// ------------------------------------------------------------------ helpers
export const ok = (x: number) => Number.isFinite(x);
export const clip = (x: number, lo = -1, hi = 1) => (Number.isNaN(x) ? NaN : Math.max(lo, Math.min(hi, x)));
export function mean(xs: number[]) { const a = xs.filter(ok); return a.length === 0 ? NaN : a.reduce((s, v) => s + v, 0) / a.length; }
export function median(xs: Iterable<number>) { const a = Array.from(xs).filter(ok).sort((p, q) => p - q); if (a.length === 0) return NaN; const m = a.length >> 1; return a.length % 2 === 1 ? a[m] : 0.5 * (a[m - 1] + a[m]); }
export function corr(a: number[], b: number[]) {
  const n = Math.min(a.length, b.length); let sa = 0, sb = 0, saa = 0, sbb = 0, sab = 0, k = 0;
  for (let i = 0; i < n; i++) { if (!ok(a[i]) || !ok(b[i])) continue; k++; sa += a[i]; sb += b[i]; saa += a[i] * a[i]; sbb += b[i] * b[i]; sab += a[i] * b[i]; }
  if (k < 10) return NaN;
  const cov = sab / k - (sa / k) * (sb / k), va = saa / k - (sa / k) * (sa / k), vb = sbb / k - (sb / k) * (sb / k);
  return va <= 0 || vb <= 0 ? NaN : cov / Math.sqrt(va * vb);
}
/** .NET Math.Round (banker's rounding, half to even). */
export function roundEven(x: number, digits = 0) {
  if (!ok(x)) return x; const f = Math.pow(10, digits), y = x * f, r = Math.round(y);
  return (Math.abs(y % 1) === 0.5 ? (r % 2 === 0 ? r : r - 1) : r) / f;
}
const f2 = (v: number) => (ok(v) ? v.toFixed(2) : "-");
const pct0 = (v: number) => (ok(v) ? Math.round(v * 100) + "%" : "n/a");
const sgn = (v: number, d = 2) => (v >= 0 ? "+" : "") + v.toFixed(d);
export const dayOf = (ms: number) => Math.floor(ms / MS_D) * MS_D;

export enum Tf { M15 = 0, H1 = 1 }

// ------------------------------------------------------------------ bars
export class Ser {
  T: number[]; O: number[]; H: number[]; L: number[]; C: number[]; V: number[]; N: number; Len: number; Name: string;
  constructor(n: number, len: number, name: string) {
    this.N = n; this.Len = len; this.Name = name;
    this.T = new Array(n).fill(0); this.O = new Array(n).fill(0); this.H = new Array(n).fill(0); this.L = new Array(n).fill(0); this.C = new Array(n).fill(0); this.V = new Array(n).fill(0);
  }
  closeTime(i: number) { return this.T[i] + this.Len; }
  lastClosedAt(utc: number) { let lo = 0, hi = this.N - 1, ans = -1; while (lo <= hi) { const m = (lo + hi) >> 1; if (this.T[m] + this.Len <= utc) { ans = m; lo = m + 1; } else hi = m - 1; } return ans; }
  resample(len: number, name: string, dayStartHourUtc = 0): Ser {
    const t: number[] = [], o: number[] = [], h: number[] = [], l: number[] = [], c: number[] = [], v: number[] = []; let cur = -Infinity;
    for (let i = 0; i < this.N; i++) {
      const shifted = this.T[i] - dayStartHourUtc * MS_H; const b = shifted - (((shifted % len) + len) % len) + dayStartHourUtc * MS_H;
      if (b !== cur) { cur = b; t.push(b); o.push(this.O[i]); h.push(this.H[i]); l.push(this.L[i]); c.push(this.C[i]); v.push(this.V[i]); }
      else { const k = t.length - 1; h[k] = Math.max(h[k], this.H[i]); l[k] = Math.min(l[k], this.L[i]); c[k] = this.C[i]; v[k] += this.V[i]; }
    }
    const s = new Ser(t.length, len, name); s.T = t; s.O = o; s.H = h; s.L = l; s.C = c; s.V = v; return s;
  }
  take(n: number): Ser { n = Math.max(0, Math.min(n, this.N)); const s = new Ser(n, this.Len, this.Name); s.T = this.T.slice(0, n); s.O = this.O.slice(0, n); s.H = this.H.slice(0, n); s.L = this.L.slice(0, n); s.C = this.C.slice(0, n); s.V = this.V.slice(0, n); return s; }
}

// ------------------------------------------------------------------ settings (playbook defaults)
export class Settings {
  AtrLen = 21; AdxLen = 14; RsiLen = 14; BbLen = 20; RocFast = 14; RocSlow = 50; VolLen = 20; SwingStrength = 2; PivotBars = 20; BbDev = 2.0;
  ScoreAdx = 25; ScoreSlopeBars = 5; ScoreRocBars = 3; ScoreGate = 3;
  AdxTrend = 20; ErTrend = 0.30; SepTrend = 0.5; ZTrend = 1.0;
  HighVolAtrRatio = 1.8; ExtendedAtr = 2.0; RegimeExtendedAtr = 3.0; ExtendedThi = 300;
  UseBreakout = true; UseBreakoutM15 = true; CompressionBars = 5; MaxEntryExtensionAtr = 0.5;
  UseContinuation = true; BreakoutMemoryBars = 40; PivotTouchAtr = 0.25;
  UseReversal = true; DivergenceLookback = 60; RetestBars = 8; ReversalProgressBars = 4; ReversalTargetR = 1.5;
  StopBufferAtr = 0.1; MaxStopAtr = 3.0; TrendTargetR = 2.0; MinNetRTrend = 1.5; MinNetRReversal = 1.0; MinScoreConfirm = 6.0;
  MaxSpreadUsd = 0.60; MaxSpreadVsMedian = 2.5; NewsBlackoutBeforeMin = 15; NewsBlackoutAfterMin = 15; SlippageUsd = 0.10;
  RiskPercentTrend = 0.25; RiskPercentReversal = 0.10; MaxOpenGoldRiskPercent = 0.25; DailyLossLimitPercent = 0.75; WeeklyLossLimitPercent = 2.0;
  MaxStoppedTradesPerDay = 3;
  RequireNewsCalendar = true; RequireDollarIndex = true; RequireSilver = true; RequireYields = true; MaxYieldAgeDays = 4;
  MaxSignalAgeBars = 1; LondonNewYorkOnly = true;
  clone(): Settings { return Object.assign(new Settings(), this); }
}

// ------------------------------------------------------------------ indicators
export interface Swing { Index: number; Confirm: number; Price: number; Rsi: number; Roc: number; Osc: number; High: boolean; }

function emaArr(x: number[], len: number) { const r = new Array(x.length).fill(0); if (x.length === 0) return r; const a = 2.0 / (len + 1); r[0] = x[0]; for (let i = 1; i < x.length; i++) r[i] = r[i - 1] + a * (x[i] - r[i - 1]); return r; }
function smaArr(x: number[], len: number) { const r = new Array(x.length).fill(0); let s = 0; for (let i = 0; i < x.length; i++) { s += x[i]; if (i >= len) s -= x[i - len]; r[i] = i >= len - 1 ? s / len : NaN; } return r; }
function rocArr(c: number[], len: number) { const r = new Array(c.length).fill(0); for (let i = 0; i < c.length; i++) r[i] = i >= len && c[i - len] > 0 ? 100.0 * (c[i] / c[i - len] - 1) : NaN; return r; }
function medianOf(x: number[], a: number, b: number) { const buf: number[] = []; for (let k = Math.max(0, a); k <= b; k++) if (!Number.isNaN(x[k])) buf.push(x[k]); if (buf.length === 0) return NaN; buf.sort((p, q) => p - q); const m = buf.length >> 1; return buf.length % 2 === 1 ? buf[m] : 0.5 * (buf[m - 1] + buf[m]); }
function rollingMedian(x: number[], len: number) {
  const r = new Array(x.length).fill(0); const buf: number[] = [];
  for (let i = 0; i < x.length; i++) {
    if (i < len) { r[i] = NaN; continue; }
    buf.length = 0; for (let k = i - len + 1; k <= i; k++) if (!Number.isNaN(x[k])) buf.push(x[k]);
    if (buf.length < Math.floor(len / 2)) { r[i] = NaN; continue; }
    buf.sort((p, q) => p - q); r[i] = buf[buf.length >> 1];
  }
  return r;
}

export class Ind {
  S: Ser; P: Settings;
  Osc!: number[]; BbWMed!: number[]; HiN!: number[]; LoN!: number[]; E20: number[]; E50: number[]; E100: number[]; E200: number[];
  Atr: number[]; Adx: number[]; Pdi: number[]; Mdi: number[]; Rsi: number[]; RocF: number[]; RocS: number[];
  BbMid!: number[]; BbUp!: number[]; BbLo!: number[]; BbW!: number[]; BbWPct!: number[]; Hv20: number[]; Hv50: number[]; Hv100: number[]; VolAvg: number[]; Er20: number[]; Er50: number[]; AtrMed: number[];
  Swings: Swing[] = [];
  constructor(s: Ser, p: Settings) {
    this.S = s; this.P = p; const n = s.N;
    this.E20 = emaArr(s.C, 20); this.E50 = emaArr(s.C, 50); this.E100 = emaArr(s.C, 100); this.E200 = emaArr(s.C, 200);
    this.Atr = new Array(n).fill(0); this.Adx = new Array(n).fill(0); this.Pdi = new Array(n).fill(0); this.Mdi = new Array(n).fill(0); this.Rsi = new Array(n).fill(0);
    this.wilder(p.AtrLen, p.AdxLen, p.RsiLen);
    this.RocF = rocArr(s.C, p.RocFast); this.RocS = rocArr(s.C, p.RocSlow);
    this.bollinger(p.BbLen, p.BbDev);
    this.Hv20 = this.hv(20); this.Hv50 = this.hv(50); this.Hv100 = this.hv(100);
    this.VolAvg = smaArr(s.V, p.VolLen); this.Er20 = this.er(20); this.Er50 = this.er(50);
    this.AtrMed = rollingMedian(this.Atr, 100);
    this.Osc = new Array(n); for (let i = 0; i < n; i++) this.Osc[i] = this.E20[i] - this.E50[i];
    this.BbWMed = new Array(n); for (let i = 0; i < n; i++) this.BbWMed[i] = i >= p.BbLen + 20 ? medianOf(this.BbW, i - 20, i - 1) : NaN;
    this.HiN = new Array(n); this.LoN = new Array(n);
    for (let i = 0; i < n; i++) {
      if (i < p.PivotBars) { this.HiN[i] = this.LoN[i] = NaN; continue; }
      let h = -Infinity, l = Infinity; for (let k = i - p.PivotBars; k <= i - 1; k++) { h = Math.max(h, s.H[k]); l = Math.min(l, s.L[k]); }
      this.HiN[i] = h; this.LoN[i] = l;
    }
    this.findSwings(p.SwingStrength);
  }
  private wilder(atrLen: number, adxLen: number, rsiLen: number) {
    const S = this.S, n = S.N; let atr = NaN, pdm = 0, mdm = 0, tr14 = 0, adx = NaN, up = 0, dn = 0, dxSum = 0, dxCount = 0, trs = 0;
    for (let i = 0; i < n; i++) {
      if (i === 0) { this.Atr[i] = this.Adx[i] = this.Pdi[i] = this.Mdi[i] = this.Rsi[i] = NaN; continue; }
      const tr = Math.max(S.H[i] - S.L[i], Math.max(Math.abs(S.H[i] - S.C[i - 1]), Math.abs(S.L[i] - S.C[i - 1])));
      const um = S.H[i] - S.H[i - 1], dm = S.L[i - 1] - S.L[i];
      const plus = um > dm && um > 0 ? um : 0, minus = dm > um && dm > 0 ? dm : 0;
      const ch = S.C[i] - S.C[i - 1], g = Math.max(ch, 0), l = Math.max(-ch, 0);
      if (i <= atrLen) { tr14 += tr; if (i === atrLen) atr = tr14 / atrLen; } else atr = (atr * (atrLen - 1) + tr) / atrLen;
      this.Atr[i] = i >= atrLen ? atr : NaN;
      if (i <= rsiLen) { up += g; dn += l; if (i === rsiLen) { up /= rsiLen; dn /= rsiLen; } }
      else { up = (up * (rsiLen - 1) + g) / rsiLen; dn = (dn * (rsiLen - 1) + l) / rsiLen; }
      this.Rsi[i] = i >= rsiLen ? (dn === 0 ? 100 : 100 - 100 / (1 + up / dn)) : NaN;
      if (i <= adxLen) { pdm += plus; mdm += minus; trs += tr; if (i < adxLen) { this.Pdi[i] = this.Mdi[i] = this.Adx[i] = NaN; continue; } }
      else { pdm = pdm - pdm / adxLen + plus; mdm = mdm - mdm / adxLen + minus; trs = trs - trs / adxLen + tr; }
      const pdi = trs > 0 ? 100 * pdm / trs : 0, mdi = trs > 0 ? 100 * mdm / trs : 0, dx = pdi + mdi > 0 ? 100 * Math.abs(pdi - mdi) / (pdi + mdi) : 0;
      this.Pdi[i] = pdi; this.Mdi[i] = mdi;
      if (dxCount < adxLen) { dxSum += dx; dxCount++; if (dxCount === adxLen) adx = dxSum / adxLen; this.Adx[i] = dxCount === adxLen ? adx : NaN; }
      else { adx = (adx * (adxLen - 1) + dx) / adxLen; this.Adx[i] = adx; }
    }
  }
  private bollinger(len: number, dev: number) {
    const S = this.S, n = S.N; this.BbMid = smaArr(S.C, len); this.BbUp = new Array(n); this.BbLo = new Array(n); this.BbW = new Array(n); this.BbWPct = new Array(n);
    for (let i = 0; i < n; i++) {
      if (i < len - 1) { this.BbUp[i] = this.BbLo[i] = this.BbW[i] = this.BbWPct[i] = NaN; continue; }
      const m = this.BbMid[i]; let ss = 0; for (let k = i - len + 1; k <= i; k++) ss += (S.C[k] - m) * (S.C[k] - m);
      const sd = Math.sqrt(ss / len); this.BbUp[i] = m + dev * sd; this.BbLo[i] = m - dev * sd; this.BbW[i] = m > 0 ? 2 * dev * sd / m : NaN;
    }
    for (let i = 0; i < n; i++) {
      if (i < len + 30) { this.BbWPct[i] = NaN; continue; }
      const from = Math.max(len - 1, i - 119); let cnt = 0, below = 0;
      for (let k = from; k <= i; k++) { if (Number.isNaN(this.BbW[k])) continue; cnt++; if (this.BbW[k] < this.BbW[i]) below++; }
      this.BbWPct[i] = cnt > 0 ? 100.0 * below / cnt : NaN;
    }
  }
  private hv(len: number) {
    const S = this.S, n = S.N, r = new Array(n).fill(0);
    for (let i = 0; i < n; i++) {
      if (i < len) { r[i] = NaN; continue; }
      let s = 0, ss = 0; for (let k = i - len + 1; k <= i; k++) { const x = Math.log(S.C[k] / S.C[k - 1]); s += x; ss += x * x; }
      const m = s / len; r[i] = Math.sqrt(Math.max(0, ss / len - m * m));
    }
    return r;
  }
  private er(len: number) {
    const S = this.S, n = S.N, r = new Array(n).fill(0);
    for (let i = 0; i < n; i++) {
      if (i < len) { r[i] = NaN; continue; }
      let path = 0; for (let k = i - len + 1; k <= i; k++) path += Math.abs(S.C[k] - S.C[k - 1]);
      r[i] = path > 0 ? Math.abs(S.C[i] - S.C[i - len]) / path : 0;
    }
    return r;
  }
  private findSwings(k: number) {
    const S = this.S;
    for (let i = k; i < S.N - k; i++) {
      let hi = true, lo = true;
      for (let j = 1; j <= k; j++) {
        if (!(S.H[i] > S.H[i - j] && S.H[i] >= S.H[i + j])) hi = false;
        if (!(S.L[i] < S.L[i - j] && S.L[i] <= S.L[i + j])) lo = false;
      }
      if (hi) this.Swings.push({ Index: i, Confirm: i + k, Price: S.H[i], Rsi: this.Rsi[i], Roc: this.RocF[i], Osc: this.Osc[i], High: true });
      if (lo) this.Swings.push({ Index: i, Confirm: i + k, Price: S.L[i], Rsi: this.Rsi[i], Roc: this.RocF[i], Osc: this.Osc[i], High: false });
    }
  }
  known(i: number, high: boolean, count: number): Swing[] {
    const r: Swing[] = [];
    for (let k = this.Swings.length - 1; k >= 0 && r.length < count; k--) { const s = this.Swings[k]; if (s.Confirm <= i && s.High === high) r.unshift(s); }
    return r;
  }
  get WarmBars() { return 220; }
  slope(x: number[], i: number, back: number) { return i >= back && this.Atr[i] > 0 ? (x[i] - x[i - back]) / this.Atr[i] : NaN; }
  score4(i: number, d: number): { score: number; align: boolean; text: string } {
    if (i < 120) return { score: 0, align: false, text: "" };
    const P = this.P;
    const align = d > 0 ? this.E20[i] > this.E50[i] && this.E50[i] > this.E100[i] : this.E20[i] < this.E50[i] && this.E50[i] < this.E100[i];
    const slope = d * (this.E50[i] - this.E50[i - P.ScoreSlopeBars]) > 0;
    const mom = d * this.RocF[i] > 0 && d * (this.RocF[i] - this.RocF[i - P.ScoreRocBars]) > 0;
    const str = this.Adx[i] >= P.ScoreAdx && d * (this.Pdi[i] - this.Mdi[i]) > 0;
    const text = (align ? "✓" : "✗") + " EMAs  " + (slope ? "✓" : "✗") + " slope  " + (mom ? "✓" : "✗") + " ROC  " + (str ? "✓" : "✗") + " ADX " + this.Adx[i].toFixed(0);
    return { score: (align ? 1 : 0) + (slope ? 1 : 0) + (mom ? 1 : 0) + (str ? 1 : 0), align, text };
  }
  compressionRun(i: number) { let n = 0; for (let k = i; k >= 0 && ok(this.BbWMed[k]) && this.BbW[k] < this.BbWMed[k]; k--) n++; return n; }
}

// ------------------------------------------------------------------ market structure
export class Structure {
  State = 0; H1: Swing | null = null; H2: Swing | null = null; L1: Swing | null = null; L2: Swing | null = null; BrokeUp = false; BrokeDown = false; Text = "";
  static at(x: Ind, i: number): Structure {
    const s = new Structure(); const hs = x.known(i, true, 2), ls = x.known(i, false, 2);
    if (hs.length === 2) { s.H1 = hs[0]; s.H2 = hs[1]; } else if (hs.length === 1) s.H2 = hs[0];
    if (ls.length === 2) { s.L1 = ls[0]; s.L2 = ls[1]; } else if (ls.length === 1) s.L2 = ls[0];
    if (s.H1 && s.L1 && s.H2 && s.L2) {
      const hh = s.H2.Price > s.H1.Price, hl = s.L2.Price > s.L1.Price, lh = s.H2.Price < s.H1.Price, ll = s.L2.Price < s.L1.Price;
      s.State = hh && hl ? 1 : lh && ll ? -1 : 0;
      s.Text = (hh ? "higher high" : "lower high") + " and " + (hl ? "higher low" : "lower low");
    } else s.Text = "not enough swings yet";
    for (let k = Math.max(1, i - 2); k <= i; k++) {
      if (s.H2 && x.S.C[k] > s.H2.Price && x.S.C[k - 1] <= s.H2.Price) s.BrokeUp = true;
      if (s.L2 && x.S.C[k] < s.L2.Price && x.S.C[k - 1] >= s.L2.Price) s.BrokeDown = true;
    }
    if (s.L2 && x.S.C[i] < s.L2.Price && s.State === 1) { s.State = 0; s.Text += ", but price just closed below the last higher low"; }
    if (s.H2 && x.S.C[i] > s.H2.Price && s.State === -1) { s.State = 0; s.Text += ", but price just closed above the last lower high"; }
    return s;
  }
}

// ------------------------------------------------------------------ Trend Health Index (original TIMID-style model)
export class TrendHealth {
  St = NaN; Lt = NaN; Index = NaN; Class = "unknown"; StParts: string[] = []; LtParts: string[] = [];
  get InSync() { return this.St > 0 && this.Lt > 0; }
  static ratio(x: Ind, i: number, erLen: number, sepFast: number, sepSlow: number, p: Settings, parts: string[]): number {
    if (i < 60 || !ok(x.Atr[i]) || x.Atr[i] <= 0) return NaN;
    const adx = x.Adx[i], er = erLen === 20 ? x.Er20[i] : x.Er50[i];
    const fast = sepFast === 20 ? x.E20[i] : sepFast === 50 ? x.E50[i] : x.E100[i], slow = sepSlow === 50 ? x.E50[i] : sepSlow === 100 ? x.E100[i] : x.E200[i];
    const sep = Math.abs(fast - slow) / x.Atr[i]; const n = erLen; const hv = erLen === 20 ? x.Hv20[i] : x.Hv50[i];
    const z = i >= n && hv > 0 ? Math.abs(Math.log(x.S.C[i] / x.S.C[i - n])) / (hv * Math.sqrt(n)) : NaN;
    const a = clip((adx - p.AdxTrend) / 20), b = clip((er - p.ErTrend) / 0.30), c = clip((sep - p.SepTrend) / 1.5), d = clip((z - p.ZTrend) / 1.5);
    parts.push("ADX " + adx.toFixed(0), "efficiency " + er.toFixed(2), "EMA gap " + sep.toFixed(1) + " ATR", "move " + (ok(z) ? z.toFixed(1) : "n/a") + "x normal");
    return mean([a, b, c, d]);
  }
  static at(st: Ind, i: number, lt: Ind, j: number, p: Settings): TrendHealth {
    const t = new TrendHealth();
    t.St = TrendHealth.ratio(st, i, 20, 20, 50, p, t.StParts); t.Lt = j >= 0 ? TrendHealth.ratio(lt, j, 50, 50, 100, p, t.LtParts) : NaN;
    t.Index = ok(t.St) && ok(t.Lt) ? roundEven(200 * (t.St + t.Lt)) : NaN;
    t.Class = !ok(t.Index) ? "unknown" : t.Index < 0 ? "No trend" : t.Index < 100 ? "Emerging trend" : t.Index <= p.ExtendedThi ? "Dominant trend" : "Extended trend";
    return t;
  }
}

// ------------------------------------------------------------------ direction
export const Direction = {
  of(x: Ind, i: number, s: Structure): number {
    if (i < 120) return NaN;
    const ema = x.E20[i] > x.E50[i] && x.E50[i] > x.E100[i] ? 1 : x.E20[i] < x.E50[i] && x.E50[i] < x.E100[i] ? -1 : 0.5 * Math.sign(x.E20[i] - x.E50[i]);
    const px = clip((x.S.C[i] - x.E50[i]) / (x.Atr[i] * 1.5)); const dmi = clip((x.Pdi[i] - x.Mdi[i]) / 15);
    return 0.35 * ema + 0.2 * px + 0.3 * s.State + 0.15 * dmi;
  },
  sign(d: number, th = 0.3) { return !ok(d) ? 0 : d >= th ? 1 : d <= -th ? -1 : 0; },
  arrow(d: number) { return d > 0 ? "▲" : d < 0 ? "▼" : "◆"; },
  word(d: number) { return d > 0 ? "up" : d < 0 ? "down" : "sideways"; },
  ladder(d: Ind, j: number) { return j < 200 ? 0 : d.E50[j] > d.E100[j] && d.E100[j] > d.E200[j] ? 1 : d.E50[j] < d.E100[j] && d.E100[j] < d.E200[j] ? -1 : 0; },
};

export class Divergence {
  Dir = 0; Text = "";
  static at(x: Ind, i: number, p: Settings): Divergence {
    const d = new Divergence(); const hs = x.known(i, true, 2), ls = x.known(i, false, 2); let hiIdx = -1;
    if (hs.length === 2 && i - hs[1].Index <= p.DivergenceLookback && hs[1].Price > hs[0].Price && (hs[1].Roc < hs[0].Roc || hs[1].Osc < hs[0].Osc))
    { d.Dir = -1; hiIdx = hs[1].Index; d.Text = `bearish divergence: higher high ${hs[1].Price.toFixed(2)} but weaker momentum (ROC ${hs[1].Roc.toFixed(2)}% vs ${hs[0].Roc.toFixed(2)}%)`; }
    if (ls.length === 2 && i - ls[1].Index <= p.DivergenceLookback && ls[1].Price < ls[0].Price && (ls[1].Roc > ls[0].Roc || ls[1].Osc > ls[0].Osc) && ls[1].Index > hiIdx)
    { d.Dir = 1; d.Text = `bullish divergence: lower low ${ls[1].Price.toFixed(2)} but stronger momentum (ROC ${ls[1].Roc.toFixed(2)}% vs ${ls[0].Roc.toFixed(2)}%)`; }
    return d;
  }
}

// ------------------------------------------------------------------ regime
export enum Regime { Unknown, Directionless, EmergingBull, EstablishedBull, EmergingBear, EstablishedBear, Extended, PotentialReversal, HighVolatility }
export const RegimeName: Record<number, string> = {
  [Regime.Directionless]: "Directionless / ranging", [Regime.EmergingBull]: "Emerging bullish trend", [Regime.EstablishedBull]: "Established bullish trend",
  [Regime.EmergingBear]: "Emerging bearish trend", [Regime.EstablishedBear]: "Established bearish trend", [Regime.Extended]: "Extended / overextended trend",
  [Regime.PotentialReversal]: "Potential reversal", [Regime.HighVolatility]: "High volatility / news-driven", [Regime.Unknown]: "Not enough data",
};
export class RegimeInfo {
  R = Regime.Unknown; Dir = 0; Text = ""; Why = "";
  static at(x: Ind, i: number, th: TrendHealth, dir: number, s: Structure, dv: Divergence, newsWindow: boolean, p: Settings): RegimeInfo {
    const r = new RegimeInfo(); const d = Direction.sign(dir); r.Dir = d;
    if (i < x.WarmBars || !ok(th.Index)) { r.R = Regime.Unknown; r.Why = "not enough history loaded"; r.Text = RegimeName[r.R]; return r; }
    const atrRatio = ok(x.AtrMed[i]) && x.AtrMed[i] > 0 ? x.Atr[i] / x.AtrMed[i] : 1;
    let bigBar = 0; for (let k = i - 2; k <= i; k++) bigBar = Math.max(bigBar, (x.S.H[k] - x.S.L[k]) / x.Atr[i]);
    const ext = (x.S.C[i] - x.E50[i]) / x.Atr[i];
    if (newsWindow || atrRatio >= p.HighVolAtrRatio || bigBar >= 3.0) { r.R = Regime.HighVolatility; r.Why = newsWindow ? "high-impact US news window" : `volatility ${atrRatio.toFixed(1)}x normal${bigBar >= 3 ? ", a bar 3x the normal range" : ""}`; }
    else if (dv.Dir !== 0 && d === -dv.Dir && (dv.Dir > 0 ? s.BrokeUp : s.BrokeDown)) { r.R = Regime.PotentialReversal; r.Why = dv.Text + " and the latest swing was broken"; }
    else if (th.Index > p.ExtendedThi || Math.abs(ext) >= p.RegimeExtendedAtr) { r.R = Regime.Extended; r.Why = `price ${ext.toFixed(1)} ATR from its 50 EMA, trend health ${th.Index.toFixed(0)}`; }
    else if (th.Index < 0 || d === 0) { r.R = Regime.Directionless; r.Why = th.Index < 0 ? `trend health ${th.Index.toFixed(0)} (below 0 = no trend)` : "trend measures and direction disagree"; }
    else if (th.Index >= 100 && th.InSync) { r.R = d > 0 ? Regime.EstablishedBull : Regime.EstablishedBear; r.Why = `trend health ${th.Index.toFixed(0)}, short- and long-term both trending`; }
    else { r.R = d > 0 ? Regime.EmergingBull : Regime.EmergingBear; r.Why = `trend health ${th.Index.toFixed(0)}${th.InSync ? "" : " (short- and long-term not yet in sync)"}`; }
    r.Text = RegimeName[r.R]; return r;
  }
}

// ------------------------------------------------------------------ sessions (SAST = UTC+2, no DST; UK/US DST computed)
export const Sessions = {
  toSast(utc: number) { return utc + 2 * MS_H; },
  sastDay(utc: number) { return dayOf(utc + 2 * MS_H); },
  lastSunday(y: number, m: number) { let d = new Date(Date.UTC(y, m, 0)); while (d.getUTCDay() !== 0) d = new Date(d.getTime() - MS_D); return d.getTime(); },
  nthSunday(y: number, m: number, n: number) { let d = new Date(Date.UTC(y, m - 1, 1)); while (d.getUTCDay() !== 0) d = new Date(d.getTime() + MS_D); return d.getTime() + 7 * (n - 1) * MS_D; },
  ukDst(utc: number) { const y = new Date(utc).getUTCFullYear(); return utc >= Sessions.lastSunday(y, 3) + MS_H && utc < Sessions.lastSunday(y, 10) + MS_H; },
  usDst(utc: number) { const y = new Date(utc).getUTCFullYear(); return utc >= Sessions.nthSunday(y, 3, 2) + 7 * MS_H && utc < Sessions.nthSunday(y, 11, 1) + 6 * MS_H; },
  londonOffset(utc: number) { return Sessions.ukDst(utc) ? 1 : 0; },
  newYorkOffset(utc: number) { return Sessions.usDst(utc) ? -4 : -5; },
  of(utc: number) {
    const dt = new Date(utc); const h = dt.getUTCHours() + dt.getUTCMinutes() / 60;
    const ldn = h + Sessions.londonOffset(utc); let ny = h + Sessions.newYorkOffset(utc); if (ny < 0) ny += 24;
    const inL = ldn >= 8 && ldn < 16.5, inN = ny >= 8 && ny < 17;
    if (inL && inN) return "London/New York"; if (inL) return "London"; if (inN) return "New York";
    if (h >= 0 && h < 7) return "Asia"; return "Quiet hours";
  },
  table(utc: number) {
    const day = dayOf(utc); const f = (localHour: number, off: number) => hhmm(Sessions.toSast(day + (localHour - off) * MS_H));
    const lo = Sessions.londonOffset(utc), no = Sessions.newYorkOffset(utc);
    return `Asia 02:00-09:00 · London ${f(8, lo)}-${f(16.5, lo)} · New York ${f(8, no)}-${f(17, no)} · COMEX ${f(8 + 20 / 60, no)}-${f(13.5, no)} (SAST)`;
  },
};
export function hhmm(ms: number) { const d = new Date(ms); return String(d.getUTCHours()).padStart(2, "0") + ":" + String(d.getUTCMinutes()).padStart(2, "0"); }

// ------------------------------------------------------------------ levels
export class Levels {
  PrevDayHigh = NaN; PrevDayLow = NaN; AsiaHigh = NaN; AsiaLow = NaN; LondonHigh = NaN; LondonLow = NaN; Resistance: number[] = []; Support: number[] = [];
  static at(x: Ind, i: number, d1: Ser, dj: number): Levels {
    const L = new Levels(); const px = x.S.C[i], atr = x.Atr[i];
    if (dj >= 0) { L.PrevDayHigh = d1.H[dj]; L.PrevDayLow = d1.L[dj]; }
    const day = Sessions.sastDay(x.S.T[i]);
    for (let k = i; k >= 0 && Sessions.sastDay(x.S.T[k]) === day; k--) {
      const sess = Sessions.of(x.S.T[k]);
      if (sess === "Asia") { L.AsiaHigh = Number.isNaN(L.AsiaHigh) ? x.S.H[k] : Math.max(L.AsiaHigh, x.S.H[k]); L.AsiaLow = Number.isNaN(L.AsiaLow) ? x.S.L[k] : Math.min(L.AsiaLow, x.S.L[k]); }
      if (sess === "London" || sess === "London/New York") { L.LondonHigh = Number.isNaN(L.LondonHigh) ? x.S.H[k] : Math.max(L.LondonHigh, x.S.H[k]); L.LondonLow = Number.isNaN(L.LondonLow) ? x.S.L[k] : Math.min(L.LondonLow, x.S.L[k]); }
    }
    const sw = x.Swings.filter(s => s.Confirm <= i && i - s.Index <= 400).map(s => s.Price).sort((a, b) => a - b);
    const clusters: number[][] = [];
    for (const v of sw) { if (clusters.length > 0 && v - clusters[clusters.length - 1][clusters[clusters.length - 1].length - 1] <= 0.5 * atr) clusters[clusters.length - 1].push(v); else clusters.push([v]); }
    for (const c of clusters.filter(c => c.length >= 2)) { const lv = c.reduce((s, v) => s + v, 0) / c.length; if (lv > px) L.Resistance.push(lv); else L.Support.push(lv); }
    for (const v of [L.PrevDayHigh, L.PrevDayLow]) if (ok(v)) { if (v > px) L.Resistance.push(v); else L.Support.push(v); }
    L.Resistance.sort((a, b) => a - b); L.Support.sort((a, b) => b - a);
    return L;
  }
  nextAbove(p: number) { const r = this.Resistance.filter(v => v > p); return r.length > 0 ? Math.min(...r) : NaN; }
  nextBelow(p: number) { const s = this.Support.filter(v => v < p); return s.length > 0 ? Math.max(...s) : NaN; }
}

// ------------------------------------------------------------------ strategies
export enum SetupState { None, Developing, Confirmed }
export interface Check { Name: string; Pass: boolean; Critical: boolean; Text: string; }
const chk = (Name: string, Pass: boolean, Critical: boolean, Text: string): Check => ({ Name, Pass, Critical, Text });
export class Setup {
  Code = ""; Strategy = ""; Tf = Tf.M15; Dir = 0; State = SetupState.None;
  Entry = 0; MaxEntry = 0; Stop = 0; Target = 0; T1 = 0; Atr = 0; NetR = NaN; CostPerOz = 0; Index = 0; BarTime = 0; ProgressBars = 0;
  Checks: Check[] = []; Invalidation: string[] = []; Confirmation = ""; Waiting: string | null = null; Exit = ""; Level = "";
  get Reversal() { return this.Code === "C"; }
  get Risk() { return Math.abs(this.Entry - this.Stop); }
  get Side() { return this.Dir > 0 ? "BUY" : "SELL"; }
  get CriticalPass() { return this.Checks.filter(c => c.Critical).every(c => c.Pass); }
  get Failed() { return this.Checks.filter(c => !c.Pass); }
}
export class Ctx {
  Tf = Tf.M15; X!: Ind; I = 0; Up!: Ind; Ju = -1; Back!: Ind; Jb = -1; D1!: Ind; Jd = -1; P!: Settings;
  Th!: TrendHealth; S!: Structure; Dv!: Divergence; Rg!: RegimeInfo; Lv!: Levels; Dir = NaN; UpDir = NaN; Ladder = 0; CostPerOz = 0;
  get Atr() { return this.X.Atr[this.I]; }
  get TfName() { return this.Tf === Tf.M15 ? "15-minute" : "1-hour"; }
  get UpName() { return this.Tf === Tf.M15 ? "1-hour" : "4-hour"; }
  get BackName() { return this.Tf === Tf.M15 ? "4-hour and daily" : "daily"; }
}
export class Gate {
  ScoreX = 0; ScoreUp = 0; AlignX = false; AlignUp = false; Pass = false; BackOk = false; TextX = ""; TextUp = ""; Why = "";
  static for(c: Ctx, d: number): Gate {
    const g = new Gate(); const a = c.X.score4(c.I, d); g.ScoreX = a.score; g.AlignX = a.align; g.TextX = a.text;
    if (c.Ju >= 0) { const u = c.Up.score4(c.Ju, d); g.ScoreUp = u.score; g.AlignUp = u.align; g.TextUp = u.text; } else { g.ScoreUp = 0; g.AlignUp = false; g.TextUp = "no data"; }
    const alignOk = c.Tf === Tf.M15 ? g.AlignUp : g.AlignUp && g.AlignX;
    g.Pass = g.ScoreX >= c.P.ScoreGate && g.ScoreUp >= c.P.ScoreGate && alignOk;
    g.BackOk = !Gate.opposes(c.Back, c.Jb, d) && !Gate.opposes(c.D1, c.Jd, d, true);
    g.Why = `${c.UpName} score ${g.ScoreUp}/4, ${c.TfName} score ${g.ScoreX}/4${alignOk ? "" : " - " + (c.Tf === Tf.M15 ? "1-hour" : "4-hour and 1-hour") + " EMAs 20/50/100 not stacked " + Direction.word(d)}`;
    return g;
  }
  static opposes(x: Ind, j: number, d: number, daily = false) {
    if (!x || j < 120) return false;
    const stackAgainst = daily ? Direction.ladder(x, j) === -d : (d > 0 ? x.E20[j] < x.E50[j] && x.E50[j] < x.E100[j] : x.E20[j] > x.E50[j] && x.E50[j] > x.E100[j]);
    return stackAgainst && d * (x.S.C[j] - x.E50[j]) < 0;
  }
}

export const Strategies = {
  netR(entry: number, stop: number, target: number, cost: number) { const risk = Math.abs(entry - stop) + cost, reward = Math.abs(target - entry) - cost; return risk > 0 ? reward / risk : NaN; },
  common(s: Setup, c: Ctx, g: Gate, needGate: boolean) {
    if (needGate) s.Checks.push(chk("Trend score gate", g.Pass, true, g.Why));
    s.Checks.push(chk("Backdrop", g.BackOk, true, "the " + c.BackName + " trend " + (g.BackOk ? "does not oppose it" : "opposes it")));
  },
  finish(s: Setup, c: Ctx, minNetR: number) {
    s.CostPerOz = c.CostPerOz; s.Atr = c.Atr; s.NetR = Strategies.netR(s.Entry, s.Stop, s.Target, c.CostPerOz);
    const sizeOk = s.Risk <= c.P.MaxStopAtr * c.Atr + 1e-9;
    s.Checks.push(chk("Stop size", sizeOk, true, sizeOk ? `stop ${f2(s.Risk)} away (${(s.Risk / c.Atr).toFixed(1)} ATR)` : `stop would be ${(s.Risk / c.Atr).toFixed(1)} ATR away - too wide, pass`));
    const rr = ok(s.NetR) && s.NetR >= minNetR;
    s.Checks.push(chk("Reward after costs", rr, true, `${ok(s.NetR) ? s.NetR.toFixed(2) : "n/a"} R net of about $${c.CostPerOz.toFixed(2)}/oz costs (need ${minNetR.toFixed(1)})`));
    s.MaxEntry = s.Entry + s.Dir * c.P.MaxEntryExtensionAtr * c.Atr;
  },

  breakout(c: Ctx, d: number): Setup {
    const x = c.X, i = c.I, p = c.P; const s = new Setup(); Object.assign(s, { Code: "A", Strategy: "Momentum breakout", Tf: c.Tf, Dir: d, Index: i, BarTime: x.S.T[i] });
    if (i < 150 || !ok(x.HiN[i])) return s;
    const g = Gate.for(c, d); Strategies.common(s, c, g, true);
    const run = x.compressionRun(i - 1), pivot = d > 0 ? x.HiN[i] : x.LoN[i]; s.Level = f2(pivot);
    s.Checks.push(chk("Compression", run >= p.CompressionBars, true, `Bollinger width below its 20-bar median for ${run} bars before the signal (need ${p.CompressionBars})`));
    const close = d > 0 ? x.S.C[i] > pivot : x.S.C[i] < pivot;
    s.Checks.push(chk("Close beyond the 20-bar " + (d > 0 ? "high" : "low"), close, true, close ? `closed at ${f2(x.S.C[i])} beyond ${f2(pivot)}` : `needs a completed ${c.TfName} close ${d > 0 ? "above" : "below"} ${f2(pivot)} (a wick does not count)`));
    const roc = d * x.RocF[i] > 0; s.Checks.push(chk("ROC supports", roc, true, "ROC(14) " + sgn(x.RocF[i]) + "%"));
    const widen = x.BbW[i] > x.BbW[i - 1]; s.Checks.push(chk("Band width expanding", widen, true, widen ? "Bollinger width grew on the signal bar" : "band width did not expand"));
    const sw = d > 0 ? c.S.L2 : c.S.H2; const baseLvl = sw && d * (x.S.C[i] - sw.Price) > 0 ? sw.Price : (d > 0 ? x.LoN[i] : x.HiN[i]);
    const band = d > 0 ? x.BbLo[i] : x.BbUp[i], raw = d > 0 ? Math.min(baseLvl, band) : Math.max(baseLvl, band);
    s.Entry = x.S.C[i]; s.Stop = raw - d * p.StopBufferAtr * c.Atr; s.Target = s.Entry + d * p.TrendTargetR * s.Risk; s.T1 = s.Entry + d * s.Risk;
    Strategies.finish(s, c, p.MinNetRTrend);
    s.Confirmation = `a completed ${c.TfName} close ${d > 0 ? "above" : "below"} ${f2(pivot)} with ROC(14) ${d > 0 ? "positive" : "negative"} and the bands widening`;
    s.Invalidation.push(`price runs more than 0.5 ATR past the signal close (beyond ${f2(s.MaxEntry)}) - then wait for the pullback (setup B)`);
    s.Invalidation.push(`a close back ${d > 0 ? "below" : "above"} ${f2(pivot)} before entry`);
    s.Invalidation.push("the stop " + f2(s.Stop));
    s.Exit = `hard stop ${f2(s.Stop)}, target ${f2(s.Target)} (2x the stop distance), otherwise close at the end of the New York session`;
    const armed = g.Pass && g.BackOk && run >= p.CompressionBars - 1 && !close;
    s.State = s.CriticalPass ? SetupState.Confirmed : armed && Math.abs(x.S.C[i] - pivot) <= 1.0 * c.Atr ? SetupState.Developing : SetupState.None;
    s.Waiting = s.State === SetupState.Developing ? `gold is coiling ${d > 0 ? "under" : "above"} ${f2(pivot)}; waiting for ${s.Confirmation}` : null;
    return s;
  },

  continuation(c: Ctx, d: number): Setup {
    const x = c.X, i = c.I, p = c.P; const s = new Setup(); Object.assign(s, { Code: "B", Strategy: "Trend continuation (first pullback)", Tf: c.Tf, Dir: d, Index: i, BarTime: x.S.T[i] });
    if (i < 150) return s;
    const g = Gate.for(c, d); Strategies.common(s, c, g, true);
    let k = -1; for (let b = i - 1; b >= Math.max(21, i - p.BreakoutMemoryBars); b--) if (d > 0 ? x.S.C[b] > x.HiN[b] && x.S.C[b - 1] <= x.HiN[b - 1] : x.S.C[b] < x.LoN[b] && x.S.C[b - 1] >= x.LoN[b - 1]) { k = b; break; }
    s.Checks.push(chk("A breakout already happened", k >= 0, true, k >= 0 ? `breakout ${i - k} bars ago through ${f2(d > 0 ? x.HiN[k] : x.LoN[k])}` : `no breakout in the last ${p.BreakoutMemoryBars} bars`));
    if (k < 0) { s.State = SetupState.None; return s; }
    const pivot = d > 0 ? x.HiN[k] : x.LoN[k];
    const guard = d > 0 ? x.known(k, false, 1) : x.known(k, true, 1); const guardLvl = guard.length > 0 ? guard[0].Price : NaN;
    let broken = false; for (let b = k + 1; b <= i; b++) if ((ok(guardLvl) && d * (x.S.C[b] - guardLvl) < 0) || d * (x.S.C[b] - x.E100[b]) < 0) broken = true;
    s.Checks.push(chk("Structure intact", !broken, true, broken ? "structure broke before a reclaim - cancelled" : "the breakout structure still holds"));
    let t = -1, lvlName = "", lvl = NaN;
    for (let b = k + 1; b <= i - 1; b++) {
      const pv = d > 0 ? x.S.L[b] <= pivot + p.PivotTouchAtr * x.Atr[b] : x.S.H[b] >= pivot - p.PivotTouchAtr * x.Atr[b];
      const ema = d > 0 ? x.S.L[b] <= x.E20[b] : x.S.H[b] >= x.E20[b];
      if (pv || ema) { t = b; lvlName = pv ? "the old breakout pivot " + f2(pivot) : "the EMA 20/50 zone"; lvl = pv ? pivot : NaN; break; }
    }
    s.Checks.push(chk("Pullback tested the level", t >= 0, true, t >= 0 ? "pulled back to " + lvlName : "no pullback to the pivot or EMA 20/50 yet"));
    const reclaim = ok(lvl) ? lvl : x.E20[i];
    let first = true;
    if (t >= 0) for (let b = t + 1; b <= i - 1; b++) if (d * (x.S.C[b] - (ok(lvl) ? lvl : x.E20[b])) > 0 && d * (x.S.C[b] - x.E20[b]) > 0) first = false;
    const closeBack = t >= 0 && d * (x.S.C[i] - reclaim) > 0 && d * (x.S.C[i] - x.E20[i]) > 0;
    const rocUp = d * (x.RocF[i] - x.RocF[i - 1]) > 0;
    s.Checks.push(chk("Reclaim close", closeBack && first, true, !first ? "the first reclaim already happened - not the first pullback any more" : closeBack ? `closed back ${d > 0 ? "above" : "below"} ${f2(reclaim)} and the EMA 20` : `needs a completed close back ${d > 0 ? "above" : "below"} ${f2(Math.max(d * reclaim, d * x.E20[i]) * d)} and the EMA 20`));
    s.Checks.push(chk("Short-term ROC turns", rocUp, true, "ROC(14) " + (rocUp ? "turned " + Direction.word(d) : "has not turned " + Direction.word(d) + " yet")));
    let ext = d > 0 ? Infinity : -Infinity; for (let b = Math.max(k, (t >= 0 ? t : i) - 3); b <= i; b++) ext = d > 0 ? Math.min(ext, x.S.L[b]) : Math.max(ext, x.S.H[b]);
    const band = d > 0 ? x.BbLo[i] : x.BbUp[i], raw = d > 0 ? Math.min(ext, band) : Math.max(ext, band);
    s.Level = f2(reclaim);
    s.Entry = x.S.C[i]; s.Stop = raw - d * p.StopBufferAtr * c.Atr; s.Target = s.Entry + d * p.TrendTargetR * s.Risk; s.T1 = s.Entry + d * s.Risk;
    Strategies.finish(s, c, p.MinNetRTrend);
    s.Confirmation = `after the pullback, a completed close back ${d > 0 ? "above" : "below"} ${f2(reclaim)} and the EMA 20 with ROC(14) turning ${Direction.word(d)}`;
    s.Invalidation.push(`a close ${d > 0 ? "below" : "above"} ${ok(guardLvl) ? f2(guardLvl) : "the EMA 100"} (structure break) - cancel`);
    s.Invalidation.push("the stop " + f2(s.Stop));
    s.Exit = `hard stop ${f2(s.Stop)}, target ${f2(s.Target)} (2x the stop distance), otherwise close at the end of the New York session. Never loosen the stop.`;
    const armed = g.Pass && g.BackOk && !broken && t >= 0 && first;
    s.State = s.CriticalPass ? SetupState.Confirmed : armed ? SetupState.Developing : SetupState.None;
    s.Waiting = s.State === SetupState.Developing ? `first pullback in progress at ${lvlName}; waiting for ${s.Confirmation}` : null;
    return s;
  },

  reversal(c: Ctx, d: number): Setup {
    const x = c.X, i = c.I, p = c.P; const s = new Setup(); Object.assign(s, { Code: "C", Strategy: "Trend reversal (exhaustion)", Tf: c.Tf, Dir: d, Index: i, BarTime: x.S.T[i], ProgressBars: p.ReversalProgressBars });
    if (i < 150 || c.Ju < 130) return s;
    const od = -d; let maxExt = 0, aligned = false;
    for (let j = Math.max(0, c.Ju - 12); j <= c.Ju; j++) {
      maxExt = Math.max(maxExt, od * ((od > 0 ? c.Up.S.H[j] : c.Up.S.L[j]) - c.Up.E50[j]) / c.Up.Atr[j]);
      if (od > 0 ? c.Up.E20[j] > c.Up.E50[j] && c.Up.E50[j] > c.Up.E100[j] : c.Up.E20[j] < c.Up.E50[j] && c.Up.E50[j] < c.Up.E100[j]) aligned = true;
    }
    const extended = aligned && maxExt >= p.ExtendedAtr;
    s.Checks.push(chk("Extended " + c.UpName + " trend", extended, true, aligned ? `${c.UpName} ${od > 0 ? "up" : "down"}trend stretched ${maxExt.toFixed(1)} ATR from its EMA 50 (need ${p.ExtendedAtr.toFixed(1)})` : `no established ${c.UpName} ${od > 0 ? "up" : "down"}trend to reverse`));
    const ex = x.known(i, od > 0, 2); let div = false, divTxt = "no divergence between the last two swing " + (od > 0 ? "highs" : "lows");
    if (ex.length === 2 && i - ex[1].Index <= p.DivergenceLookback && od * (ex[1].Price - ex[0].Price) > 0) {
      const rocDiv = od * (ex[1].Roc - ex[0].Roc) < 0, oscDiv = od * (ex[1].Osc - ex[0].Osc) < 0;
      if (rocDiv || oscDiv) { div = true; divTxt = `${od > 0 ? "higher high" : "lower low"} at ${f2(ex[1].Price)} but ${rocDiv && oscDiv ? "ROC(14) and EMA20-50 both" : rocDiv ? "ROC(14)" : "EMA20-50 oscillator"} weaker`; }
    }
    s.Checks.push(chk("Momentum divergence", div, true, divTxt));
    let neck: Swing | null = null; if (ex.length === 2) { const cand = x.known(i, od < 0, 3).filter(z => z.Index > ex[0].Index); if (cand.length > 0) neck = cand[cand.length - 1]; }
    let brk = -1; if (neck) for (let b = Math.max(neck.Confirm, i - p.RetestBars - 6); b <= i; b++) if (d * (x.S.C[b] - neck.Price) > 0 && d * (x.S.C[b - 1] - neck.Price) <= 0) brk = b;
    s.Checks.push(chk("Neckline break", brk >= 0, true, !neck ? "no neckline yet" : brk >= 0 ? `closed ${d > 0 ? "above" : "below"} the neckline ${f2(neck.Price)}` : `needs a completed close ${d > 0 ? "above" : "below"} ${f2(neck.Price)}`));
    let retest = false, retestExt = NaN;
    if (neck && brk >= 0 && brk < i && i - brk <= p.RetestBars) {
      let earlier = false;
      for (let b = brk + 1; b < i; b++) if (d > 0 ? x.S.L[b] <= neck.Price + 0.1 * x.Atr[b] && x.S.C[b] > neck.Price : x.S.H[b] >= neck.Price - 0.1 * x.Atr[b] && x.S.C[b] < neck.Price) earlier = true;
      const tested = d > 0 ? x.S.L[i] <= neck.Price + 0.1 * c.Atr : x.S.H[i] >= neck.Price - 0.1 * c.Atr;
      retest = !earlier && tested && d * (x.S.C[i] - neck.Price) > 0;
      retestExt = d > 0 ? x.S.L[i] : x.S.H[i];
    }
    s.Checks.push(chk("Retest fails", retest, true, retest && neck ? `the retest of ${f2(neck.Price)} failed and closed back ${d > 0 ? "above" : "below"}` : brk >= 0 && neck ? `waiting for a retest of ${f2(neck.Price)} that closes back ${d > 0 ? "above" : "below"} it (no retest within ${p.RetestBars} bars = pass)` : "comes after the neckline break"));
    const widen = brk >= 1 && x.BbW[i] > x.BbW[brk - 1];
    s.Checks.push(chk("Volatility widening", widen, true, widen ? "band width wider than before the break" : "band width has not widened"));
    let rej = false;
    for (let b = Math.max(1, i - 12); b <= i; b++) { const r = x.S.H[b] - x.S.L[b]; if (r > 0 && (od > 0 ? x.S.H[b] - Math.max(x.S.O[b], x.S.C[b]) : Math.min(x.S.O[b], x.S.C[b]) - x.S.L[b]) >= 0.5 * r) rej = true; }
    s.Checks.push(chk("Rejection candle", rej, false, rej ? `a long ${od > 0 ? "upper" : "lower"} wick at the extreme` : "no clear rejection candle (optional)"));
    const band = d > 0 ? x.BbLo[i] : x.BbUp[i];
    const rawStop = ok(retestExt) ? (d > 0 ? Math.min(retestExt, band) : Math.max(retestExt, band)) : band;
    s.Entry = x.S.C[i]; s.Stop = rawStop - d * p.StopBufferAtr * c.Atr;
    const tR = s.Entry + d * p.ReversalTargetR * s.Risk, lvlT = d > 0 ? c.Lv.nextAbove(s.Entry + 0.2 * c.Atr) : c.Lv.nextBelow(s.Entry - 0.2 * c.Atr);
    s.Target = ok(lvlT) && d * (lvlT - tR) < 0 ? lvlT : tR; s.T1 = s.Entry + d * s.Risk; s.Level = neck ? f2(neck.Price) : "-";
    Strategies.finish(s, c, p.MinNetRReversal);
    s.Confirmation = `a close through the neckline, then a retest that closes back ${d > 0 ? "above" : "below"} it with widening volatility`;
    s.Invalidation.push(`price closes back ${d > 0 ? "below" : "above"} ${neck ? f2(neck.Price) : "the neckline"}`);
    s.Invalidation.push(`no progress within ${p.ReversalProgressBars} bars after entry - close it`);
    s.Exit = `hard stop ${f2(s.Stop)}, target ${f2(s.Target)} (nearest opposing level or 1.5x the stop, whichever is closer); close if not progressing within ${p.ReversalProgressBars} bars or at the session end. Risk 0.10%.`;
    const warn = extended && div;
    s.State = s.CriticalPass ? SetupState.Confirmed : warn ? SetupState.Developing : SetupState.None;
    s.Waiting = s.State === SetupState.Developing ? `exhaustion warning on the old ${od > 0 ? "up" : "down"}trend; waiting for ${brk < 0 ? "a close through the neckline " + (neck ? f2(neck.Price) : "") : "a failed retest of " + (neck ? f2(neck.Price) : "")}` : null;
    return s;
  },

  all(c: Ctx): Setup[] {
    const r: Setup[] = [];
    for (const d of [1, -1]) {
      if (c.P.UseBreakout && (c.Tf === Tf.H1 || c.P.UseBreakoutM15)) r.push(Strategies.breakout(c, d));
      if (c.P.UseContinuation) r.push(Strategies.continuation(c, d));
      if (c.P.UseReversal) r.push(Strategies.reversal(c, d));
    }
    return r;
  },
};

// ------------------------------------------------------------------ macro
export enum FactorStatus { Supportive, Contradictory, Neutral, Unavailable, Stale }
export enum Freshness { RealTime, Daily, Weekly }
export class DailySeries {
  Name: string; Fresh: Freshness; keys: number[] = []; vals: number[] = [];
  constructor(name: string, fresh: Freshness) { this.Name = name; this.Fresh = fresh; }
  /** set (keeps keys sorted; dates are UTC-midnight ms) */
  set(d: number, v: number) {
    d = dayOf(d); let lo = 0, hi = this.keys.length;
    while (lo < hi) { const m = (lo + hi) >> 1; if (this.keys[m] < d) lo = m + 1; else hi = m; }
    if (this.keys[lo] === d) this.vals[lo] = v; else { this.keys.splice(lo, 0, d); this.vals.splice(lo, 0, v); }
  }
  get count() { return this.keys.length; }
  get last() { return this.keys.length === 0 ? -Infinity : this.keys[this.keys.length - 1]; }
  get lastValue() { return this.vals.length === 0 ? NaN : this.vals[this.vals.length - 1]; }
  at(d: number) { d = dayOf(d); let lo = 0, hi = this.keys.length - 1; while (lo <= hi) { const m = (lo + hi) >> 1; if (this.keys[m] === d) return this.vals[m]; if (this.keys[m] < d) lo = m + 1; else hi = m - 1; } return NaN; }
  has(d: number) { return ok(this.at(d)) || this.keys.includes(dayOf(d)); }
  back(n: number) { const k = this.vals.length; return k > n ? this.vals[k - 1 - n] : NaN; }
}
export interface Factor { Name: string; Group: string; Text: string; Relation: string; Status: FactorStatus; Fresh: Freshness; Essential: boolean; AsOf: number; Implied: number; }
export const FactorText = (s: FactorStatus) => ["Supportive", "Contradictory", "Neutral", "Unavailable", "Stale"][s];
export const FreshText = (f: Freshness) => ["live (broker)", "daily", "weekly"][f];
export interface MacroData {
  NowUtc: number;
  Gold?: DailySeries | null; Dxy?: DailySeries | null; Silver?: DailySeries | null; Spx?: DailySeries | null; Oil?: DailySeries | null; Copper?: DailySeries | null; GoldEur?: DailySeries | null; GoldJpy?: DailySeries | null; GoldZar?: DailySeries | null;
  Y2?: DailySeries | null; Y10?: DailySeries | null; Y3m?: DailySeries | null; Breakeven10?: DailySeries | null; Miners?: DailySeries | null; Gld?: DailySeries | null; GldVolume?: DailySeries | null;
  CotNetSpec?: DailySeries | null; CotOi?: DailySeries | null;
}
const has = (s: DailySeries | null | undefined, min = 30): s is DailySeries => !!s && s.count >= min;
const ret = (s: DailySeries, n: number) => { const a = s.lastValue, b = s.back(n); return ok(a) && ok(b) && b !== 0 ? a / b - 1 : NaN; };
const chg = (s: DailySeries, n: number) => { const a = s.lastValue, b = s.back(n); return ok(a) && ok(b) ? a - b : NaN; };
const ddmmm = (ms: number) => { const d = new Date(ms); return String(d.getUTCDate()).padStart(2, "0") + " " + ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"][d.getUTCMonth()]; };

export const Macro = {
  rollingCorr(gold: DailySeries | null | undefined, s: DailySeries | null | undefined, n: number, diffNotReturn: boolean) {
    if (!has(gold) || !has(s)) return NaN;
    let days = s.keys.filter(k => ok(gold.at(k)) || gold.keys.includes(k)); if (days.length < 25) return NaN;
    days = days.slice(Math.max(0, days.length - n - 1));
    const a: number[] = [], b: number[] = [];
    for (let k = 1; k < days.length; k++) { const g0 = gold.at(days[k - 1]), g1 = gold.at(days[k]), s0 = s.at(days[k - 1]), s1 = s.at(days[k]); a.push(Math.log(g1 / g0)); b.push(diffNotReturn ? s1 - s0 : Math.log(s1 / s0)); }
    return corr(a, b);
  },
  evalF(name: string, group: string, s: DailySeries | null | undefined, gold: DailySeries | null | undefined, expected: number, move: number, noise: number, diff: boolean, essential: boolean, now: number, maxAgeDays: number, unit: string, relation: string): Factor {
    const f: Factor = { Name: name, Group: group, Essential: essential, Relation: relation, Fresh: s ? s.Fresh : Freshness.Daily, Text: "", Status: FactorStatus.Neutral, AsOf: -Infinity, Implied: 0 };
    if (!has(s, 10)) { f.Status = FactorStatus.Unavailable; f.Text = "no data"; return f; }
    f.AsOf = s.last;
    if ((dayOf(now) - dayOf(s.last)) / MS_D > maxAgeDays) { f.Status = FactorStatus.Stale; f.Text = "last value " + ddmmm(s.last) + " - too old to use"; return f; }
    const c = Macro.rollingCorr(gold, s, 60, diff);
    const sign = !ok(move) || Math.abs(move) < noise ? 0 : Math.sign(move);
    const eff = expected !== 0 ? expected : (ok(c) && Math.abs(c) >= 0.25 ? Math.sign(c) : 0);
    const holding = expected === 0 ? eff !== 0 : ok(c) && Math.sign(c) === expected && Math.abs(c) >= 0.15;
    f.Implied = holding ? sign * eff : 0;
    f.Text = `${move >= 0 ? "+" : ""}${unit === "%" ? (100 * move).toFixed(2) + "% over 5 days" : move.toFixed(2) + unit + " over 5 days"}, 60-day correlation with gold ${ok(c) ? sgn(c) : "n/a"}`;
    if (!holding) f.Text += expected !== 0 ? " - the usual " + (expected < 0 ? "inverse" : "positive") + " link is not holding now, so it is ignored" : " - no stable link right now";
    f.Status = FactorStatus.Neutral; return f;
  },
  evaluate(m: MacroData, d: number, p: Settings): Factor[] {
    const L: Factor[] = []; const now = m.NowUtc;
    const sd = (s: DailySeries | null | undefined, diff: boolean) => {
      if (!has(s, 40)) return NaN; const v = s.vals; const r: number[] = [];
      for (let k = 5; k < v.length; k++) r.push(diff ? v[k] - v[k - 5] : v[k] / v[k - 5] - 1);
      const t = r.slice(Math.max(0, r.length - 250)); const mu = t.reduce((a, b) => a + b, 0) / t.length; return Math.sqrt(t.reduce((a, x) => a + (x - mu) * (x - mu), 0) / t.length);
    };
    const noiseR = (s: DailySeries | null | undefined) => { const v = sd(s, false); return ok(v) ? 0.25 * v : 0.002; };
    const noiseD = (s: DailySeries | null | undefined) => { const v = sd(s, true); return ok(v) ? 0.25 * v : 0.02; };
    const unav = (Name: string, Group: string, Fresh: Freshness, Text: string, Essential = false): Factor => ({ Name, Group, Fresh, Text, Essential, Status: FactorStatus.Unavailable, Relation: "", AsOf: -Infinity, Implied: 0 });
    L.push(Macro.evalF("US dollar index", "Intermarket", m.Dxy, m.Gold, -1, has(m.Dxy) ? ret(m.Dxy, 5) : NaN, noiseR(m.Dxy), false, p.RequireDollarIndex, now, 4, "%", "a weaker dollar usually supports gold"));
    L.push(Macro.evalF("Silver", "Intermarket", m.Silver, m.Gold, 1, has(m.Silver) ? ret(m.Silver, 5) : NaN, noiseR(m.Silver), false, p.RequireSilver, now, 4, "%", "silver confirming the move adds weight"));
    L.push(Macro.evalF("US 2-year yield", "Fundamental", m.Y2, m.Gold, -1, has(m.Y2) ? chg(m.Y2, 5) : NaN, noiseD(m.Y2), true, p.RequireYields, now, p.MaxYieldAgeDays, " pts", "rising short rates (less easing expected) usually weigh on gold"));
    L.push(Macro.evalF("US 10-year yield", "Fundamental", m.Y10, m.Gold, -1, has(m.Y10) ? chg(m.Y10, 5) : NaN, noiseD(m.Y10), true, p.RequireYields, now, p.MaxYieldAgeDays, " pts", "higher yields raise the cost of holding gold"));
    let real: DailySeries | null = null;
    if (has(m.Y10) && has(m.Breakeven10, 5)) { real = new DailySeries("Real 10-year yield", Freshness.Daily); for (let k = 0; k < m.Y10.keys.length; k++) { const be = m.Breakeven10.at(m.Y10.keys[k]); if (ok(be)) real.set(m.Y10.keys[k], m.Y10.vals[k] - be); } }
    const rf = Macro.evalF("US real 10-year yield", "Fundamental", real, m.Gold, -1, has(real, 10) ? chg(real, 5) : NaN, noiseD(real), true, false, now, p.MaxYieldAgeDays + 3, " pts", "falling real yields are gold's classic tailwind");
    if (!real) rf.Text = "needs 10-year yield and breakeven inflation (Massive)"; L.push(rf);
    if (has(m.Y2) && has(m.Y3m)) {
      const f: Factor = { Name: "Fed expectations (2y minus 3m)", Group: "Fundamental", Fresh: Freshness.Daily, AsOf: m.Y2.last, Relation: "more easing priced = supportive (a proxy, not FedWatch)", Text: "", Status: FactorStatus.Neutral, Essential: false, Implied: 0 };
      const spread = m.Y2.lastValue - m.Y3m.lastValue, spread5 = m.Y2.back(5) - m.Y3m.back(5), ch = spread - spread5;
      if ((dayOf(now) - dayOf(m.Y2.last)) / MS_D > p.MaxYieldAgeDays) { f.Status = FactorStatus.Stale; f.Text = "too old"; }
      else { f.Implied = Math.abs(ch) < 0.03 ? 0 : -Math.sign(ch); f.Text = `${sgn(spread)} pts (${spread < 0 ? "cuts priced" : "no cuts priced"}), ${sgn(ch)} over 5 days`; }
      L.push(f);
    } else L.push(unav("Fed expectations (2y minus 3m)", "Fundamental", Freshness.Daily, "needs Massive yields"));
    L.push(Macro.evalF("S&P 500", "Intermarket", m.Spx, m.Gold, 0, has(m.Spx) ? ret(m.Spx, 5) : NaN, noiseR(m.Spx), false, false, now, 4, "%", "risk mood; the link changes sign, so only the measured one is used"));
    L.push(Macro.evalF("Crude oil", "Intermarket", m.Oil, m.Gold, 0, has(m.Oil) ? ret(m.Oil, 5) : NaN, noiseR(m.Oil), false, false, now, 4, "%", "inflation / commodity mood; measured link only"));
    L.push(Macro.evalF("Copper", "Intermarket", m.Copper, m.Gold, 0, has(m.Copper) ? ret(m.Copper, 5) : NaN, noiseR(m.Copper), false, false, now, 4, "%", "industrial demand mood; measured link only"));
    L.push(Macro.evalF("Gold miners (GDX)", "Intermarket", m.Miners, m.Gold, 1, has(m.Miners) ? ret(m.Miners, 5) : NaN, noiseR(m.Miners), false, false, now, 5, "%", "miners leading or lagging gold"));
    for (const [nm, s] of [["Gold in euros", m.GoldEur], ["Gold in yen", m.GoldJpy], ["Gold in rand", m.GoldZar]] as [string, DailySeries | null | undefined][]) {
      const f: Factor = { Name: nm, Group: "Intermarket", Fresh: Freshness.RealTime, Relation: "gold rising in other currencies = broad strength", Text: "", Status: FactorStatus.Neutral, Essential: false, AsOf: -Infinity, Implied: 0 };
      if (!has(s, 10)) { f.Status = FactorStatus.Unavailable; f.Text = "currency pair not available at this broker"; }
      else { const r = ret(s, 5); f.AsOf = s.last; f.Implied = Math.abs(r) < noiseR(s) ? 0 : Math.sign(r); f.Text = `${sgn(100 * r)}% over 5 days`; }
      L.push(f);
    }
    if (has(m.Gld, 10) && has(m.GldVolume, 10) && (dayOf(now) - dayOf(m.Gld.last)) / MS_D <= 5) {
      let keys = m.Gld.keys.filter(k => m.GldVolume!.keys.includes(k)); keys = keys.slice(Math.max(0, keys.length - 6));
      let net = 0, tot = 0; for (let k = 1; k < keys.length; k++) { const ch = m.Gld.at(keys[k]) - m.Gld.at(keys[k - 1]), dv = m.GldVolume.at(keys[k]) * m.Gld.at(keys[k]); net += Math.sign(ch) * dv; tot += dv; }
      const ratio = tot > 0 ? net / tot : 0;
      L.push({ Name: "Gold ETF demand (GLD volume proxy)", Group: "Positioning", Fresh: Freshness.Daily, AsOf: m.Gld.last, Implied: Math.abs(ratio) < 0.2 ? 0 : Math.sign(ratio), Text: `${ratio >= 0 ? "+" : ""}${Math.round(ratio * 100)}% of 5-day GLD dollar volume on up days vs down days (proxy, not actual flows)`, Relation: "investment demand", Status: FactorStatus.Neutral, Essential: false });
    } else L.push(unav("Gold ETF demand (GLD volume proxy)", "Positioning", Freshness.Daily, has(m.Gld, 10) ? "too old" : "needs Massive (GLD daily bars)"));
    if (has(m.CotNetSpec, 30) && (dayOf(now) - dayOf(m.CotNetSpec.last)) / MS_D <= 14) {
      const hist = m.CotNetSpec.vals.slice(Math.max(0, m.CotNetSpec.count - 156)); const last = hist[hist.length - 1];
      const pct = 100.0 * hist.filter(v => v < last).length / hist.length, wk = m.CotNetSpec.lastValue - m.CotNetSpec.back(1);
      const f: Factor = { Name: "COT speculators (COMEX gold)", Group: "Positioning", Fresh: Freshness.Weekly, AsOf: m.CotNetSpec.last, Relation: "crowded positioning raises reversal risk; weekly, released Fridays for Tuesday", Text: "", Status: FactorStatus.Neutral, Essential: false, Implied: 0 };
      f.Implied = pct >= 90 ? -1 : pct <= 10 ? 1 : Math.abs(wk) < 3000 ? 0 : Math.sign(wk);
      f.Text = `net long ${Math.round(last).toLocaleString("en-US")} contracts, ${pct.toFixed(0)}th percentile of 3 years${pct >= 90 ? " (crowded long)" : pct <= 10 ? " (crowded short)" : ""}, ${wk >= 0 ? "+" : ""}${Math.round(wk).toLocaleString("en-US")} on the week`;
      L.push(f);
    } else L.push(unav("COT speculators (COMEX gold)", "Positioning", Freshness.Weekly, "CFTC report not loaded"));
    if (has(m.CotOi, 10) && has(m.Gold)) {
      const oi = m.CotOi.lastValue, oi1 = m.CotOi.back(1), gch = ret(m.Gold, 5);
      const imp = Math.abs(oi - oi1) / Math.max(1, oi1) < 0.01 ? 0 : (oi > oi1 ? Math.sign(gch) : 0);
      L.push({ Name: "COMEX open interest", Group: "Positioning", Fresh: Freshness.Weekly, AsOf: m.CotOi.last, Implied: imp, Text: `${Math.round(oi).toLocaleString("en-US")} contracts (${sgn(100 * (oi / oi1 - 1), 1)}% on the week)${imp !== 0 ? " - rising with the price move (confirms it)" : ""}`, Relation: "rising open interest confirms the move", Status: FactorStatus.Neutral, Essential: false });
    } else L.push(unav("COMEX open interest", "Positioning", Freshness.Weekly, "CFTC report not loaded"));
    L.push(unav("COMEX futures volume (daily)", "Positioning", Freshness.Daily, "needs a paid CME data feed - not included"));
    for (const f of L) {
      if (f.Status === FactorStatus.Unavailable || f.Status === FactorStatus.Stale) continue;
      f.Status = f.Implied === 0 || d === 0 ? FactorStatus.Neutral : f.Implied === d ? FactorStatus.Supportive : FactorStatus.Contradictory;
    }
    return L;
  },
  net(fs: Factor[], group: string) {
    const a = fs.filter(f => f.Group === group && (f.Status === FactorStatus.Supportive || f.Status === FactorStatus.Contradictory || f.Status === FactorStatus.Neutral));
    if (a.length === 0) return NaN;
    return (a.filter(f => f.Status === FactorStatus.Supportive).length - a.filter(f => f.Status === FactorStatus.Contradictory).length) / a.length;
  },
  missingEssential(fs: Factor[]) { return fs.filter(f => f.Essential && (f.Status === FactorStatus.Unavailable || f.Status === FactorStatus.Stale)); },
};

// ------------------------------------------------------------------ risk
export class SymbolSpec {
  /** account currency per 1 USD of gold price move per unit (oz). For a USD account = 1. */
  AccPerUsdPerUnit = 1;
  LotSize = 100; VolMin = 1; VolStep = 1; VolMax = 1e9; CommissionUsdPerOzRoundTrip = 0; AccountCurrency = "USD";
  EstimatedMargin: ((dir: number, units: number) => number) | null = null;
}
export interface SizeResult { Units: number; Lots: number; LossAtStop: number; RiskBudget: number; MarginEstimate: number; Ok: boolean; Note: string; }
export const Risk = {
  size(s: SymbolSpec, equity: number, riskPct: number, entry: number, stop: number, costPerOz: number, dir: number): SizeResult {
    const r: SizeResult = { Units: 0, Lots: 0, LossAtStop: 0, RiskBudget: equity * riskPct / 100.0, MarginEstimate: NaN, Ok: false, Note: "" };
    const perUnit = (Math.abs(entry - stop) + costPerOz) * s.AccPerUsdPerUnit;
    if (!(perUnit > 0) || !(r.RiskBudget > 0)) { r.Note = "cannot size: missing price or account data"; return r; }
    const raw = r.RiskBudget / perUnit; let units = Math.floor(raw / s.VolStep + 1e-9) * s.VolStep; units = Math.min(units, s.VolMax);
    if (units < s.VolMin) { r.Note = `the smallest allowed size (${s.VolMin} oz = ${(s.VolMin / s.LotSize).toFixed(2)} lots) would risk ${(s.VolMin * perUnit).toFixed(2)} ${s.AccountCurrency}, more than the ${r.RiskBudget.toFixed(2)} ${s.AccountCurrency} budget - pass`; return r; }
    r.Units = units; r.Lots = units / s.LotSize; r.LossAtStop = units * perUnit; r.Ok = true;
    if (s.EstimatedMargin) { try { r.MarginEstimate = s.EstimatedMargin(dir, units); } catch { /* ignore */ } }
    r.Note = `${r.Lots.toFixed(2)} lots (${units} oz); loss at the stop about ${r.LossAtStop.toFixed(2)} ${s.AccountCurrency} incl. costs`;
    return r;
  },
};
export class AccountState {
  Equity = 0; Balance = 0; TodayPnl = 0; WeekPnl = 0; OpenGoldRiskMoney = 0; StoppedToday = 0; OpenGoldPositions = 0; HasUnprotected = false;
  brake(p: Settings): string | null {
    if (this.Balance <= 0) return null;
    if (this.TodayPnl <= -p.DailyLossLimitPercent / 100 * this.Balance) return `daily brake: today's loss ${(-100 * this.TodayPnl / this.Balance).toFixed(2)}% reached the ${p.DailyLossLimitPercent}% limit`;
    if (this.StoppedToday >= p.MaxStoppedTradesPerDay) return `daily brake: ${this.StoppedToday} stopped trades today`;
    if (this.WeekPnl <= -p.WeeklyLossLimitPercent / 100 * this.Balance) return `weekly pause: this week's loss ${(-100 * this.WeekPnl / this.Balance).toFixed(2)}% reached ${p.WeeklyLossLimitPercent}%`;
    if (this.HasUnprotected) return "an open gold position has NO stop loss - protect it first";
    if (this.OpenGoldRiskMoney >= p.MaxOpenGoldRiskPercent / 100 * this.Balance - 1e-9 && this.OpenGoldPositions > 0) return `open gold stop-risk ${(100 * this.OpenGoldRiskMoney / this.Balance).toFixed(2)}% already at the ${p.MaxOpenGoldRiskPercent}% cap`;
    return null;
  }
}

// ------------------------------------------------------------------ analyst
export enum Status { BuyConfirmed, SellConfirmed, Wait, NoTrade, HighRisk, InsufficientData }
export const StatusText = (s: Status) => ["BUY SETUP CONFIRMED", "SELL SETUP CONFIRMED", "WAIT FOR CONFIRMATION", "NO TRADE", "HIGH-RISK CONDITIONS", "INSUFFICIENT MARKET DATA"][s];
export interface NewsItem { TimeUtc: number; Title: string; Currency: string; Impact: string; Actual?: number | null; Consensus?: number | null; Previous?: number | null; }
export class Book { M15!: Ind; H1!: Ind; H4!: Ind; D1!: Ind; P!: Settings; M5?: Ind; }
export class MarketNow {
  NowUtc = 0; LastTickUtc = 0; Bid = 0; Ask = 0; SpreadMedian = NaN; News: NewsItem[] = []; CalendarOk = false; CalendarStatus = "";
  Macro: MacroData | null = null; Acct: AccountState | null = null; Spec: SymbolSpec | null = null; MarketOpen = true;
  get Mid() { return (this.Bid + this.Ask) / 2; }
  get Spread() { return this.Ask - this.Bid; }
}
export interface ScoreLine { Name: string; Why: string; Pts: number; Max: number; }
export class ScoreCard {
  Lines: ScoreLine[] = []; Total = 0;
  get Class() { const t = this.Total; return t < 4 ? "Avoid" : t < 6 ? "Weak opportunity" : t < 8 ? "Developing opportunity" : t < 9.5 ? "Strong setup, subject to confirmation" : "Exceptional rule alignment"; }
}
export class ReversalWarning {
  TrendDir = 0; Level = "Low"; Items: [boolean, string][] = []; Summary = ""; Health = "";
  get Rank() { return this.Level === "Low" ? 0 : this.Level === "Moderate" ? 1 : this.Level === "Elevated" ? 2 : 3; }
}
export class TfReport {
  Tf = Tf.M15; C: Ctx | null = null; Setups: Setup[] = []; Best: Setup | null = null; GateBuy!: Gate; GateSell!: Gate; Rev!: ReversalWarning; Status = ""; Detail = ""; Lean = 0;
  get Name() { return this.Tf === Tf.M15 ? "M15" : "H1"; }
}
export class Report {
  Status = Status.NoTrade; Headline = ""; Reason = ""; WhatToChange = ""; Dir = 0; Score: ScoreCard | null = null; Chosen: Setup | null = null; Size: SizeResult | null = null;
  M15: TfReport | null = null; H1: TfReport | null = null; Factors: Factor[] = []; DataWarnings: string[] = []; RiskWarnings: string[] = []; Upcoming: NewsItem[] = [];
  Session = ""; SessionTable = ""; RiskPctUsed = 0; Events: [string, string, string][] = [];
}

const isHigh = (n: NewsItem) => n.Currency === "USD" && n.Impact.toLowerCase() === "high";

export const Analyst = {
  nyClose(utc: number) {
    const off = Sessions.newYorkOffset(utc); const ny = utc + off * MS_H; const close = dayOf(ny) + 17 * MS_H - off * MS_H;
    return close <= utc - MS_MIN ? close + MS_D : close;
  },
  sessionBlock(utc: number): string | null {
    const d = new Date(utc); const dow = d.getUTCDay();
    if (dow === 6 || (dow === 0 && d.getUTCHours() < 22)) return "market closed for the weekend";
    const close = Analyst.nyClose(utc); const mins = (close - utc) / MS_MIN;
    if (mins >= 0 && mins < 60) return `less than an hour before the New York close (${hhmm(Sessions.toSast(close))} SAST), when open trades are closed`;
    if (mins > 22 * 60) return "between the New York close and the Asian open";
    return null;
  },
  newsWindow(m: MarketNow, p: Settings, utc: number): NewsItem | null {
    for (const n of m.News || []) { if (!isHigh(n)) continue; const mins = (n.TimeUtc - utc) / MS_MIN; if (mins <= p.NewsBlackoutBeforeMin && mins >= -p.NewsBlackoutAfterMin) return n; }
    return null;
  },

  tfAt(b: Book, tf: Tf, i: number, m: MarketNow | null): TfReport {
    const p = b.P, X = tf === Tf.M15 ? b.M15 : b.H1, Up = tf === Tf.M15 ? b.H1 : b.H4, Back = tf === Tf.M15 ? b.H4 : b.D1;
    const r = new TfReport(); r.Tf = tf;
    if (i < X.WarmBars) { r.Status = "Loading history"; r.Detail = "needs " + X.WarmBars + " closed bars"; return r; }
    const closeT = X.S.closeTime(i); const c = new Ctx();
    Object.assign(c, { Tf: tf, X, I: i, Up, Ju: Up.S.lastClosedAt(closeT), Back, Jb: Back.S.lastClosedAt(closeT), D1: b.D1, Jd: b.D1.S.lastClosedAt(closeT), P: p });
    c.CostPerOz = m && m.Spec ? Math.max(0, m.Spread) + m.Spec.CommissionUsdPerOzRoundTrip + p.SlippageUsd : 0.35 + p.SlippageUsd;
    c.Th = TrendHealth.at(X, i, Back, c.Jb, p); c.S = Structure.at(X, i); c.Dir = Direction.of(X, i, c.S);
    c.UpDir = c.Ju >= 120 ? Direction.of(Up, c.Ju, Structure.at(Up, c.Ju)) : NaN; c.Dv = Divergence.at(X, i, p);
    const news = !!m && Analyst.newsWindow(m, p, m.NowUtc) !== null;
    c.Rg = RegimeInfo.at(X, i, c.Th, c.Dir, c.S, c.Dv, news, p); c.Lv = Levels.at(X, i, b.D1.S, c.Jd); c.Ladder = Direction.ladder(b.D1, c.Jd);
    r.C = c; r.Setups = Strategies.all(c); r.GateBuy = Gate.for(c, 1); r.GateSell = Gate.for(c, -1);
    const conf = r.Setups.filter(s => s.State === SetupState.Confirmed).sort((a, b2) => (b2.NetR - a.NetR) || 0);
    const dev = r.Setups.filter(s => s.State === SetupState.Developing).map((s, idx) => ({ s, idx }))
      .sort((a, b2) => ((a.s.Code === "C" ? 1 : 0) - (b2.s.Code === "C" ? 1 : 0)) || (b2.s.Checks.filter(z => z.Pass).length - a.s.Checks.filter(z => z.Pass).length) || (a.idx - b2.idx)).map(z => z.s);
    r.Best = conf.length > 0 ? stableMaxBy(r.Setups.filter(s => s.State === SetupState.Confirmed), s => s.NetR) : (dev[0] ?? null);
    r.Lean = r.GateBuy.Pass && !r.GateSell.Pass ? 1 : r.GateSell.Pass && !r.GateBuy.Pass ? -1 : Direction.sign(c.Dir);
    r.Rev = Analyst.reversal(r);
    r.Status = !r.Best ? "No setup" : r.Best.State === SetupState.Confirmed ? r.Best.Side + " " + r.Best.Strategy + " confirmed" : r.Best.Side + " " + r.Best.Strategy + " developing";
    return r;
  },

  reversal(r: TfReport): ReversalWarning {
    const c = r.C!, x = c.X, i = c.I, w = new ReversalWarning();
    const td = Direction.sign(c.Dir) !== 0 ? Direction.sign(c.Dir) : Direction.sign(c.UpDir); w.TrendDir = td;
    if (td === 0) { w.Summary = "no clear trend, so there is nothing to reverse"; w.Health = "No trend"; return w; }
    const thNow = c.Th.Index; const th10 = i >= 12 ? TrendHealth.at(x, i - 10, c.Back, c.Back.S.lastClosedAt(x.S.closeTime(i - 10)), c.P) : null;
    const healthFalling = !!th10 && ok(th10.Index) && ok(thNow) && thNow < th10.Index - 60;
    const momWeak = td * (x.RocF[i] - x.RocF[i - 5]) < 0 && td * x.RocF[i] < td * x.RocF[Math.max(0, i - 10)];
    const div = c.Dv.Dir === -td;
    const ext = td * (x.S.C[i] - x.E50[i]) / x.Atr[i]; const over = ext >= c.P.ExtendedAtr;
    let failedCont = false; for (let k = Math.max(22, i - 10); k <= i - 1; k++) { const piv = td > 0 ? x.HiN[k] : x.LoN[k]; if (td * (x.S.C[k] - piv) > 0) { for (let q = k + 1; q <= Math.min(i, k + 3); q++) if (td * (x.S.C[q] - piv) < 0) failedCont = true; } }
    const srBreak = td > 0 ? c.S.BrokeDown : c.S.BrokeUp;
    let against = 0; for (let k = i - 4; k <= i; k++) if (td * (x.S.C[k] - x.S.O[k]) < 0) against++;
    const pressure = td * (x.Pdi[i] - x.Mdi[i]) < 0 || against >= 4;
    const tw = td > 0 ? "uptrend" : "downtrend";
    w.Items.push([healthFalling, healthFalling ? `trend health fell from ${th10!.Index.toFixed(0)} to ${thNow.toFixed(0)} over 10 bars` : "trend health steady"]);
    w.Items.push([momWeak, momWeak ? "momentum (ROC 14) is fading" : "momentum still with the trend"]);
    w.Items.push([div, div ? c.Dv.Text : "no divergence against the " + tw]);
    w.Items.push([over, `price ${ext.toFixed(1)} ATR from its EMA 50${over ? " - overextended" : ""}`]);
    w.Items.push([failedCont, failedCont ? `a recent push to a new ${td > 0 ? "high" : "low"} failed and fell back` : "no failed continuation"]);
    w.Items.push([srBreak, srBreak ? `closed through the last swing ${td > 0 ? "low" : "high"} (support/resistance break)` : `last swing ${td > 0 ? "low" : "high"} still holding`]);
    w.Items.push([pressure, pressure ? "counter-trend pressure: " + (td * (x.Pdi[i] - x.Mdi[i]) < 0 ? "the opposite DMI line is on top" : "4 of the last 5 bars closed against the trend") : "no unusual counter-trend pressure"]);
    const n = w.Items.filter(t => t[0]).length;
    const rev = r.Setups.find(s => s.Code === "C" && s.Dir === -td && s.State === SetupState.Confirmed);
    w.Level = rev ? "Structurally confirmed" : srBreak && (div || failedCont || over) ? "Elevated" : n >= 3 ? "Elevated" : n === 2 ? "Moderate" : "Low";
    w.Health = c.Th.Class;
    w.Summary = w.Level === "Structurally confirmed" ? `the ${tw} has reversed: neckline broken and the retest failed`
      : w.Level === "Elevated" ? `the ${tw} is under real pressure, but a reversal is NOT confirmed until the neckline breaks and a retest fails`
        : w.Level === "Moderate" ? `early warning signs in the ${tw}; a normal pullback is still the likelier reading` : `the ${tw} looks healthy`;
    return w;
  },

  score(b: Book, r: TfReport, s: Setup | null, d: number, fs: Factor[], m: MarketNow | null, rw: ReversalWarning | null): ScoreCard {
    const sc = new ScoreCard(); const c = r.C!, p = b.P; const rev = !!s && s.Code === "C";
    const add = (n: string, v: number, max: number, why: string) => sc.Lines.push({ Name: n, Pts: roundEven(Math.max(0, Math.min(1, v)) * max, 2), Max: max, Why: why });
    const cls = c.Th.Class;
    const ts = rev ? (cls === "Extended trend" ? 1 : cls === "Dominant trend" ? 0.6 : 0.3) : s && s.Code === "A" ? (cls === "Emerging trend" ? 1 : cls === "Dominant trend" ? 0.9 : cls === "Extended trend" ? 0.3 : 0.2) : (cls === "Dominant trend" ? 1 : cls === "Emerging trend" ? 0.6 : cls === "Extended trend" ? 0.4 : 0.1);
    add("Trend strength", ts, 1.25, `Trend Health ${ok(c.Th.Index) ? c.Th.Index.toFixed(0) : "n/a"} (${cls})${c.Th.InSync ? ", short and long term in sync" : ""}`);
    const ct = c.X.S.closeTime(c.I);
    const j4 = b.H4.S.lastClosedAt(ct), j1 = b.H1.S.lastClosedAt(ct), j15 = b.M15.S.lastClosedAt(ct);
    const dirOf = (x: Ind, j: number) => (j >= 120 ? Direction.sign(Direction.of(x, j, Structure.at(x, j))) : 0);
    const dirs: [string, number][] = [["D1", c.Ladder], ["H4", dirOf(b.H4, j4)], ["H1", dirOf(b.H1, j1)], ["M15", dirOf(b.M15, j15)]];
    const wts = [0.3, 0.3, 0.2, 0.2]; let al = 0; for (let k = 0; k < 4; k++) al += wts[k] * (dirs[k][1] === d ? 1 : dirs[k][1] === 0 ? 0.4 : 0);
    if (rev) al = 0.5 * (dirs[3][1] === d ? 1 : 0) + 0.5 * (dirs[2][1] !== -d ? 1 : 0);
    add("Time-frame alignment", al, 1.25, dirs.map(t => t[0] + " " + Direction.arrow(t[1])).join("  "));
    const st = rev ? (s!.Checks.some(z => z.Name === "Neckline break" && z.Pass) ? 1 : 0.2) : c.S.State === d ? 1 : c.S.State === 0 ? 0.4 : 0;
    add("Market structure", st, 1.25, c.S.Text);
    const g = d > 0 ? r.GateBuy : r.GateSell;
    const mo = rev ? ((c.Dv.Dir === d ? 0.5 : 0) + (d * c.X.RocF[c.I] > 0 ? 0.5 : 0)) : (g.ScoreX + g.ScoreUp) / 8.0;
    add("Momentum", mo, 1.0, rev ? (c.Dv.Dir === d ? "divergence in its favour" : "no divergence") + ", ROC " + sgn(c.X.RocF[c.I]) + "%" : `trend score ${g.ScoreUp}/4 (${r.Tf === Tf.M15 ? "H1" : "H4"}) and ${g.ScoreX}/4 (${r.Name})`);
    const fn = Macro.net(fs, "Fundamental"), im = Macro.net(fs.filter(f => f.Group !== "Fundamental"), "Intermarket"), po = Macro.net(fs, "Positioning");
    const cnt = (grpNot: boolean, st2: FactorStatus) => fs.filter(f => (grpNot ? f.Group !== "Fundamental" : f.Group === "Fundamental") && f.Status === st2).length;
    add("Fundamental backdrop", ok(fn) ? (fn + 1) / 2 : 0.5, 0.75, ok(fn) ? `${cnt(false, FactorStatus.Supportive)} supportive, ${cnt(false, FactorStatus.Contradictory)} contradictory` : "fundamental data unavailable - counted as neutral");
    const imAll = ok(im) && ok(po) ? 0.75 * im + 0.25 * po : ok(im) ? im : po;
    add("Intermarket confirmation", ok(imAll) ? (imAll + 1) / 2 : 0.5, 0.75, ok(im) ? `${cnt(true, FactorStatus.Supportive)} supportive, ${cnt(true, FactorStatus.Contradictory)} contradictory` : "intermarket data unavailable - counted as neutral");
    let et = 0, ew = "no entry trigger";
    if (s && s.State === SetupState.Confirmed) { const fresh = !m || d * (m.Mid - s.MaxEntry) <= 0; et = fresh ? 1 : 0.2; ew = fresh ? "trigger confirmed on the last closed bar, price still near it" : "trigger confirmed but price has already run away"; }
    else if (s && s.State === SetupState.Developing) { et = 0.4; ew = "setup developing, trigger not yet confirmed"; }
    add("Entry timing", et, 1.25, ew);
    const ar = ok(c.X.AtrMed[c.I]) ? c.X.Atr[c.I] / c.X.AtrMed[c.I] : 1; let vs = ar >= 0.7 && ar <= 1.6 ? 1 : ar < 0.5 || ar > p.HighVolAtrRatio ? 0 : 0.5;
    if (s && s.Code === "A" && c.X.BbW[c.I] > c.X.BbW[c.I - 1]) vs = Math.min(1, vs + 0.2);
    add("Volatility", vs, 0.75, `ATR ${ar.toFixed(1)}x its normal level`);
    const rr = s ? s.NetR : NaN, need = rev ? p.MinNetRReversal : p.MinNetRTrend;
    add("Reward to risk (net)", !ok(rr) ? 0 : rr >= need + 0.4 ? 1 : rr >= need ? 0.7 : rr >= 1 ? 0.3 : 0, 1.0, ok(rr) ? rr.toFixed(2) + " R after costs" : "no plan yet");
    let ex = 1; const why: string[] = [];
    if (rw && rw.TrendDir === d && rw.Rank >= 2) { ex -= 0.5; why.push("reversal warning " + rw.Level.toLowerCase()); }
    if (m && ok(m.SpreadMedian) && m.Spread > 1.5 * m.SpreadMedian) { ex -= 0.5; why.push("spread wider than usual"); }
    const nx = m ? (m.News || []).filter(n => isHigh(n) && n.TimeUtc > m.NowUtc && n.TimeUtc < m.NowUtc + 2 * MS_H).sort((a, b2) => a.TimeUtc - b2.TimeUtc)[0] : undefined;
    if (nx) { ex -= 0.25; why.push(`high-impact news at ${hhmm(Sessions.toSast(nx.TimeUtc))} SAST`); }
    add("Reversal & execution risk", ex, 0.75, why.length === 0 ? "no extra risk flags" : why.join(", "));
    sc.Total = roundEven(sc.Lines.reduce((a, l) => a + l.Pts, 0), 1);
    return sc;
  },

  analyze(b: Book, m: MarketNow, i15 = b.M15.S.N - 1, i1 = b.H1.S.N - 1): Report {
    const p = b.P, rep = new Report(), now = m.NowUtc;
    rep.Session = Sessions.of(now); rep.SessionTable = Sessions.table(now);
    rep.Upcoming = (m.News || []).filter(n => isHigh(n) && n.TimeUtc >= now - p.NewsBlackoutAfterMin * MS_MIN && n.TimeUtc <= now + 48 * MS_H).sort((a, b2) => a.TimeUtc - b2.TimeUtc);
    const barsOk = i15 >= b.M15.WarmBars && i1 >= b.H1.WarmBars && b.H4.S.N >= b.H4.WarmBars && b.D1.S.N >= 210;
    if (!barsOk) rep.DataWarnings.push(`not enough closed bars yet (M15 ${i15 + 1}, H1 ${i1 + 1}, H4 ${b.H4.S.N}, D1 ${b.D1.S.N}; need about 220 each, D1 210)`);
    let quoteOk = m.Bid > 0 && m.Ask > m.Bid * 0.99 && (!m.MarketOpen || (now - m.LastTickUtc) / MS_MIN <= 5);
    if (!quoteOk) rep.DataWarnings.push("no fresh gold quote for " + ((now - m.LastTickUtc) / MS_MIN).toFixed(0) + " minutes");
    if (barsOk && m.MarketOpen && (now - b.M15.S.closeTime(i15)) / MS_MIN > 35) { rep.DataWarnings.push(`15-minute bars are not up to date (last close ${hhmm(Sessions.toSast(b.M15.S.closeTime(i15)))} SAST)`); quoteOk = false; }
    if (!barsOk || !quoteOk) { rep.Status = Status.InsufficientData; rep.Headline = StatusText(rep.Status); rep.Reason = rep.DataWarnings.join("; "); rep.WhatToChange = "wait for cTrader to load more history / reconnect the price feed"; return rep; }
    rep.M15 = Analyst.tfAt(b, Tf.M15, i15, m); rep.H1 = Analyst.tfAt(b, Tf.H1, i1, m);
    const lean = rep.H1.Lean !== 0 ? rep.H1.Lean : rep.M15.Lean;
    rep.Factors = m.Macro ? Macro.evaluate(m.Macro, lean, p) : [];
    const missing = Macro.missingEssential(rep.Factors).map(f => `${f.Name} (${FactorText(f.Status).toLowerCase()})`);
    if (p.RequireNewsCalendar && !m.CalendarOk) missing.push(`economic calendar (${m.CalendarStatus || "not loaded"})`);
    if (missing.length > 0) rep.DataWarnings.push("essential data missing: " + missing.join(", "));
    const hit = Analyst.newsWindow(m, p, now);
    if (hit) rep.RiskWarnings.push(`high-impact US news: ${hit.Title} at ${hhmm(Sessions.toSast(hit.TimeUtc))} SAST (no new trades ${p.NewsBlackoutBeforeMin} min before to ${p.NewsBlackoutAfterMin} min after)`);
    if (m.Spread > p.MaxSpreadUsd) rep.RiskWarnings.push(`spread $${m.Spread.toFixed(2)} is above the $${p.MaxSpreadUsd.toFixed(2)} limit`);
    else if (ok(m.SpreadMedian) && m.SpreadMedian > 0 && m.Spread > p.MaxSpreadVsMedian * m.SpreadMedian) rep.RiskWarnings.push(`spread $${m.Spread.toFixed(2)} is ${(m.Spread / m.SpreadMedian).toFixed(1)}x its normal $${m.SpreadMedian.toFixed(2)}`);
    for (const t of [rep.H1, rep.M15]) if (t.C && t.C.Rg.R === Regime.HighVolatility && !hit) rep.RiskWarnings.push(t.Name + " volatility: " + t.C.Rg.Why);
    const brake = m.Acct ? m.Acct.brake(p) : null; if (brake) rep.RiskWarnings.push(brake);
    if (rep.RiskWarnings.length > 0) {
      rep.Status = Status.HighRisk; rep.Headline = StatusText(rep.Status); rep.Reason = Array.from(new Set(rep.RiskWarnings)).join("; ");
      rep.WhatToChange = hit ? `wait until ${hhmm(Sessions.toSast(hit.TimeUtc + p.NewsBlackoutAfterMin * MS_MIN))} SAST and let the market show its reaction` : brake ? "no new trades until the brake resets" : "wait for spreads and volatility to return to normal";
      const why = rep.Reason, what = rep.WhatToChange; rep.Dir = lean;
      Analyst.pick(b, rep, m, missing);
      rep.Status = Status.HighRisk; rep.Headline = StatusText(rep.Status);
      rep.Reason = why + (rep.Chosen && rep.Chosen.State === SetupState.Confirmed ? ` - a ${rep.Chosen.Side.toLowerCase()} ${rep.Chosen.Strategy.toLowerCase()} triggered but is blocked by this` : "");
      rep.WhatToChange = what; rep.Events = []; return rep;
    }
    Analyst.pick(b, rep, m, missing);
    return rep;
  },

  pick(b: Book, rep: Report, m: MarketNow, missing: string[]) {
    const p = b.P, now = m.NowUtc; let sessBlock = Analyst.sessionBlock(now);
    if (sessBlock === null && p.LondonNewYorkOnly && !(rep.Session === "London" || rep.Session === "New York" || rep.Session === "London/New York")) sessBlock = `outside the London / New York trading window (${rep.Session.toLowerCase()})`;
    const cands: { t: TfReport; s: Setup; sc: ScoreCard; fs: Factor[]; block: string | null }[] = [];
    for (const t of [rep.H1!, rep.M15!])
      for (const s of t.Setups.filter(z => z.State === SetupState.Confirmed)) {
        const fs = m.Macro ? Macro.evaluate(m.Macro, s.Dir, p) : [];
        const sc = Analyst.score(b, t, s, s.Dir, fs, m, t.Rev); let block: string | null = null;
        const macroNet = mean([Macro.net(fs, "Fundamental"), Macro.net(fs, "Intermarket")]);
        if (s.Dir * (m.Mid - s.MaxEntry) > 0) block = `price has already run more than 0.5 ATR past the signal (beyond ${f2(s.MaxEntry)}) - do not chase; wait for a pullback`;
        else if (s.Dir * (m.Mid - s.Stop) <= 0) block = "price is already beyond the stop - the setup failed";
        else if (s.Code !== "C" && ok(macroNet) && macroNet <= -0.34) block = "the macro backdrop is clearly against it";
        else if (sc.Total < p.MinScoreConfirm) block = `opportunity score ${sc.Total.toFixed(1)} is below the ${p.MinScoreConfirm.toFixed(1)} needed`;
        else if (sessBlock !== null) block = sessBlock;
        cands.push({ t, s, sc, fs, block });
      }
    const okc = stableSortDesc(cands.filter(c => c.block === null), c => c.sc.Total);
    if (okc.length > 0) {
      if (new Set(okc.map(c => c.s.Dir)).size > 1) { rep.Status = Status.Wait; rep.Headline = StatusText(rep.Status); rep.Dir = 0; rep.Reason = "the 15-minute and 1-hour charts are giving opposite confirmed signals"; rep.WhatToChange = "wait until both time frames agree on one direction"; rep.Score = okc[0].sc; return; }
      const best = okc[0]; rep.Chosen = best.s; rep.Score = best.sc; rep.Factors = best.fs; rep.Dir = best.s.Dir;
      let riskPct = best.s.Reversal ? p.RiskPercentReversal : p.RiskPercentTrend; rep.RiskPctUsed = riskPct;
      if (m.Spec && m.Acct) {
        const room = p.MaxOpenGoldRiskPercent - (m.Acct.Balance > 0 ? 100 * m.Acct.OpenGoldRiskMoney / m.Acct.Balance : 0); riskPct = Math.min(riskPct, Math.max(0, room)); rep.RiskPctUsed = riskPct;
        rep.Size = Risk.size(m.Spec, m.Acct.Equity, riskPct, m.Mid, best.s.Stop, best.s.CostPerOz, best.s.Dir);
      }
      if (missing.length > 0) { rep.Status = Status.InsufficientData; rep.Headline = StatusText(rep.Status); rep.Reason = `${best.s.Side} ${best.s.Strategy} on ${best.t.Name} passed its chart rules, but it cannot be fully confirmed because essential data is missing: ${missing.join(", ")}`; rep.WhatToChange = "restore the missing feed(s) (see Data status) - or switch that requirement off in Settings if you accept trading without it"; return; }
      if (rep.Size && !rep.Size.Ok) { rep.Status = Status.Wait; rep.Headline = StatusText(rep.Status); rep.Reason = "the setup is valid but " + rep.Size.Note; rep.WhatToChange = "a closer stop or a larger account is needed for this setup"; return; }
      rep.Status = best.s.Dir > 0 ? Status.BuyConfirmed : Status.SellConfirmed; rep.Headline = StatusText(rep.Status);
      rep.Reason = `${best.s.Strategy} on the ${best.t.Name} chart: ${best.s.Checks.filter(z => z.Pass && z.Critical).slice(0, 3).map(z => z.Text).join("; ")}. Score ${rep.Score.Total.toFixed(1)}/10 (${rep.Score.Class}).`;
      rep.WhatToChange = "it stops being valid if " + best.s.Invalidation.join(", or ");
      rep.Events.push([`conf:${best.t.Name}:${best.s.Code}:${best.s.Dir}:${best.s.BarTime}`, `${best.s.Side} setup confirmed (${best.t.Name})`, `${best.s.Strategy}: entry about ${f2(m.Mid)}, stop ${f2(best.s.Stop)}, target ${f2(best.s.Target)}`]);
      return;
    }
    if (cands.length > 0) {
      const c = stableSortDesc(cands, z => z.sc.Total)[0]; rep.Chosen = c.s; rep.Score = c.sc; rep.Factors = c.fs; rep.Dir = c.s.Dir;
      rep.Status = Status.Wait; rep.Headline = StatusText(rep.Status); rep.Reason = `${c.s.Side} ${c.s.Strategy} on ${c.t.Name} triggered, but ${c.block}`;
      rep.WhatToChange = c.block!.startsWith("opportunity score") ? "more of the score items need to line up (see the score breakdown)" : c.block!.includes("run") ? "wait for the first pullback (setup B) instead of chasing" : "conditions must change before entering";
      return;
    }
    const dev = [rep.H1!, rep.M15!].filter(t => t.Best && t.Best.State === SetupState.Developing).map(t => ({ t, s: t.Best! }));
    if (dev.length > 0) {
      const dv = dev.map((z, idx) => ({ ...z, idx })).sort((a, b2) => ((a.s.Code === "C" ? 1 : 0) - (b2.s.Code === "C" ? 1 : 0)) || (a.idx - b2.idx))[0];
      const fs = m.Macro ? Macro.evaluate(m.Macro, dv.s.Dir, p) : [];
      rep.Chosen = dv.s; rep.Score = Analyst.score(b, dv.t, dv.s, dv.s.Dir, fs, m, dv.t.Rev); rep.Factors = fs; rep.Dir = dv.s.Dir;
      rep.Status = Status.Wait; rep.Headline = StatusText(rep.Status); rep.Reason = `a possible ${dv.s.Side.toLowerCase()} (${dv.s.Strategy.toLowerCase()}) is forming on the ${dv.t.Name} chart`;
      const missingChecks = dv.s.Failed.filter(z => z.Critical).map(z => z.Text);
      rep.WhatToChange = "it needs " + (dv.s.Waiting ?? missingChecks.join("; ")) + (missingChecks.length > 0 ? ". Still missing: " + missingChecks.slice(0, 3).join("; ") : "");
      if (rep.Score.Total >= p.MinScoreConfirm) rep.Events.push([`dev:${dv.t.Name}:${dv.s.Code}:${dv.s.Dir}:${Sessions.sastDay(dv.s.BarTime)}:${dv.s.Level}`, `Setup developing (${dv.t.Name})`, `${dv.s.Side} ${dv.s.Strategy} - score ${rep.Score.Total.toFixed(1)}/10. ${dv.s.Waiting ?? ""}`]);
      return;
    }
    rep.Status = Status.NoTrade; rep.Headline = StatusText(rep.Status); rep.Dir = rep.H1!.Lean;
    const h = rep.H1!; const g = h.GateBuy.ScoreX + h.GateBuy.ScoreUp >= h.GateSell.ScoreX + h.GateSell.ScoreUp ? h.GateBuy : h.GateSell; const gd = g === h.GateBuy ? 1 : -1;
    rep.Reason = `${h.C!.Rg.Text} on the 1-hour chart (${h.C!.Rg.Why}); ${sessBlock ?? "no setup is forming"}`;
    rep.WhatToChange = g.Pass ? `the trend gate passes for ${gd > 0 ? "buys" : "sells"} - wait for compression then a breakout, or the first pullback after one` : `for ${gd > 0 ? "buys" : "sells"}: ${g.Why} (needs 3/4 on both, EMAs 20/50/100 stacked)`;
    rep.Score = Analyst.score(b, h, null, gd, rep.Factors, m, h.Rev);
  },
};

/** LINQ OrderByDescending(...).First() semantics: first element with the maximum key (stable). */
function stableMaxBy<T>(xs: T[], key: (x: T) => number): T | null {
  let best: T | null = null, bk = -Infinity;
  for (const x of xs) { const k = key(x); if (best === null || k > bk || (Number.isNaN(bk) && !Number.isNaN(k))) { best = x; bk = k; } }
  return best;
}
function stableSortDesc<T>(xs: T[], key: (x: T) => number): T[] { return xs.map((x, i) => ({ x, i, k: key(x) })).sort((a, b) => (b.k - a.k) || (a.i - b.i)).map(z => z.x); }

export { f2, pct0, sgn, MS_MIN, MS_H, MS_D };

// ================================================================== additions for the web version (not in the C# plugin)
export interface M5Timing { Verdict: "good" | "wait" | "against" | "none"; Text: string; Detail: string[]; }
/**
 * M5 entry timing helper. It never changes the status: it only says whether the 5-minute chart is a good moment to act on an
 * M15/H1 setup. Not backtested (no 5-minute history was available offline) - shown as guidance only.
 */
export function m5Timing(m5: Ind | undefined, s: Setup | null, nowUtc: number, mid: number): M5Timing {
  if (!s || !m5) return { Verdict: "none", Text: "", Detail: [] };
  const j = m5.S.lastClosedAt(nowUtc); if (j < 60) return { Verdict: "none", Text: "5-minute chart still loading", Detail: [] };
  const d = s.Dir, atr = m5.Atr[j]; const e20 = m5.E20[j], slope = (m5.E20[j] - m5.E20[j - 3]) / atr, dist = d * (mid - e20) / atr, rsi = m5.Rsi[j];
  const momWith = d * slope > 0.05 && d * (m5.S.C[j] - e20) > 0, momAgainst = d * slope < -0.05 && d * (m5.S.C[j] - e20) < 0;
  const stretched = dist > 1.5 || (d > 0 ? rsi > 72 : rsi < 28);
  const det = [`M5 EMA 20 ${f2(e20)} (${slope >= 0 ? "rising" : "falling"})`, `price ${dist.toFixed(1)} M5-ATR ${dist >= 0 ? "beyond" : "behind"} it`, `M5 RSI ${rsi.toFixed(0)}`];
  if (momAgainst) return { Verdict: "against", Text: `5-minute momentum is still against the ${s.Side.toLowerCase()} - wait for a 5-minute close back ${d > 0 ? "above" : "below"} ${f2(e20)}`, Detail: det };
  if (stretched) return { Verdict: "wait", Text: `5-minute chart is stretched - a dip ${d > 0 ? "towards" : "back up to"} ${f2(e20)} would give a better entry${s.State === SetupState.Confirmed ? ` (the setup stays valid up to ${f2(s.MaxEntry)})` : ""}`, Detail: det };
  if (momWith) return { Verdict: "good", Text: `5-minute momentum is with the ${s.Side.toLowerCase()} and price is close to its 5-minute average - timing looks fine`, Detail: det };
  return { Verdict: "wait", Text: "5-minute chart is flat - no timing edge either way", Detail: det };
}

export interface HourOutlook { Lean: number; Strength: "firm" | "mild" | "none"; Text: string; Reasons: string[]; RangeUsd: number; Events: string[]; }
/** A lean for the next hour from the H1 and M15 readings, the session clock and the news calendar. A lean, not a forecast. */
export function nextHourOutlook(rep: Report, book: Book, nowUtc: number): HourOutlook {
  const o: HourOutlook = { Lean: 0, Strength: "none", Text: "", Reasons: [], RangeUsd: NaN, Events: [] };
  if (!rep.H1 || !rep.H1.C || !rep.M15 || !rep.M15.C) { o.Text = "not enough data yet"; return o; }
  const h = rep.H1, q = rep.M15, hd = h.Lean, qd = Direction.sign(q.C!.Dir);
  if (hd !== 0 && qd === hd) { o.Lean = hd; o.Strength = h.GateBuy.Pass || h.GateSell.Pass ? "firm" : "mild"; }
  else if (hd !== 0 && qd === 0) { o.Lean = hd; o.Strength = "mild"; }
  else if (hd === 0 && qd !== 0) { o.Lean = qd; o.Strength = "mild"; }
  o.Reasons.push(`1-hour: ${h.C!.Rg.Text.toLowerCase()} (${Direction.word(hd)})`, `15-minute: ${q.C!.Rg.Text.toLowerCase()} (${Direction.word(qd)})`);
  if (h.Rev && h.Rev.Rank >= 2 && h.Rev.TrendDir === o.Lean) { o.Strength = o.Strength === "firm" ? "mild" : o.Strength; o.Reasons.push("1-hour reversal warning is " + h.Rev.Level.toLowerCase()); }
  const x = book.H1, j = x.S.N - 1; o.RangeUsd = ok(x.Atr[j]) ? x.Atr[j] : NaN;
  for (const n of rep.Upcoming) if (n.TimeUtc > nowUtc && n.TimeUtc <= nowUtc + MS_H) o.Events.push(`${n.Title} at ${hhmm(Sessions.toSast(n.TimeUtc))} SAST`);
  const later = Sessions.of(nowUtc + MS_H), nowS = Sessions.of(nowUtc);
  if (later !== nowS) o.Events.push(`${later === "London/New York" ? "New York opens" : later === "London" ? "London opens" : later === "New York" ? "London closes, New York continues" : later === "Asia" ? "Asian session starts" : "the main sessions close"} within the hour`);
  if (o.Events.length > 0 && o.Strength === "firm") o.Strength = "mild";
  o.Text = o.Lean === 0 ? "No lean for the next hour - the charts disagree or there is no trend"
    : `Next hour leans ${o.Lean > 0 ? "UP ▲" : "DOWN ▼"} (${o.Strength}) - a lean, not a forecast`;
  return o;
}
