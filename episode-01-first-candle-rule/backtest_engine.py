"""Corrected First Candle Rule engines: sequential (single pending setup,
matches NinjaScript) and multi-pending (track all FVGs concurrently).
The original backtest.py engine had lookahead selection and is superseded."""
import pandas as pd, os

def load_days(symbol):
    data = os.path.expanduser(f'~/workspace/market-data/futures/{symbol}_continuous_1min.csv')
    df = pd.read_csv(data, usecols=['timestamp_utc','open','high','low','close'])
    df['ts'] = pd.to_datetime(df['timestamp_utc'], utc=True).dt.tz_convert('America/New_York')
    mins = df['ts'].dt.hour*60 + df['ts'].dt.minute
    mask = (mins >= 9*60+31) & (mins <= 16*60)
    df = df[mask].copy(); df['mins'] = mins[mask]; df['date'] = df['ts'].dt.date
    days = []
    for date, day in df.groupby('date'):
        day = day.sort_values('ts')
        fc = day[day['mins'] <= 9*60+35]
        if len(fc) < 5: continue
        bars = day[day['mins'] > 9*60+35]
        if len(bars) < 10: continue
        days.append((date, fc['high'].max(), fc['low'].min(),
                     bars['open'].values, bars['high'].values, bars['low'].values,
                     bars['close'].values, bars['mins'].values,
                     fc['close'].iloc[-1] > fc['open'].iloc[0]))
    return days

def _exit(direction, entry, stop, target, h, l, c, i):
    exit_price = c[-1]
    for k in range(i+1, len(c)):
        if direction == 1:
            if l[k] <= stop: exit_price = stop; break
            if h[k] >= target: exit_price = target; break
        else:
            if h[k] >= stop: exit_price = stop; break
            if l[k] <= target: exit_price = target; break
    return direction * (exit_price - entry)

def run_sequential(days, cost=0.75, target_r=3.0, min_risk=0, with_fc_color=False):
    trades = []
    for date, lvl_hi, lvl_lo, o, h, l, c, bmins, fc_up in days:
        n = len(c); pending = 0; retest_seen = False
        gap_lo = gap_hi = stop_ref = retest_hi = retest_lo = 0
        for i in range(n):
            if pending != 0:
                engulf = retest_seen and h[i] >= retest_hi and l[i] <= retest_lo and \
                    ((c[i] > o[i]) if pending == 1 else (c[i] < o[i]))
                if engulf:
                    entry = c[i]
                    risk = (entry - stop_ref) if pending == 1 else (stop_ref - entry)
                    if risk > 0 and risk >= min_risk and \
                       (not with_fc_color or (pending == 1) == fc_up):
                        pnl = _exit(pending, entry, stop_ref,
                                    entry + pending*target_r*risk, h, l, c, i)
                        trades.append((date, pending, pnl/risk, (pnl-cost)/risk, pnl, risk))
                    break
                invalid = c[i] < gap_lo if pending == 1 else c[i] > gap_hi
                if invalid:
                    pending = 0; retest_seen = False; continue
                retest = (l[i] <= gap_hi and c[i] >= gap_lo) if pending == 1 else \
                         (h[i] >= gap_lo and c[i] <= gap_hi)
                retest_seen = retest
                if retest: retest_hi, retest_lo = h[i], l[i]
                continue
            if i < 2: continue
            if l[i] > h[i-2] and h[i-2] >= lvl_hi:
                pending = 1; gap_lo, gap_hi, stop_ref = h[i-2], l[i], l[i-2]; retest_seen = False
            elif h[i] < l[i-2] and l[i-2] <= lvl_lo:
                pending = -1; gap_lo, gap_hi, stop_ref = h[i], l[i-2], h[i-2]; retest_seen = False
    t = pd.DataFrame(trades, columns=['date','direction','R','R_net','pnl_pts','risk_pts'])
    if len(t): t['year'] = pd.to_datetime(t.date).dt.year
    return t

def run_multi(days, cost=0.75, target_r=3.0, min_risk=0, with_fc_color=False):
    trades = []
    for date, lvl_hi, lvl_lo, o, h, l, c, bmins, fc_up in days:
        n = len(c); pend = []; done = False
        for i in range(n):
            if done: break
            for p in pend:
                if p['retest'] and h[i] >= p['rh'] and l[i] <= p['rl'] and \
                   ((c[i] > o[i]) if p['dir'] == 1 else (c[i] < o[i])):
                    entry = c[i]
                    risk = (entry - p['stop']) if p['dir'] == 1 else (p['stop'] - entry)
                    if risk > 0 and risk >= min_risk and \
                       (not with_fc_color or (p['dir'] == 1) == fc_up):
                        pnl = _exit(p['dir'], entry, p['stop'],
                                    entry + p['dir']*target_r*risk, h, l, c, i)
                        trades.append((date, p['dir'], pnl/risk, (pnl-cost)/risk, pnl, risk))
                    done = True; break
            if done: break
            newpend = []
            for p in pend:
                invalid = c[i] < p['gap_lo'] if p['dir'] == 1 else c[i] > p['gap_hi']
                if invalid: continue
                retest = (l[i] <= p['gap_hi'] and c[i] >= p['gap_lo']) if p['dir'] == 1 else \
                         (h[i] >= p['gap_lo'] and c[i] <= p['gap_hi'])
                p['retest'] = retest
                if retest: p['rh'], p['rl'] = h[i], l[i]
                newpend.append(p)
            pend = newpend
            if i >= 2:
                if l[i] > h[i-2] and h[i-2] >= lvl_hi:
                    pend.append(dict(dir=1, gap_lo=h[i-2], gap_hi=l[i], stop=l[i-2],
                                     retest=False, rh=0, rl=0))
                elif h[i] < l[i-2] and l[i-2] <= lvl_lo:
                    pend.append(dict(dir=-1, gap_lo=h[i], gap_hi=l[i-2], stop=h[i-2],
                                     retest=False, rh=0, rl=0))
    t = pd.DataFrame(trades, columns=['date','direction','R','R_net','pnl_pts','risk_pts'])
    if len(t): t['year'] = pd.to_datetime(t.date).dt.year
    return t

def report(name, t, point_value):
    print(name)
    for lab, x in [('FULL', t), ('2024-26', t[t.year >= 2024]),
                   ('2021-23', t[(t.year >= 2021) & (t.year <= 2023)]),
                   ('pre2021', t[t.year < 2021])]:
        if len(x) == 0: continue
        print(f"  {lab}: n={len(x)} win%={(x.R>0).mean()*100:.1f} avgR={x.R.mean():.3f} "
              f"net={x.R_net.mean():.3f} $gross={x.pnl_pts.sum()*point_value:,.0f} "
              f"medRisk={x.risk_pts.median():.1f}pts")
