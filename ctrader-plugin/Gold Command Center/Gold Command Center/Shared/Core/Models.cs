using System;
using System.Collections.Generic;

namespace FxIntel.Core
{
    public enum Direction { Long = 1, Short = -1 }

    public enum StructureState { Uptrend, Downtrend, Range, TransitionUp, TransitionDown, Unknown }

    public enum SetupType { Continuation, Reversal, Breakout }

    public enum Verdict { NoTrade, Watch, Moderate, Strong, Exceptional }

    /// <summary>OHLC bar series, oldest first. Only CLOSED bars should be passed in.</summary>
    public sealed class BarSeries
    {
        public readonly DateTime[] OpenTime;
        public readonly double[] Open, High, Low, Close;
        public readonly TimeSpan BarLength;

        public BarSeries(DateTime[] t, double[] o, double[] h, double[] l, double[] c, TimeSpan barLength)
        {
            if (t.Length != o.Length || o.Length != h.Length || h.Length != l.Length || l.Length != c.Length)
                throw new ArgumentException("Series lengths differ");
            OpenTime = t; Open = o; High = h; Low = l; Close = c; BarLength = barLength;
        }

        public int Count { get { return Close.Length; } }
        public DateTime CloseTime(int i) { return OpenTime[i] + BarLength; }
        public double Range(int i) { return High[i] - Low[i]; }
        public double Body(int i) { return Math.Abs(Close[i] - Open[i]); }
        public double UpperShadow(int i) { return High[i] - Math.Max(Open[i], Close[i]); }
        public double LowerShadow(int i) { return Math.Min(Open[i], Close[i]) - Low[i]; }
        public bool IsBull(int i) { return Close[i] > Open[i]; }
        public bool IsBear(int i) { return Close[i] < Open[i]; }

        /// <summary>Index of the last bar whose close time is at or before the given time, or -1.</summary>
        public int LastClosedAtOrBefore(DateTime time)
        {
            int lo = 0, hi = Count - 1, ans = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (CloseTime(mid) <= time) { ans = mid; lo = mid + 1; } else hi = mid - 1;
            }
            return ans;
        }
    }

    public sealed class SymbolInfo
    {
        public string Name;          // e.g. "EURUSD"
        public string BaseCurrency;  // "EUR"
        public string QuoteCurrency; // "USD"
        public double PipSize;       // 0.0001 or 0.01
        public double SpreadPips;    // live spread
        public double CommissionPipsRoundTrip; // commission expressed in pips for a round trip
        public double PipValuePerUnit;         // account currency per pip per 1 unit of volume
        public double VolumeMin = 1000, VolumeStep = 1000;
    }

    public sealed class ScoreLine
    {
        public string Component;
        public double Points;
        public double MaxPoints;
        public string Reason;
        public ScoreLine(string component, double points, double max, string reason)
        { Component = component; Points = points; MaxPoints = max; Reason = reason; }
        public override string ToString() { return string.Format("{0}: {1:0}/{2:0} - {3}", Component, Points, MaxPoints, Reason); }
    }

    public sealed class GateResult
    {
        public string Name;
        public bool Passed;
        public string Detail;
        public GateResult(string name, bool passed, string detail) { Name = name; Passed = passed; Detail = detail; }
    }

    public sealed class Zone
    {
        public double Lower, Upper;
        public int Touches;
        public int LastTouchIndex;
        public bool FromHigherTimeframe; // H1/H4 zone projected onto the analysis
        public string Timeframe;
        public double Strength;          // 0..1
        public bool IsRoundNumber;
        public bool NearEma;
        public double Mid { get { return (Lower + Upper) / 2; } }
        public bool Contains(double price, double tolerance) { return price >= Lower - tolerance && price <= Upper + tolerance; }
        public override string ToString() { return string.Format("{0} zone {1:0.00000}-{2:0.00000} ({3} touches, str {4:0.00})", Timeframe, Lower, Upper, Touches, Strength); }
    }

    public sealed class PatternHit
    {
        public string Name;
        public Direction Direction;
        public SetupType Setup;
        public int Index;          // index of the last bar of the pattern
        public double Quality;     // 0..1
        public double TriggerHigh, TriggerLow; // extremes used for entry and stop
        public List<string> Notes = new List<string>();
        public override string ToString() { return string.Format("{0} ({1}, q={2:0.00})", Name, Direction, Quality); }
    }

    public sealed class TimeframeView
    {
        public string Name;
        public int Index;            // evaluated bar index
        public StructureState State;
        public double Ema20, Ema50, Ema200, Ema50Slope;
        public double Adx, Atr, AtrPercentile, Rsi, BbWidthPercentile;
        public double Close;
        public int EmaAlignment;     // +1 bullish stack, -1 bearish stack, 0 mixed
        public List<Zone> Zones = new List<Zone>();
        public string Describe()
        {
            return string.Format("{0}: {1}, EMA {2}, ADX {3:0}, RSI {4:0}", Name, State,
                EmaAlignment > 0 ? "bull stack" : EmaAlignment < 0 ? "bear stack" : "mixed", Adx, Rsi);
        }
    }

    public sealed class TradeTicket
    {
        public double Entry, StopLoss, TakeProfit;
        public double StopPips, TargetPips, RiskReward;
        public double CostShareOfStop;   // (spread + commission) / stop
        public double Units;             // suggested volume in units, 0 if account data unavailable
        public double RiskAmount;
    }

    public sealed class Opportunity
    {
        public string Symbol;
        public Direction Direction;
        public SetupType Setup;
        public bool CounterTrend;   // against the H4 bias: needs the higher threshold
        public DateTime BarCloseTime;
        public double Score;
        public Verdict Verdict;
        public PatternHit Trigger;
        public Zone Zone;
        public TradeTicket Ticket;
        public List<ScoreLine> Lines = new List<ScoreLine>();
        public List<string> Against = new List<string>();
        public List<string> Rejections = new List<string>(); // reasons the setup was rejected after scoring
        public bool IsActionable { get { return Verdict >= Verdict.Moderate && Rejections.Count == 0 && Ticket != null; } }
    }

    public sealed class PairAnalysis
    {
        public string Symbol;
        public DateTime EvaluatedAt;
        public TimeframeView M15, H1, H4;
        public List<GateResult> Gates = new List<GateResult>();
        public Opportunity BestLong, BestShort;
        public string Condition;   // "Trending up", "Ranging", ...
        public bool GatesPassed
        {
            get { foreach (var g in Gates) if (!g.Passed) return false; return true; }
        }
        public string NoTradeReason
        {
            get
            {
                var r = new List<string>();
                foreach (var g in Gates) if (!g.Passed) r.Add(g.Name + ": " + g.Detail);
                return string.Join("; ", r.ToArray());
            }
        }
    }
}
