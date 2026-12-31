// Finds the broker's own name for a symbol, so the same bot works at Spotware, FP Markets and others.
// Handles spacing/punctuation ("US 500" vs "US500"), broker suffixes ("EURUSD.r", "XAUUSD+", "GER40.cash")
// and common alternative names (GERMANY 40 = GER40 = DE40, US TECH 100 = NAS100 = USTEC, XAUUSD = GOLD ...).
// Pure C#: pass in the list of names the broker offers (foreach over Symbols).
using System;
using System.Collections.Generic;
using System.Linq;

namespace FxIntel.Core
{
    public static class SymbolResolver
    {
        static readonly string[][] Aliases =
        {
            new[] { "US500", "SPX500", "SP500", "USSPX500", "SPX" },
            new[] { "US30", "DJ30", "WS30", "DOW30", "USA30", "WALLST30" },
            new[] { "USTECH100", "NAS100", "USTEC", "US100", "NDX100", "NASDAQ100", "USTECH" },
            new[] { "US2000", "RUSSELL2000", "RTY", "US2000CASH" },
            new[] { "GERMANY40", "GER40", "DE40", "DAX40", "GER30", "DE30", "DAX" },
            new[] { "UK100", "FTSE100", "UKX" },
            new[] { "FRANCE40", "FRA40", "FR40", "CAC40", "F40" },
            new[] { "SPAIN35", "ESP35", "SPA35", "IBEX35", "ES35" },
            new[] { "JAPAN225", "JP225", "JPN225", "NIKKEI225", "NI225", "J225" },
            new[] { "EUROPE50", "EU50", "EUSTX50", "STOXX50", "ESTX50", "EUSTOXX50" },
            new[] { "SWITZERLAND20", "SWI20", "CH20", "SMI20", "SUI20" },
            new[] { "NETHERLANDS25", "NETH25", "NL25", "AEX25", "AEX" },
            new[] { "ITALY40", "IT40", "ITA40", "FTSEMIB" },
            new[] { "AUSTRALIA200", "AUS200", "AU200", "ASX200" },
            new[] { "HONGKONG50", "HK50", "HSI50", "HSI" },
            new[] { "XAUUSD", "GOLD", "XAUUSDX" },
            new[] { "XAGUSD", "SILVER" },
            new[] { "XPTUSD", "PLATINUM", "XPTUSDX" },
            new[] { "XPDUSD", "PALLADIUM", "XPDUSDX" },
            new[] { "XCUUSD", "COPPER", "XCU", "HGCOPPER", "COPPERUSD" },
            new[] { "BTCUSD", "BITCOIN", "XBTUSD", "BTCUSDT" },
            new[] { "ETHUSD", "ETHEREUM", "ETHUSDT" },
        };

        static readonly string[] Suffixes = { "", "R", "RAW", "PRO", "ECN", "STD", "M", "C", "I", "X", "CASH", "SPOT", "FX", "CFD", "MINI", "N", "Z", "A", "B" };

        static readonly string[] Coins = { "BTC", "XBT", "ETH", "SOL", "XRP", "LTC", "BCH", "ADA", "DOGE", "DOT", "LINK", "BNB", "AVAX", "XLM", "TRX",
            "MATIC", "POL", "UNI", "SHIB", "PEPE", "TON", "ATOM", "NEAR", "APT", "ARB", "SUI", "ICP", "FIL", "ETC", "XTZ", "EOS", "AAVE", "ALGO",
            "XMR", "ZEC", "DASH", "NEO", "MKR", "COMP", "SAND", "MANA", "AXS", "GRT", "HBAR", "VET", "EGLD", "FTM", "INJ", "RNDR", "RENDER",
            "KAS", "WIF", "BONK", "FLOKI", "TAO", "SEI", "TIA", "JUP", "STX", "IMX", "CRV", "SNX", "1INCH", "BAT", "ENJ", "CHZ", "KSM", "QTUM",
            "ZIL", "ONT", "IOTA", "THETA", "XEC", "TRUMP", "HYPE", "ENA", "ONDO", "WLD", "LDO", "BERA", "EMC", "BTG", "GLM", "OMG", "ZRX", "YFI", "SUSHI" };
        static readonly string[] CryptoQuotes = { "USD", "USDT", "USDC", "EUR", "GBP", "JPY", "AUD" };

        /// <summary>True for a coin quoted in a currency (ADAUSD, SOL/USD, XRPUSDT...). Not for coin/coin crosses.</summary>
        public static bool IsCrypto(string name, out string coin)
        {
            coin = null;
            string u = Compact(name);
            foreach (var c in Coins.OrderByDescending(x => x.Length))
                if (u.StartsWith(c))
                {
                    string rest = u.Substring(c.Length);
                    foreach (var q in CryptoQuotes)
                        if (rest == q || (rest.StartsWith(q) && Suffixes.Contains(rest.Substring(q.Length)))) { coin = c == "XBT" ? "BTC" : c; return true; }
                }
            return false;
        }

        public static string Compact(string s)
        {
            return new string((s ?? "").ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
        }

        /// <summary>Returns the broker's name for `wanted`, or null if nothing sensible matches.</summary>
        public static string Resolve(string wanted, IEnumerable<string> available)
        {
            var list = available.ToList();
            string w = Compact(wanted);
            if (w.Length == 0) return null;
            // 1) exact name
            var exact = list.FirstOrDefault(n => string.Equals(n, wanted.Trim(), StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact;
            // candidate compact names: the wanted one plus its aliases
            var cands = new List<string> { w };
            foreach (var g in Aliases) if (g.Contains(w)) cands.AddRange(g.Where(x => x != w));
            // 2) same letters ignoring spaces/punctuation, in alias order
            foreach (var c in cands)
            {
                var hit = list.FirstOrDefault(n => Compact(n) == c);
                if (hit != null) return hit;
            }
            // 3) with a broker suffix ("EURUSD.r", "GER40cash", "XAUUSD+") - shortest name wins
            foreach (var c in cands)
            {
                var hits = list.Where(n => { var k = Compact(n); return k.StartsWith(c) && Suffixes.Contains(k.Substring(c.Length)); })
                               .OrderBy(n => n.Length).ToList();
                if (hits.Count > 0) return hits[0];
            }
            return null;
        }
    }
}
