using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace FxIntel.Core
{
    /// <summary>
    /// Parser for the public Forex Factory weekly calendar feed (published via Fair Economy):
    ///   https://nfs.faireconomy.media/ff_calendar_thisweek.json
    /// Each object has title, country (currency code), date (ISO 8601 WITH a UTC offset, e.g. ...T19:35:00-05:00),
    /// impact (High / Medium / Low / Holiday), forecast, previous.
    /// The feed is unofficial: it can change or disappear, so callers must handle an empty result.
    /// A small hand-written JSON reader is used so the engine has no package dependencies.
    /// </summary>
    public static class ForexFactoryFeed
    {
        public const string ThisWeekUrl = "https://nfs.faireconomy.media/ff_calendar_thisweek.json";

        public static List<NewsEvent> Parse(string json, List<string> warnings)
        {
            var events = new List<NewsEvent>();
            if (string.IsNullOrEmpty(json)) return events;
            List<Dictionary<string, string>> objects;
            try { objects = ReadArrayOfFlatObjects(json); }
            catch (Exception ex) { if (warnings != null) warnings.Add("calendar feed not understood: " + ex.Message); return events; }
            foreach (var o in objects)
            {
                string title, cur, date, impact;
                o.TryGetValue("title", out title);
                o.TryGetValue("country", out cur);
                o.TryGetValue("date", out date);
                o.TryGetValue("impact", out impact);
                if (string.IsNullOrEmpty(date) || string.IsNullOrEmpty(cur)) continue;
                DateTimeOffset dto;
                // Require an explicit offset: a time without a zone could put blackouts at the wrong hour.
                if (!DateTimeOffset.TryParseExact(date, new[] { "yyyy-MM-ddTHH:mm:sszzz", "yyyy-MM-ddTHH:mmzzz", "yyyy-MM-ddTHH:mm:ss.fffzzz" },
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out dto))
                {
                    if (date.EndsWith("Z") && DateTimeOffset.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out dto)) { }
                    else { if (warnings != null) warnings.Add("calendar event skipped (no time zone): " + title); continue; }
                }
                events.Add(new NewsEvent { TimeUtc = dto.UtcDateTime, Currency = cur.Trim().ToUpperInvariant(), Impact = (impact ?? "").Trim(), Title = (title ?? "").Trim() });
            }
            events.Sort((a, b) => a.TimeUtc.CompareTo(b.TimeUtc));
            return events;
        }

        /// <summary>Writes events as the CSV format NewsCalendar reads, so the last good download survives restarts.</summary>
        public static void SaveCache(string path, List<NewsEvent> events, DateTime fetchedUtc)
        {
            var lines = new List<string> { "# Auto-downloaded from the Forex Factory weekly feed at " + fetchedUtc.ToString("yyyy-MM-dd HH:mm") + " UTC. Overwritten on each download." };
            foreach (var e in events)
                lines.Add(e.TimeUtc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + "," + e.Currency + "," + e.Impact + "," + e.Title.Replace(",", " "));
            File.WriteAllLines(path, lines.ToArray());
        }

        // ---- minimal JSON reader: an array of objects whose values are strings, numbers, booleans or null
        static List<Dictionary<string, string>> ReadArrayOfFlatObjects(string s)
        {
            int i = 0;
            var list = new List<Dictionary<string, string>>();
            Skip(s, ref i);
            Expect(s, ref i, '[');
            Skip(s, ref i);
            if (Peek(s, i) == ']') return list;
            while (true)
            {
                Skip(s, ref i);
                list.Add(ReadObject(s, ref i));
                Skip(s, ref i);
                char c = Next(s, ref i);
                if (c == ']') break;
                if (c != ',') throw new FormatException("expected , or ] at " + i);
            }
            return list;
        }

        static Dictionary<string, string> ReadObject(string s, ref int i)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Expect(s, ref i, '{');
            Skip(s, ref i);
            if (Peek(s, i) == '}') { i++; return d; }
            while (true)
            {
                Skip(s, ref i);
                string key = ReadString(s, ref i);
                Skip(s, ref i);
                Expect(s, ref i, ':');
                Skip(s, ref i);
                d[key] = ReadValue(s, ref i);
                Skip(s, ref i);
                char c = Next(s, ref i);
                if (c == '}') break;
                if (c != ',') throw new FormatException("expected , or } at " + i);
            }
            return d;
        }

        static string ReadValue(string s, ref int i)
        {
            char c = Peek(s, i);
            if (c == '"') return ReadString(s, ref i);
            if (c == '{' || c == '[')
            {   // nested value: skip it, keep raw text
                int depth = 0, start = i; bool inStr = false;
                for (; i < s.Length; i++)
                {
                    char ch = s[i];
                    if (inStr) { if (ch == '\\') i++; else if (ch == '"') inStr = false; continue; }
                    if (ch == '"') inStr = true;
                    else if (ch == '{' || ch == '[') depth++;
                    else if (ch == '}' || ch == ']') { depth--; if (depth == 0) { i++; break; } }
                }
                return s.Substring(start, i - start);
            }
            int st = i;
            while (i < s.Length && ",}] \t\r\n".IndexOf(s[i]) < 0) i++;
            var raw = s.Substring(st, i - st);
            return raw == "null" ? null : raw;
        }

        static string ReadString(string s, ref int i)
        {
            Expect(s, ref i, '"');
            var sb = new StringBuilder();
            while (true)
            {
                if (i >= s.Length) throw new FormatException("unterminated string");
                char c = s[i++];
                if (c == '"') break;
                if (c != '\\') { sb.Append(c); continue; }
                char e = s[i++];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u': sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber)); i += 4; break;
                    default: sb.Append(e); break; // \" \\ \/
                }
            }
            return sb.ToString();
        }

        static void Skip(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }
        static char Peek(string s, int i) { if (i >= s.Length) throw new FormatException("unexpected end"); return s[i]; }
        static char Next(string s, ref int i) { if (i >= s.Length) throw new FormatException("unexpected end"); return s[i++]; }
        static void Expect(string s, ref int i, char c) { if (Next(s, ref i) != c) throw new FormatException("expected '" + c + "' at " + (i - 1)); }
    }
}
