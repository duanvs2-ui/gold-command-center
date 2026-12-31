// Cloudflare Pages Function: GET /api/macro
// Fetches and caches the slow-moving data the dashboard cannot get from cTrader:
//   Massive (free key): US 3-month / 2-year / 10-year yields, 10-year breakeven inflation, GLD and GDX daily bars
//   CFTC (free, no key): COMEX gold Commitments of Traders (speculators' net position, open interest)
//   Forex Factory weekly calendar (backup for the cTrader calendar)
// The Massive key is a secret environment variable (MASSIVE_KEY) set in Cloudflare - it never reaches any device.
const TTL = 60 * 60;            // cache for 1 hour (yields and COT change once a day / once a week)

export async function onRequest(context) {
  const cache = caches.default, key = new Request(new URL("/api/macro?v=1&k=" + (context.env.MASSIVE_KEY ? "1" : "0"), context.request.url).toString());
  const hit = await cache.match(key); if (hit) return hit;
  const out = { status: "", newsStatus: "", y2: [], y10: [], y3m: [], be10: [], gld: [], gldVol: [], gdx: [], cotNet: [], cotOi: [], news: [] };
  const notes = [], key_ = context.env.MASSIVE_KEY;
  const day = (d) => d.toISOString().slice(0, 10), now = new Date();
  const get = async (url, init) => { const r = await fetch(url, init); if (!r.ok) throw new Error("HTTP " + r.status); return r.json(); };
  if (key_) {
    const base = "https://api.massive.com", k = "&apiKey=" + encodeURIComponent(key_);
    const from420 = day(new Date(now - 420 * 864e5)), from520 = day(new Date(now - 520 * 864e5)), from300 = day(new Date(now - 300 * 864e5)), to = day(now);
    const jobs = [
      get(`${base}/fed/v1/treasury-yields?date.gte=${from420}&sort=date.asc&limit=500${k}`).then(j => { for (const r of j.results || []) { if (r.yield_2_year != null) out.y2.push([r.date, r.yield_2_year]); if (r.yield_10_year != null) out.y10.push([r.date, r.yield_10_year]); if (r.yield_3_month != null) out.y3m.push([r.date, r.yield_3_month]); } }),
      get(`${base}/fed/v1/inflation-expectations?date.gte=${from520}&sort=date.asc&limit=500${k}`).then(j => { for (const r of j.results || []) if (r.market_10_year != null) out.be10.push([r.date, r.market_10_year]); }),
      get(`${base}/v2/aggs/ticker/GLD/range/1/day/${from300}/${to}?adjusted=true&sort=asc&limit=500${k}`).then(j => { for (const r of j.results || []) { const d = day(new Date(r.t + 6 * 36e5)); out.gld.push([d, r.c]); out.gldVol.push([d, r.v]); } }),
      get(`${base}/v2/aggs/ticker/GDX/range/1/day/${from300}/${to}?adjusted=true&sort=asc&limit=500${k}`).then(j => { for (const r of j.results || []) out.gdx.push([day(new Date(r.t + 6 * 36e5)), r.c]); }),
    ];
    const names = ["yields", "breakevens", "GLD", "GDX"];
    (await Promise.allSettled(jobs)).forEach((r, i) => { if (r.status === "rejected") notes.push(`Massive ${names[i]} failed (${r.reason.message})`); });
  } else notes.push("no MASSIVE_KEY set in Cloudflare - yields, GLD and GDX unavailable");
  try {
    const rows = await get("https://publicreporting.cftc.gov/resource/6dca-aqww.json?cftc_contract_market_code=088691&$order=report_date_as_yyyy_mm_dd%20DESC&$limit=170");
    for (const r of rows.reverse()) { const d = String(r.report_date_as_yyyy_mm_dd || "").slice(0, 10); const l = +r.noncomm_positions_long_all, s = +r.noncomm_positions_short_all, oi = +r.open_interest_all; if (d && Number.isFinite(l) && Number.isFinite(s)) out.cotNet.push([d, l - s]); if (d && Number.isFinite(oi)) out.cotOi.push([d, oi]); }
  } catch (e) { notes.push("CFTC failed (" + e.message + ")"); }
  try {
    const ff = await get("https://nfs.faireconomy.media/ff_calendar_thisweek.json", { headers: { "User-Agent": "Mozilla/5.0 GoldCommandCenter" } });
    for (const e of ff) if (e.country === "USD") out.news.push({ t: new Date(e.date).toISOString(), title: e.title, ccy: "USD", impact: e.impact });
    out.newsStatus = `Forex Factory backup calendar, ${out.news.length} US events`;
  } catch (e) { out.newsStatus = "backup calendar failed (" + e.message + ")"; }
  out.status = notes.length ? notes.join("; ") : `updated ${now.toISOString().slice(11, 16)} UTC`;
  const res = new Response(JSON.stringify(out), { headers: { "content-type": "application/json", "cache-control": `public, max-age=${TTL}`, "access-control-allow-origin": "*" } });
  context.waitUntil(cache.put(key, res.clone()));
  return res;
}
