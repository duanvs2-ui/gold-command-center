// Finds the broker's own name for a market (same idea as the cTrader plugin's SymbolResolver).
const ALIASES: string[][] = [
  ["XAUUSD", "GOLD", "XAUUSDX"], ["XAGUSD", "SILVER"], ["XCUUSD", "COPPER", "XCU", "HGCOPPER", "COPPERUSD"],
  ["US500", "SPX500", "SP500", "USSPX500", "SPX"],
  ["XBRUSD", "BRENT", "UKOIL", "SPOTBRENT", "BRENTOIL"], ["XTIUSD", "WTI", "USOIL", "SPOTCRUDE", "CRUDEOIL", "WTIUSD"],
];
const SUFFIXES = ["", "R", "RAW", "PRO", "ECN", "STD", "M", "C", "I", "X", "CASH", "SPOT", "FX", "CFD", "MINI", "N", "Z", "A", "B"];
export const compact = (s: string) => s.toUpperCase().replace(/[^A-Z0-9]/g, "");

export function resolve(wanted: string, names: string[], override?: string): string | null {
  if (override) { const o = names.find(n => n === override.trim()) ?? names.find(n => compact(n) === compact(override)); if (o) return o; }
  const group = ALIASES.find(g => g.includes(compact(wanted))) ?? [compact(wanted)];
  const byCompact = new Map<string, string>(); for (const n of names) if (!byCompact.has(compact(n))) byCompact.set(compact(n), n);
  for (const a of group) { const hit = byCompact.get(a); if (hit) return hit; }
  for (const a of group) for (const suf of SUFFIXES) { const hit = byCompact.get(a + suf); if (hit) return hit; }
  return null;
}
