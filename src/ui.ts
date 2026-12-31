// Gold Command Center (web) - dashboard rendering. Mobile first; two columns on wide screens.
import { Report, Status, StatusText, SetupState, Direction, FactorStatus, FactorText, FreshText, Sessions, M5Timing, HourOutlook, Tf, f2, hhmm, TfReport } from "./engine";
import type { Live, SymInfo } from "./live";
import type { Prefs } from "./main";

export interface Extra { m5: M5Timing; outlook: HourOutlook; macroStatus: string; macroAt: number; now: number; spreadMedian: number; ccy: string; host: string; gold: SymInfo; accPerUsd: number; newsSource: string; dxyLegs: number; }
export interface Ui { prefs: Prefs; setPrefs: (p: Prefs) => void; live: Live; report: Report | null; extra: Extra | null; }

const esc = (s: unknown) => String(s ?? "").replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]!));
const arrow = (d: number) => (d > 0 ? "▲" : d < 0 ? "▼" : "◆");
const open = new Set<string>(["exp:plan"]);
const HELP: Record<string, string> = {
  status: "One of six answers. Green = every critical rule passed on a closed bar. Amber = something is forming or one thing blocks it. Red = stand aside. Grey = data problem. A high score never makes it green on its own.",
  score: "How many rule-book conditions line up, out of 10. It is NOT a win probability - in testing on 2022-2026 gold it did not separate winners from losers. Any critical failure (news, spread, stale data, no trigger) overrides it.",
  plan: "Levels come from closed chart bars. Only enter near the signal price (within 0.5 ATR). Size is worked out from the stop distance plus spread, commission and slippage, in your account currency.",
  timing: "The 5-minute view only fine-tunes WHEN to act on a 15-minute or 1-hour setup; it never creates a signal. It was not backtested (no 5-minute history was available). The next-hour lean matched the next hour's direction about 50% of the time in testing - a coin flip - so treat it as context only.",
  tf: "Trend Health measures HOW STRONGLY gold trends, not which way (an open version of Weldon's TIMID idea): below 0 none, 0-100 emerging, 100-300 dominant, above 300 extended. The trend score is the playbook's 4 points; 3/4 on both charts with the EMAs stacked passes the gate.",
  rev: "Separates an ordinary pullback from a real reversal. Elevated = real pressure but NOT confirmed. Structurally confirmed = the neckline broke and the retest failed.",
  drivers: "Each factor is judged for the direction shown: Supportive, Contradictory or Neutral. If its usual link with gold is not holding now (60-day correlation) it counts as Neutral. live = your broker's prices, daily = end-of-day data, weekly = CFTC report. Missing data is never guessed.",
  news: "SAST is UTC+2 all year; London and New York change their clocks, so their hours in SAST shift twice a year (handled automatically). No new trades from 15 minutes before to 15 minutes after a high-impact US release.",
};
function help(id: string) { return `<button class="q" data-help="${id}" aria-label="What is this?">?</button><div class="help ${open.has("help:" + id) ? "" : "hidden"}" id="help-${id}">${esc(HELP[id])}</div>`; }
function card(id: string, title: string, body: string, cls = "") { return `<section class="card ${cls}"><h2>${esc(title)} ${HELP[id] ? help(id) : ""}</h2>${body}</section>`; }
function det(id: string, title: string, body: string) { return `<details data-id="${id}" ${open.has("exp:" + id) ? "open" : ""}><summary>${esc(title)}</summary><div class="detbody">${body}</div></details>`; }
const statusCls = (s: Status) => (s === Status.BuyConfirmed || s === Status.SellConfirmed ? "go" : s === Status.Wait ? "wait" : s === Status.InsufficientData ? "data" : "stop");
const fcls = (s: FactorStatus) => ["sup", "con", "neu", "una", "una"][s];

let wired = false;
export function render(ui: Ui, message?: string) {
  const app = document.getElementById("app")!;
  if (!wired) { wire(ui); wired = true; }
  const L = ui.live, r = ui.report, x = ui.extra; const q = L.quote; const digits = L.gold?.digits ?? 2; const px = (v: number) => (Number.isFinite(v) ? v.toFixed(digits) : "-");
  const nowSast = hhmm(Sessions.toSast(Date.now() + L.serverOffset));
  const top = `<header class="top"><div class="brand">GOLD COMMAND CENTER</div><div class="price">${q ? `XAU/USD <b>${px((q.bid + q.ask) / 2)}</b> <span class="muted">spread $${(q.ask - q.bid).toFixed(2)}</span>` : "waiting for prices"}</div><div class="muted">${nowSast} SAST · ${esc(Sessions.of(Date.now() + L.serverOffset))}${L.host ? " · " + esc(L.host) : ""}</div></header>`;
  if (message || !r || !x) { app.innerHTML = top + `<section class="card status data"><div class="big">${esc(message ?? L.status)}</div></section>`; return; }

  // ---------- 1 status
  const sc = r.Score; const lit = sc ? Math.round(sc.Total) : 0;
  const bar = sc ? `<div class="scorebar">${Array.from({ length: 10 }, (_, k) => `<i class="${k < lit ? (sc.Total >= 8 ? "g" : sc.Total >= 6 ? "a" : "r") : ""}"></i>`).join("")}</div>` : "";
  let html = top + `<section class="card status ${statusCls(r.Status)}"><div class="big">${arrow(r.Dir)} ${esc(r.Headline)} ${help("status")}</div>
    <p class="why"><b>Why:</b> ${esc(r.Reason)}</p><p class="why"><b>${r.Status === Status.BuyConfirmed || r.Status === Status.SellConfirmed ? "Invalid if" : "What has to change"}:</b> ${esc(r.WhatToChange)}</p>
    ${sc ? `<div class="score"><span>Opportunity score <b>${sc.Total.toFixed(1)}</b>/10 · ${esc(sc.Class)}</span> ${help("score")}</div>${bar}` : ""}</section>`;
  if (r.DataWarnings.length) html += `<div class="banner warn">⚠ ${esc(r.DataWarnings.join(" · "))}</div>`;
  if (L.error) html += `<div class="banner warn">⚠ ${esc(L.error)}</div>`;

  // ---------- 2 plan
  const s = r.Chosen;
  if (s) {
    const conf = r.Status === Status.BuyConfirmed || r.Status === Status.SellConfirmed;
    const title = conf ? "Trade plan" : s.State === SetupState.Confirmed ? "Triggered but NOT confirmed - do not enter" : "Potential trade plan (not confirmed yet)";
    const rows: [string, string, string][] = [
      ["Direction", `${arrow(s.Dir)} ${s.Side}`, s.Dir > 0 ? "pos" : "neg"],
      ["Strategy · time frame", `${s.Strategy} · ${s.Tf === Tf.M15 ? "15-minute" : "1-hour"}`, ""],
      ["Entry zone", `${px(s.Entry)} to ${px(s.MaxEntry)} (do not chase beyond)`, ""],
      ["Entry confirmation", s.Confirmation, ""],
      ["Stop loss", `${px(s.Stop)} (${s.Risk.toFixed(2)} away, ${(s.Atr > 0 ? s.Risk / s.Atr : 0).toFixed(1)} ATR)`, "neg"],
      ["Targets", `T1 ${px(s.T1)} (1R) · Target ${px(s.Target)} ${s.Reversal ? "(nearest level or 1.5R)" : "(2R)"}`, "pos"],
      ["Reward:risk after costs", `${Number.isFinite(s.NetR) ? s.NetR.toFixed(2) : "-"} R (costs ≈ $${s.CostPerOz.toFixed(2)}/oz)`, ""],
    ];
    if (r.Size) { rows.push(["Position size", r.Size.Ok ? `${r.Size.Lots.toFixed(2)} lots at ${r.RiskPctUsed.toFixed(2)}% risk` : r.Size.Note, r.Size.Ok ? "" : "warn"]); if (r.Size.Ok) rows.push(["Loss if stopped", `${r.Size.LossAtStop.toFixed(2)} ${esc(x.ccy)} incl. costs`, "warn"]); }
    else if (s.State !== SetupState.Confirmed) rows.push(["Position size", "worked out once the setup is confirmed", "muted"]);
    rows.push(["Exit plan", s.Exit, ""], ["Invalid if", s.Invalidation.join("; "), "warn"]);
    const checks = s.Checks.map(c => `<li class="${c.Pass ? "pos" : c.Critical ? "neg" : "muted"}">${c.Pass ? "✓" : c.Critical ? "✗" : "○"} <b>${esc(c.Name)}:</b> ${esc(c.Text)}</li>`).join("");
    html += card("plan", title, `<table class="kv">${rows.map(([a, b, c]) => `<tr><th>${esc(a)}</th><td class="${c}">${esc(b)}</td></tr>`).join("")}</table><ul class="checks">${checks}</ul>`, conf ? "go-edge" : "wait-edge");
  }

  // ---------- 3 timing and next hour
  const o = x.outlook, m5 = x.m5;
  html += card("timing", "Entry timing (M5) and the next hour",
    `${m5.Verdict !== "none" ? `<p class="${m5.Verdict === "good" ? "pos" : m5.Verdict === "against" ? "neg" : "warnc"}"><b>M5:</b> ${esc(m5.Text)}</p><p class="muted small">${esc(m5.Detail.join(" · "))}</p>` : `<p class="muted">M5 timing appears when a 15-minute or 1-hour setup is forming or confirmed.</p>`}
     <p><b>${esc(o.Text)}</b></p><p class="muted small">${esc(o.Reasons.join(" · "))}${Number.isFinite(o.RangeUsd) ? ` · a typical hour moves about $${o.RangeUsd.toFixed(2)}` : ""}</p>
     ${o.Events.length ? `<p class="warnc small">Within the hour: ${esc(o.Events.join("; "))}</p>` : ""}<p class="muted small">Tested: this lean matched the next hour about 50% of the time - context, not a signal.</p>`);

  // ---------- 4 M15 and H1
  html += `<div class="two">${tfCard(r.M15)}${tfCard(r.H1)}</div>`;

  // ---------- 5 reversal watch
  html += card("rev", "Trend reversal watch", [r.H1, r.M15].map(t => {
    if (!t?.Rev) return ""; const w = t.Rev; const c = w.Rank >= 3 ? "neg" : w.Rank === 2 ? "warnc" : w.Rank === 1 ? "gold" : "pos";
    return `<p class="${c}"><b>${t.Name}: reversal risk ${esc(w.Level.toUpperCase())}</b> <span class="muted">· trend health ${esc(w.Health)}</span></p><p>${esc(w.Summary)}</p>` +
      (t.Tf === Tf.H1 || w.Rank >= 2 ? `<ul class="checks">${w.Items.map(([on, txt]) => `<li class="${on ? "warnc" : "muted"}">${on ? "⚠" : "·"} ${esc(txt)}</li>`).join("")}</ul>` : "");
  }).join(""));

  // ---------- 6 drivers
  let drv = "";
  for (const g of ["Fundamental", "Intermarket", "Positioning"]) {
    drv += `<h3>${g}</h3><table class="drivers">` + r.Factors.filter(f => f.Group === g).map(f => `<tr><td>${esc(f.Name)}${f.Essential ? " *" : ""}</td><td class="${fcls(f.Status)}">● ${FactorText(f.Status)}</td><td class="muted small">${esc(f.Text)} [${FreshText(f.Fresh)}${Number.isFinite(f.AsOf) && f.Fresh !== 0 ? ", " + new Date(f.AsOf).toISOString().slice(5, 10) : ""}]</td></tr>`).join("") + "</table>";
  }
  html += card("drivers", "What is driving gold", (r.Factors.length ? drv : "<p class='muted'>loading market data...</p>") + `<p class="muted small">* essential: missing or stale blocks full confirmation. Macro service: ${esc(x.macroStatus)}</p>`);

  // ---------- 7 news and sessions
  const now = x.now;
  html += card("news", "News and sessions (South African time)", `<p>Now: <b>${esc(r.Session)}</b></p><p class="small">${esc(r.SessionTable)}</p>` +
    (r.Upcoming.length === 0 ? `<p class="muted">No high-impact US events in the next 48 hours.</p>` : `<ul class="news">${r.Upcoming.slice(0, 8).map(n => { const mins = (n.TimeUtc - now) / 60000; const sur = n.Actual != null && n.Consensus != null ? ` · actual ${n.Actual} vs forecast ${n.Consensus}` : n.Consensus != null ? ` · forecast ${n.Consensus}` : ""; return `<li class="${mins < 60 ? "neg" : ""}">${dayName(n.TimeUtc)} ${hhmm(Sessions.toSast(n.TimeUtc))} ${esc(n.Title)} <span class="muted">(${mins < 0 ? "just released" : mins < 60 ? "in " + mins.toFixed(0) + " min" : "in " + (mins / 60).toFixed(1) + " h"}${esc(sur)})</span></li>`; }).join("")}</ul>`) +
    `<p class="muted small">Calendar: ${esc(x.newsSource)}</p>`);

  // ---------- 8 details
  html += det("tech", "Technical details (score breakdown, every rule check, levels, indicators)", tech(r, px));
  html += det("data", "Data status", dataStatus(ui, x));
  html += det("gloss", "Glossary", glossary());
  html += `<p class="foot muted small">Decision support only - this dashboard never places, changes or closes trades. Rules from Weldon (2007) and your Gold Trading Playbook; past test results are no guarantee. Updated ${nowSast} SAST.</p>`;
  const y = window.scrollY; app.innerHTML = html; window.scrollTo(0, y);
}

function dayName(ms: number) { return ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"][new Date(Sessions.toSast(ms)).getUTCDay()]; }
function tfCard(t: TfReport | null) {
  if (!t || !t.C) return `<section class="card"><h2>${t ? t.Name : ""}</h2><p class="muted">${esc(t ? t.Status + " - " + t.Detail : "loading")}</p></section>`;
  const c = t.C, d = Direction.sign(c.Dir); const col = t.Best?.State === SetupState.Confirmed ? "pos" : t.Best ? "warnc" : "muted";
  return `<section class="card"><h2>${t.Tf === Tf.M15 ? "15-MINUTE" : "1-HOUR"} <span class="${d > 0 ? "pos" : d < 0 ? "neg" : "muted"}">${arrow(d)} ${Direction.word(d).toUpperCase()}</span> ${help("tf")}</h2>
    <p class="${col}"><b>${esc(t.Status)}</b></p><p>Market: ${esc(c.Rg.Text)} <span class="muted small">(${esc(c.Rg.Why)})</span></p>
    <p class="small">Trend Health <b>${Number.isFinite(c.Th.Index) ? c.Th.Index.toFixed(0) : "-"}</b> (${esc(c.Th.Class)}) · short-term ${fmt(c.Th.St)} · long-term ${fmt(c.Th.Lt)}</p>
    <p class="small">Trend score: buy ${t.GateBuy.ScoreUp}/4 + ${t.GateBuy.ScoreX}/4 ${t.GateBuy.Pass ? "✓" : "✗"} · sell ${t.GateSell.ScoreUp}/4 + ${t.GateSell.ScoreX}/4 ${t.GateSell.Pass ? "✓" : "✗"}</p>
    <p class="small muted">Structure: ${esc(c.S.Text)}</p>${t.Best?.Waiting ? `<p class="warnc small">Waiting for: ${esc(t.Best.Waiting)}</p>` : ""}</section>`;
}
const fmt = (v: number) => (Number.isFinite(v) ? (v >= 0 ? "+" : "") + v.toFixed(2) : "-");
function tech(r: Report, px: (v: number) => string) {
  let h = "";
  if (r.Score) h += `<h3>Score breakdown</h3><table class="kv">${r.Score.Lines.map(l => `<tr><th>${esc(l.Name)}</th><td>${l.Pts.toFixed(2)} / ${l.Max.toFixed(2)}</td><td class="muted small">${esc(l.Why)}</td></tr>`).join("")}</table>`;
  for (const t of [r.H1, r.M15]) {
    if (!t?.C) continue; const c = t.C, x = c.X, i = c.I;
    h += `<h3>${t.Name} - every rule check (bar closed ${hhmm(Sessions.toSast(x.S.closeTime(i)))} SAST)</h3>`;
    for (const s of t.Setups) h += `<p class="${s.State === SetupState.Confirmed ? "pos" : s.State === SetupState.Developing ? "warnc" : "muted"}"><b>${s.Side} ${esc(s.Strategy)}: ${["none", "developing", "confirmed"][s.State]}</b></p><ul class="checks">${s.Checks.map(k => `<li class="${k.Pass ? "pos" : "muted"}">${k.Pass ? "✓" : k.Critical ? "✗" : "○"} ${esc(k.Name)}: ${esc(k.Text)}</li>`).join("")}</ul>`;
    h += `<p class="small">EMA20 ${px(x.E20[i])} · EMA50 ${px(x.E50[i])} · EMA100 ${px(x.E100[i])} · ATR(21) ${x.Atr[i].toFixed(2)} · ADX ${x.Adx[i].toFixed(1)} (+DI ${x.Pdi[i].toFixed(1)} / -DI ${x.Mdi[i].toFixed(1)}) · ROC(14) ${fmt(x.RocF[i])}% · BB width ${x.BbW[i].toFixed(4)} (median ${x.BbWMed[i].toFixed(4)}) · 20-bar high ${px(x.HiN[i])} low ${px(x.LoN[i])}</p>`;
    const lv = c.Lv; h += `<p class="small muted">Previous day ${px(lv.PrevDayLow)}-${px(lv.PrevDayHigh)} · Asia ${px(lv.AsiaLow)}-${px(lv.AsiaHigh)} · London ${px(lv.LondonLow)}-${px(lv.LondonHigh)} · resistance ${lv.Resistance.slice(0, 3).map(px).join(", ")} · support ${lv.Support.slice(0, 3).map(px).join(", ")}</p>`;
    h += `<p class="small muted">Buy gate: ${esc(t.GateBuy.TextUp)} | ${esc(t.GateBuy.TextX)} · Sell gate: ${esc(t.GateSell.TextUp)} | ${esc(t.GateSell.TextX)} · Daily 50/100/200 ladder: ${c.Ladder > 0 ? "up" : c.Ladder < 0 ? "down" : "mixed"}</p>`;
  }
  return h;
}
function dataStatus(ui: Ui, x: Extra) {
  const L = ui.live; const rows: [string, string][] = [
    ["cTrader app", L.host || "-"], ["Gold symbol", `${x.gold.name} (lot ${x.gold.lotSize} oz, step ${x.gold.volumeStep}, min ${x.gold.minVolume})`],
    ["Bars loaded", (["m5", "m15", "h1", "h4", "d1"] as const).map(p => `${p.toUpperCase()} ${L.bars.get(p)?.length ?? 0}`).join(" · ")],
    ["Dollar index", `${x.dxyLegs} of 6 currency legs available at this broker${x.dxyLegs < 6 ? " (missing small legs are left out; direction only)" : ""}`],
    ["Other markets", Array.from(L.daily.entries()).map(([k, v]) => `${k}=${v.name}`).join(", ") || "none found"],
    ["Account currency", `${x.ccy}${x.ccy !== "USD" ? ` (1 USD = ${Number.isFinite(x.accPerUsd) ? x.accPerUsd.toFixed(4) : "unknown"} ${x.ccy})` : ""}`],
    ["Spread, last hour median", Number.isFinite(x.spreadMedian) ? "$" + x.spreadMedian.toFixed(2) : "-"],
    ["Calendar", x.newsSource], ["Macro service", x.macroStatus + (x.macroAt ? ` (fetched ${hhmm(Sessions.toSast(x.macroAt))} SAST)` : "")],
  ];
  return `<table class="kv">${rows.map(([a, b]) => `<tr><th>${esc(a)}</th><td>${esc(b)}</td></tr>`).join("")}</table>`;
}
function glossary() {
  return "<ul class='small'>" + [
    "ATR: the normal size of one bar's move (21 bars). Stops and 'too far' limits are measured in ATRs.",
    "EMA 20/50/100: moving averages. Stacked 20 > 50 > 100 = uptrend order; the reverse = downtrend.",
    "ADX / DMI: ADX measures trend strength (25+ = trending); +DI above -DI = buyers in control.",
    "ROC(14): the % move over the last 14 bars - momentum and divergence.",
    "Bollinger Bands (20, 2): a channel around the 20-bar average. Narrow = compression, widening = expansion.",
    "Trend score (playbook): 1 point each for EMA order, EMA 50 rising, ROC positive and rising, ADX 25+ with DI.",
    "Trend Health Index: this dashboard's open version of Weldon's TIMID idea (his formula is secret). Strength, not direction.",
    "Market structure: higher highs and higher lows (uptrend) or lower highs and lower lows (downtrend), using swings confirmed 2 bars later.",
    "Divergence: a new price high or low that momentum does not confirm - a warning, not a signal.",
    "Neckline / failed retest: the swing level whose break and failed retest confirms a reversal.",
    "R: one unit of risk (entry to stop). 'Net' = after spread, commission and slippage.",
    "Real yield: 10-year Treasury yield minus expected inflation. Falling real yields have historically helped gold.",
    "COT: the CFTC's weekly report on how speculators are positioned in COMEX gold (Tuesday data, released Friday).",
    "SAST: South African Standard Time, UTC+2, no daylight saving.",
  ].map(s => `<li>${esc(s)}</li>`).join("") + "</ul>";
}

// ---------------------------------------------------------------- settings panel (built once so typing is never interrupted)
function wire(ui: Ui) {
  document.addEventListener("click", e => {
    const b = (e.target as HTMLElement).closest("[data-help]") as HTMLElement | null; if (!b) return;
    const id = b.dataset.help!, el = document.getElementById("help-" + id); if (!el) return; el.classList.toggle("hidden");
    if (el.classList.contains("hidden")) open.delete("help:" + id); else open.add("help:" + id);
  });
  document.addEventListener("toggle", e => { const d = e.target as HTMLDetailsElement; if (d.dataset?.id) { if (d.open) open.add("exp:" + d.dataset.id); else open.delete("exp:" + d.dataset.id); } }, true);
  const host = document.getElementById("settings")!; const p = ui.prefs;
  const num = (k: keyof Prefs, label: string, step = "0.05") => `<label>${esc(label)} <input type="number" step="${step}" data-k="${k}" value="${esc(p[k])}"></label>`;
  const box = (k: keyof Prefs, label: string) => `<label class="chk"><input type="checkbox" data-k="${k}" ${p[k] ? "checked" : ""}> ${esc(label)}</label>`;
  host.innerHTML = `<details data-id="settings"><summary>⚙ Settings</summary><div class="detbody settings">
    ${box("notify", "In-app alerts")} ${box("sound", "Alert sound")} ${box("lny", "London / New York window only (tested: helps)")}
    ${num("risk", "Risk per trend trade %")} ${num("riskRev", "Risk per reversal trade %")} ${num("daily", "Daily loss brake %")} ${num("minScore", "Minimum score to confirm", "0.5")}
    ${num("commUsdPerLotRt", "Commission per lot, round trip (USD)", "0.5")}
    <div>Setups: ${box("a", "A breakout")} ${box("a15", "A on M15")} ${box("b", "B first pullback")} ${box("c", "C reversal")}</div>
    <div>Essential data (missing = no confirmation): ${box("reqCal", "calendar")} ${box("reqDxy", "dollar index")} ${box("reqSil", "silver")} ${box("reqY", "US yields")}</div>
    <label>Macro service address <input type="text" data-k="macroUrl" value="${esc(p.macroUrl)}"></label>
    <label>Symbol names (e.g. gold=XAUUSD;oil=XTIUSD) <input type="text" data-k="map" value="${esc(Object.entries(p.map).map(([a, b]) => a + "=" + b).join(";"))}"></label>
    <button id="save">Save</button> <span id="saved" class="muted small"></span>
    <p class="muted small">Defaults are your playbook's demo-test values: 0.25% per trend trade, 0.10% per reversal, 0.25% total open gold risk, daily brake 0.75% or 3 losing trades, weekly pause 2%, no trades 15 min either side of high-impact US news. Symbol-name changes apply after reloading.</p></div></details>`;
  document.getElementById("save")!.addEventListener("click", () => {
    const np: any = { ...ui.prefs };
    host.querySelectorAll<HTMLInputElement>("input[data-k]").forEach(inp => {
      const k = inp.dataset.k!; if (inp.type === "checkbox") np[k] = inp.checked;
      else if (k === "map") np.map = Object.fromEntries(inp.value.split(";").map(s => s.split("=")).filter(a => a.length === 2).map(([a, b]) => [a.trim().toLowerCase(), b.trim()]));
      else if (k === "macroUrl") np.macroUrl = inp.value.trim();
      else { const v = parseFloat(inp.value); if (Number.isFinite(v) && v >= 0) np[k] = v; }
    });
    np.risk = Math.min(np.risk, 2); np.riskRev = Math.min(np.riskRev, 2); np.minScore = Math.min(np.minScore, 10);
    ui.setPrefs(np); ui.prefs = np; document.getElementById("saved")!.textContent = "saved";
  });
}

// ---------------------------------------------------------------- alerts
export function toast(title: string, body: string, kind: string, sound: boolean) {
  const box = document.getElementById("toasts")!; const el = document.createElement("div"); el.className = "toast " + kind;
  el.innerHTML = `<b>${esc(title)}</b><div>${esc(body)}</div>`; el.addEventListener("click", () => el.remove()); box.prepend(el);
  setTimeout(() => el.remove(), 60000);
  if (sound) { try { const a = new AudioContext(), o = a.createOscillator(), g = a.createGain(); o.frequency.value = kind === "good" ? 880 : 520; g.gain.value = 0.05; o.connect(g); g.connect(a.destination); o.start(); o.stop(a.currentTime + 0.25); } catch { /* no audio */ } }
  try { if ("Notification" in window && Notification.permission === "granted") new Notification(title, { body }); } catch { /* not available in cTrader WebView */ }
}
export { f2 };
