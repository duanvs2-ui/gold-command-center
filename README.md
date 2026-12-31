# Gold Command Center

A live XAU/USD decision-support dashboard that runs **inside cTrader** (Web, Mobile, Windows and Mac) as a web-based plugin.
It reads prices, history, your account and cTrader's economic calendar through cTrader's official plugin SDK and tells you,
in plain English, whether there is a trade, where it is wrong and when to stay out. **It never places, changes or closes trades.**

Rules: Gregory T. Weldon, *Gold Trading Boot Camp* (2007), and the Gold Trading Playbook derived from it.

## What is in this repository
| Folder | What it is |
| --- | --- |
| `public/` | The dashboard (static site). `app.js` is the built bundle. |
| `functions/api/macro.js` | Cloudflare Pages Function: US yields, breakevens, GLD, GDX (Massive), CFTC COT, backup calendar. Cached 1 hour. |
| `src/` | TypeScript source. `engine.ts` is a line-by-line port of the tested C# engine. |
| `ctrader-plugin/` | The native cTrader desktop plugin (C#), same rules. |
| `csharp-harness/` | Backtest, scenario and parity harness for the C# engine, with results. |
| `test/` | Parity test (TypeScript vs C#: 14,928 checkpoints, 0 differences), next-hour test, and a test host that speaks the real SDK protocol. |

## Deploy (Cloudflare Pages, free)
1. Cloudflare dashboard -> **Workers & Pages** -> **Create** -> **Pages** -> **Connect to Git** -> pick this repository.
2. Build settings: framework **None**, build command **(leave empty)**, output directory **public**. Save and deploy.
3. **Settings -> Environment variables** (Production): add `MASSIVE_KEY` = your Massive API key, type **Secret**. Redeploy.
4. Open `https://<your-project>.pages.dev/api/macro` - you should see JSON with yields and COT.

## Add it to cTrader
cTrader Web, Windows or Mac -> **Algo** -> **Plugins** -> **New** -> web-based plugin -> paste `https://<your-project>.pages.dev`
-> choose where it appears (e.g. a separate window / the side panel / the mobile plugin bar) -> build and enable.
With cloud sync on, it appears in all your cTrader apps signed in with the same cTrader ID.

## Rebuild after changing the source
`npm install && npm run typecheck && npm run build` - then commit `public/app.js`.
