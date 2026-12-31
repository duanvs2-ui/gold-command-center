// Gold Command Center - position size, costs and account limits (playbook p.9). Uses the broker's own symbol specification.
using System;

namespace FxIntel.GoldCommand
{
    /// <summary>Broker symbol specification copied from cTrader's Symbol object (account-currency aware).</summary>
    public sealed class SymbolSpec
    {
        public double PipSize = 0.01, PipValue = 0.01;     // PipValue = account currency per pip for ONE unit (cTrader Symbol.PipValue)
        public double LotSize = 100, VolMin = 1, VolStep = 1, VolMax = 1e9;
        public double Commission; public int CommissionType;   // cTrader SymbolCommissionType: 0 USD per million USD volume, 1 USD per lot, 2 % of volume, 3 quote currency per lot
        public double ManualCommissionPerLotRoundTrip = -1;   // user override in ACCOUNT currency (-1 = use the broker's figure)
        public string AccountCurrency = "USD";
        public Func<int, double, double> EstimatedMargin;      // (direction, units) -> account currency; null in the harness
        /// <summary>Account currency per 1 USD of gold price move per unit (XAUUSD is quoted in USD, so this is the USD->account rate).</summary>
        public double AccPerUsdPerUnit { get { return PipSize > 0 ? PipValue / PipSize : double.NaN; } }
        /// <summary>Commission per unit (oz) for a round trip, expressed in USD per oz, at a given price.</summary>
        public double CommissionUsdPerOzRoundTrip(double price)
        {
            if (ManualCommissionPerLotRoundTrip >= 0) return ManualCommissionPerLotRoundTrip / LotSize / AccPerUsdPerUnit;
            double perSide;
            switch (CommissionType)
            {
                case 0: perSide = Commission * price / 1e6; break;            // USD per million USD traded
                case 1: perSide = Commission / LotSize; break;                // USD per lot
                case 2: perSide = Commission / 100.0 * price; break;          // percent of traded value
                case 3: perSide = Commission / LotSize; break;                // quote currency (USD for XAUUSD) per lot
                default: perSide = 0; break;
            }
            return 2 * perSide;
        }
    }

    public sealed class SizeResult
    {
        public double Units, Lots, LossAtStop, RiskBudget, MarginEstimate = double.NaN, NetR; public bool Ok; public string Note;
    }

    public static class Risk
    {
        /// <summary>Size = risk budget / ((stop distance + round-trip cost per oz) x account-per-USD), rounded DOWN to the volume step.
        /// Rejected if the broker's minimum volume would already exceed the budget.</summary>
        public static SizeResult Size(SymbolSpec s, double equity, double riskPct, double entry, double stop, double costPerOz, int dir)
        {
            var r = new SizeResult(); r.RiskBudget = equity * riskPct / 100.0;
            double perUnit = (Math.Abs(entry - stop) + costPerOz) * s.AccPerUsdPerUnit;
            if (!(perUnit > 0) || !(r.RiskBudget > 0)) { r.Note = "cannot size: missing price or account data"; return r; }
            double raw = r.RiskBudget / perUnit, units = Math.Floor(raw / s.VolStep + 1e-9) * s.VolStep;
            units = Math.Min(units, s.VolMax);
            if (units < s.VolMin) { r.Note = string.Format("the smallest allowed size ({0} oz = {1:0.##} lots) would risk {2:0.00} {3}, more than the {4:0.00} {3} budget - pass", s.VolMin, s.VolMin / s.LotSize, s.VolMin * perUnit, s.AccountCurrency, r.RiskBudget); return r; }
            r.Units = units; r.Lots = units / s.LotSize; r.LossAtStop = units * perUnit; r.Ok = true;
            if (s.EstimatedMargin != null) { try { r.MarginEstimate = s.EstimatedMargin(dir, units); } catch { } }
            r.Note = string.Format("{0:0.##} lots ({1:0.##} oz); loss at the stop about {2:0.00} {3} incl. costs", r.Lots, units, r.LossAtStop, s.AccountCurrency);
            return r;
        }
    }

    /// <summary>Account brakes (playbook p.9): daily 0.75% or 3 stopped trades, weekly 2%, open gold stop-risk cap 0.25%.</summary>
    public sealed class AccountState
    {
        public double Equity, Balance, TodayPnl, WeekPnl, OpenGoldRiskMoney; public int StoppedToday, OpenGoldPositions; public bool HasUnprotected;
        public string Brake(Settings p)
        {
            if (Balance <= 0) return null;
            if (TodayPnl <= -p.DailyLossLimitPercent / 100 * Balance) return string.Format("daily brake: today's loss {0:0.00}% reached the {1:0.##}% limit", -100 * TodayPnl / Balance, p.DailyLossLimitPercent);
            if (StoppedToday >= p.MaxStoppedTradesPerDay) return string.Format("daily brake: {0} stopped trades today", StoppedToday);
            if (WeekPnl <= -p.WeeklyLossLimitPercent / 100 * Balance) return string.Format("weekly pause: this week's loss {0:0.00}% reached {1:0.##}%", -100 * WeekPnl / Balance, p.WeeklyLossLimitPercent);
            if (HasUnprotected) return "an open gold position has NO stop loss - protect it first";
            if (OpenGoldRiskMoney >= p.MaxOpenGoldRiskPercent / 100 * Balance - 1e-9 && OpenGoldPositions > 0) return string.Format("open gold stop-risk {0:0.00}% already at the {1:0.##}% cap", 100 * OpenGoldRiskMoney / Balance, p.MaxOpenGoldRiskPercent);
            return null;
        }
    }
}
