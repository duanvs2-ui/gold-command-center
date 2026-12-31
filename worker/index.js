// Cloudflare Worker entry: serves the dashboard from /public and the macro data service at /api/macro.
import { onRequest } from "../functions/api/macro.js";

export default {
  async fetch(request, env, ctx) {
    const url = new URL(request.url);
    if (url.pathname === "/api/macro") {
      return onRequest({ request, env, waitUntil: (p) => ctx.waitUntil(p) });
    }
    return env.ASSETS.fetch(request);
  },
};
