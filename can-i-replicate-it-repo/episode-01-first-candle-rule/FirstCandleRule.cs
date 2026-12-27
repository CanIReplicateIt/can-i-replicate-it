// First Candle Rule — NinjaTrader 8 strategy
// Replication of @thelegendofscalp's "First Candle Rule" (Dec 20, 2026 reel),
// backtested on NQ 1-min 2013-2026. Educational; not financial advice.
// Freeze the settings and run in simulation for a few months before
// committing real funds.
//
// Setup: 1-minute chart, full session template is fine (strategy only acts
// in the RTH window below). Times are in your NinjaTrader chart timezone:
// default 8:30 = 9:30 AM New York when chart timezone is Central.
// If your chart timezone is Eastern, set SessionOpenHour = 9.
//
// Rules:
//  1. First 5 one-minute bars from session open define high/low levels.
//  2. Wait for the impulse (middle) candle itself to break the level:
//     it starts at/below the range high (above range low for shorts),
//     closes beyond it, and leaves a Fair Value Gap between the
//     first and third candles. (Strict exact-claim definition.)
//  3. Wait for a retest bar into the gap, then an engulfing bar that
//     completely covers the retest bar. Enter at market on its close.
//  4. Stop at far extreme of first gap candle; target = TargetR x risk.
//  5. One trade per day. Flat by SessionCloseHour:SessionCloseMinute.
//
// Optional filters from variant testing (OFF by default = pure replication):
//  - MinRiskPoints: skip trades whose stop distance is below this.
//  - OnlyWithFirstCandleColor: longs only if first candle green, shorts if red.

#region Using declarations
using System;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Windows.Media;
using NinjaTrader.Cbi;
using NinjaTrader.Gui;
using NinjaTrader.Gui.Tools;
using NinjaTrader.NinjaScript;
using NinjaTrader.NinjaScript.DrawingTools;
#endregion

namespace NinjaTrader.NinjaScript.Strategies
{
    public class FirstCandleRule : Strategy
    {
        private DateTime currentDay;
        private int barsSinceOpen;
        private double levelHigh, levelLow;
        private bool levelsSet, firstCandleUp, tradedToday;
        private int pendingDirection;          // 0 none, 1 long setup, -1 short setup
        private double gapLo, gapHi, stopRef;
        private bool retestSeen;
        private DateTime fvgTime;
        private double retestHigh, retestLow;

        protected override void OnStateChange()
        {
            if (State == State.SetDefaults)
            {
                Description = "First Candle Rule: 9:30-9:35 NY range, FVG break, retest + engulfing entry, fixed R target.";
                Name = "First Candle Rule";
                Calculate = Calculate.OnBarClose;
                EntriesPerDirection = 1;
                EntryHandling = EntryHandling.AllEntries;
                IsExitOnSessionCloseStrategy = false;
                BarsRequiredToTrade = 10;

                SessionOpenHour = 8;       // chart timezone (8:30 CT = 9:30 ET)
                SessionOpenMinute = 30;
                SessionCloseHour = 15;     // 15:00 CT = 16:00 ET
                SessionCloseMinute = 0;
                TargetR = 3.0;
                MinRiskPoints = 0;         // 0 = off (pure replication)
                OnlyWithFirstCandleColor = false;
                Quantity = 1;
            }
        }

        protected override void OnBarUpdate()
        {
            if (CurrentBar < 5) return;
            DateTime t = Time[0];
            int mins = t.Hour * 60 + t.Minute;
            int openMins = SessionOpenHour * 60 + SessionOpenMinute;
            int closeMins = SessionCloseHour * 60 + SessionCloseMinute;

            // New day reset (bar times are bar-end stamps)
            if (t.Date != currentDay)
            {
                currentDay = t.Date;
                barsSinceOpen = 0;
                levelsSet = false;
                tradedToday = false;
                pendingDirection = 0;
                retestSeen = false;
            }

            // Flatten at session close
            if (mins >= closeMins && Position.MarketPosition != MarketPosition.Flat)
            {
                if (Position.MarketPosition == MarketPosition.Long) ExitLong("EOD", "FCR Long");
                else ExitShort("EOD", "FCR Short");
                return;
            }
            if (mins <= openMins || mins > closeMins) return;

            // First candle: bars ending open+1 .. open+5
            if (mins <= openMins + 5)
            {
                if (barsSinceOpen == 0)
                {
                    levelHigh = High[0]; levelLow = Low[0];
                    firstCandleUp = Close[0] > Open[0];
                }
                else
                {
                    levelHigh = Math.Max(levelHigh, High[0]);
                    levelLow = Math.Min(levelLow, Low[0]);
                    if (mins == openMins + 5)
                        firstCandleUp = Close[0] > Open[4];
                }
                barsSinceOpen++;
                if (mins == openMins + 5)
                {
                    levelsSet = true;
                    string dayTag = currentDay.ToString("yyyyMMdd");
                    DateTime rangeStart = currentDay.AddMinutes(openMins);
                    DateTime rangeEnd = currentDay.AddMinutes(closeMins);
                    Draw.Line(this, "ORHigh" + dayTag, false, rangeStart, levelHigh, rangeEnd, levelHigh, "");
                    Draw.Line(this, "ORLow" + dayTag, false, rangeStart, levelLow, rangeEnd, levelLow, "");
                    Draw.Rectangle(this, "ORBox" + dayTag, false, rangeStart, levelHigh,
                        currentDay.AddMinutes(openMins + 5), levelLow,
                        Brushes.Transparent, Brushes.DodgerBlue, 15);
                }
                return;
            }
            if (!levelsSet || tradedToday || Position.MarketPosition != MarketPosition.Flat)
                return;

            // Stage 2: retest + engulfing after an FVG break.
            // Matches Python backtest: setup stays alive through multiple
            // retest bars until engulfing entry or invalidation close.
            if (pendingDirection != 0)
            {
                bool engulf = retestSeen && High[0] >= retestHigh && Low[0] <= retestLow &&
                    (pendingDirection == 1 ? Close[0] > Open[0] : Close[0] < Open[0]);
                if (engulf)
                {
                    double entry = Close[0];
                    double risk = pendingDirection == 1 ? entry - stopRef : stopRef - entry;
                    if (risk > 0 && risk >= MinRiskPoints)
                    {
                        double target = entry + pendingDirection * TargetR * risk;
                        if (pendingDirection == 1)
                        {
                            EnterLong(Quantity, "FCR Long");
                            SetStopLoss("FCR Long", CalculationMode.Price, stopRef, false);
                            SetProfitTarget("FCR Long", CalculationMode.Price, target);
                        }
                        else
                        {
                            EnterShort(Quantity, "FCR Short");
                            SetStopLoss("FCR Short", CalculationMode.Price, stopRef, false);
                            SetProfitTarget("FCR Short", CalculationMode.Price, target);
                        }
                        string tag = currentDay.ToString("yyyyMMdd");
                        Draw.Rectangle(this, "FVG" + tag, false, fvgTime, gapHi, Time[0], gapLo,
                            Brushes.Transparent,
                            pendingDirection == 1 ? Brushes.LimeGreen : Brushes.Red, 30);
                        Draw.Line(this, "FVGStop" + tag, false, fvgTime, stopRef, Time[0], stopRef, "");
                        if (pendingDirection == 1)
                            Draw.ArrowUp(this, "Entry" + tag, false, 0, Low[0] - 4 * TickSize, Brushes.LimeGreen);
                        else
                            Draw.ArrowDown(this, "Entry" + tag, false, 0, High[0] + 4 * TickSize, Brushes.Red);
                        tradedToday = true;
                    }
                    pendingDirection = 0;
                    retestSeen = false;
                    return;
                }
                bool invalid = pendingDirection == 1 ? Close[0] < gapLo : Close[0] > gapHi;
                if (invalid)
                {
                    pendingDirection = 0;
                    retestSeen = false;
                    return;
                }
                bool retest = pendingDirection == 1
                    ? (Low[0] <= gapHi && Close[0] >= gapLo)
                    : (High[0] >= gapLo && Close[0] <= gapHi);
                retestSeen = retest;
                if (retest) { retestHigh = High[0]; retestLow = Low[0]; }
                return;
            }

            // Stage 1: FVG break scan (bars [2],[1],[0])
            if (Low[0] > High[2] && Low[1] <= levelHigh && Close[1] > levelHigh && Close[1] > Open[1])
            {
                if (OnlyWithFirstCandleColor && !firstCandleUp) return;
                pendingDirection = 1;
                fvgTime = Time[0];
                gapLo = High[2]; gapHi = Low[0]; stopRef = Low[2];
                retestSeen = false;
            }
            else if (High[0] < Low[2] && High[1] >= levelLow && Close[1] < levelLow && Close[1] < Open[1])
            {
                if (OnlyWithFirstCandleColor && firstCandleUp) return;
                pendingDirection = -1;
                fvgTime = Time[0];
                gapLo = High[0]; gapHi = Low[2]; stopRef = High[2];
                retestSeen = false;
            }
        }

        #region Properties
        [NinjaScriptProperty]
        [Range(0, 23)]
        [Display(Name = "Session open hour (chart TZ)", Order = 1, GroupName = "Parameters")]
        public int SessionOpenHour { get; set; }

        [NinjaScriptProperty]
        [Range(0, 59)]
        [Display(Name = "Session open minute", Order = 2, GroupName = "Parameters")]
        public int SessionOpenMinute { get; set; }

        [NinjaScriptProperty]
        [Range(0, 23)]
        [Display(Name = "Session close hour (chart TZ)", Order = 3, GroupName = "Parameters")]
        public int SessionCloseHour { get; set; }

        [NinjaScriptProperty]
        [Range(0, 59)]
        [Display(Name = "Session close minute", Order = 4, GroupName = "Parameters")]
        public int SessionCloseMinute { get; set; }

        [NinjaScriptProperty]
        [Range(0.5, 10.0)]
        [Display(Name = "Target (R multiple)", Order = 5, GroupName = "Parameters")]
        public double TargetR { get; set; }

        [NinjaScriptProperty]
        [Range(0, 200)]
        [Display(Name = "Min risk points (0 = off)", Order = 6, GroupName = "Parameters")]
        public double MinRiskPoints { get; set; }

        [NinjaScriptProperty]
        [Display(Name = "Only with first-candle color", Order = 7, GroupName = "Parameters")]
        public bool OnlyWithFirstCandleColor { get; set; }

        [NinjaScriptProperty]
        [Range(1, 100)]
        [Display(Name = "Quantity", Order = 8, GroupName = "Parameters")]
        public int Quantity { get; set; }
        #endregion
    }
}
