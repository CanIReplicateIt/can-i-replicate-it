# Episode 01 — First Candle Rule

Claim: "1 CANDLE A DAY +$115,000" on Nasdaq and Gold (@thelegendofscalp).
Verdict: doesn't hold up (negative net after costs, NQ/ES/GC, 2013-2026).

## Files
- `FirstCandleRule.cs` — NinjaTrader 8 strategy. Copy to
  `Documents\NinjaTrader 8\bin\Custom\Strategies\`, compile with F5 in
  NinjaScript Editor. 1-minute chart; session open/close parameters are in
  chart timezone (defaults 8:30/15:00 Central = 9:30/16:00 New York).
- `backtest_engine.py` — Python sequential + multi-pending engines.
- `strict_impulse_backtest.py` — exact-claim definition used in the episode:
  the impulse (middle) candle itself breaks the opening range and leaves
  the Fair Value Gap.

## Rules
1. First 5-minute candle (9:30-9:35 New York): mark high/low.
2. 1-minute: impulse candle closes beyond the range, leaving an FVG
   between candle 1 and candle 3.
3. Retest into the gap without closing through it.
4. Engulfing candle covers the retest candle; enter on its close.
5. Stop at far extreme of first gap candle; target 3R. One trade/day.

Costs in Python results: 1 tick slippage each side + ~$5 commission.
Bring your own 1-minute data (continuous front contract, unadjusted).
