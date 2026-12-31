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

## Deploy (Cloudflare Workers, free)
The repo deploys as a Cloudflare Worker with static assets (`wrangler.jsonc`, `worker/index.js`).
1. Cloudflare -> **Workers & Pages** -> **Create** -> **Import a repository** -> pick this repository. Defaults are fine (deploy command `npx wrangler deploy`).
2. Worker -> **Settings -> Variables and Secrets** -> add `MASSIVE_KEY` (type **Secret**) = your Massive API key.
3. Open `https://gold-command-center.<your-subdomain>.workers.dev/api/macro` - you should see JSON.

## Add it to cTrader
cTrader Web, Windows or Mac -> **Algo** -> **Plugins** -> **New** -> web-based plugin -> paste `https://gold-command-center.<your-subdomain>.workers.dev`
-> choose where it appears (e.g. a separate window / the side panel / the mobile plugin bar) -> build and enable.
With cloud sync on, it appears in all your cTrader apps signed in with the same cTrader ID.

## Rebuild after changing the source
`npm install && npm run typecheck && npm run build` - then commit `public/app.js`.
