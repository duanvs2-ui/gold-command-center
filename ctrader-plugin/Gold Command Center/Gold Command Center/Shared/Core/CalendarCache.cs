// Forex Factory calendar with a shared, saved copy.
// The free feed allows only a couple of requests every few minutes per computer. With the plugin, the bots and
// the exporter all asking (and every rebuild asking again) it starts answering with a "rate limited" page instead
// of the JSON. So: every FxIntel algo first uses the copy saved by any of them (cTrader LocalStorage, device
// scope), downloads at most every 4 hours, and keeps the last good calendar if a download fails.
// Pure C#: the cTrader calls are passed in as delegates.
using System;
using System.Collections.Generic;

namespace FxIntel.Core
{
    public sealed class CalendarCache
    {
        public const string Url = "https://nfs.faireconomy.media/ff_calendar_thisweek.json";
        const string KeyBody = "FxIntelFFBody", KeyTime = "FxIntelFFUtc";
        static readonly TimeSpan RefreshEvery = TimeSpan.FromHours(4), RetryAfterFail = TimeSpan.FromMinutes(10);

        readonly Func<string, Tuple<bool, int, string>> _get;   // url -> (ok, status, body)
        readonly Func<string, string> _load;                   // LocalStorage get (null if missing)
        readonly Action<string, string> _save;                 // LocalStorage set + flush
        DateTime _lastTry = DateTime.MinValue;
        bool _triedSaved;

        public NewsCalendar News { get; private set; }
        public DateTime FetchedUtc { get; private set; }
        public string Status { get; private set; }

        public CalendarCache(Func<string, Tuple<bool, int, string>> get, Func<string, string> load, Action<string, string> save)
        {
            _get = get; _load = load; _save = save; Status = "loading calendar";
        }

        static string Sast(DateTime u) { return u.AddHours(2).ToString("ddd HH:mm"); }

        bool TryUse(string body, DateTime fetched)
        {
            if (string.IsNullOrEmpty(body)) return false;
            var ev = ForexFactoryFeed.Parse(body, new List<string>());
            if (ev.Count == 0) return false;
            News = NewsCalendar.FromEvents(ev, "Forex Factory");
            FetchedUtc = fetched;
            return true;
        }

        /// <summary>Call often; it only goes to the internet when the saved copy is old.</summary>
        public void Update(DateTime nowUtc)
        {
            if (!_triedSaved)
            {
                _triedSaved = true;
                try
                {
                    string b = _load(KeyBody), t = _load(KeyTime); long ticks;
                    if (b != null && t != null && long.TryParse(t, out ticks) && TryUse(b, new DateTime(ticks, DateTimeKind.Utc)))
                        Status = "calendar from saved copy (" + Sast(FetchedUtc) + " SAST)";
                }
                catch { }
            }
            bool stale = News == null || nowUtc - FetchedUtc > RefreshEvery || ThisWeekRolled(nowUtc);
            if (!stale || nowUtc - _lastTry < RetryAfterFail) return;
            _lastTry = nowUtc;
            string why;
            try
            {
                var r = _get(Url);
                if (!r.Item1) why = "HTTP " + r.Item2;
                else if (TryUse(r.Item3, nowUtc))
                {
                    try { _save(KeyBody, r.Item3); _save(KeyTime, nowUtc.Ticks.ToString()); } catch { }
                    Status = "calendar updated " + Sast(nowUtc) + " SAST";
                    return;
                }
                else why = LooksLimited(r.Item3) ? "Forex Factory rate limit, will retry" : "unexpected reply: " + Snippet(r.Item3);
            }
            catch (Exception ex) { why = ex.Message; }
            Status = News != null ? "calendar from " + Sast(FetchedUtc) + " SAST (refresh failed: " + why + ")"
                                  : "calendar unavailable (" + why + "), retrying every 10 min";
        }

        // the feed is "this week" (Sunday-start, New York time): a copy from last week must be refreshed
        bool ThisWeekRolled(DateTime nowUtc)
        {
            Func<DateTime, DateTime> weekStart = u => { var ny = u.AddHours(-5); return ny.Date.AddDays(-(int)ny.DayOfWeek); };
            return weekStart(nowUtc) != weekStart(FetchedUtc);
        }

        static bool LooksLimited(string b)
        {
            if (b == null) return false;
            var l = b.ToLowerInvariant();
            return l.Contains("rate limit") || l.Contains("too many") || l.Contains("request denied") || l.Contains("<html");
        }

        static string Snippet(string b)
        {
            if (string.IsNullOrEmpty(b)) return "(empty)";
            var s = b.Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length > 60 ? s.Substring(0, 60) + "..." : s;
        }
    }
}
