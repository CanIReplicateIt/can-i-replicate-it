import pandas as pd
from engine import load_days, _exit, run_sequential

def run_strict(days, cost):
    trades=[]
    for date,lvl_hi,lvl_lo,o,h,l,c,bmins,fc_up in days:
        n=len(c); pending=0; retest_seen=False
        gap_lo=gap_hi=stop_ref=retest_hi=retest_lo=0
        for i in range(n):
            if pending!=0:
                engulf=retest_seen and h[i]>=retest_hi and l[i]<=retest_lo and ((c[i]>o[i]) if pending==1 else (c[i]<o[i]))
                if engulf:
                    entry=c[i]; risk=(entry-stop_ref) if pending==1 else (stop_ref-entry)
                    if risk>0:
                        pnl=_exit(pending,entry,stop_ref,entry+pending*3*risk,h,l,c,i)
                        trades.append((date,pending,pnl/risk,(pnl-cost)/risk,pnl,risk))
                    break
                invalid=c[i]<gap_lo if pending==1 else c[i]>gap_hi
                if invalid: pending=0; retest_seen=False; continue
                retest=(l[i]<=gap_hi and c[i]>=gap_lo) if pending==1 else (h[i]>=gap_lo and c[i]<=gap_hi)
                retest_seen=retest
                if retest: retest_hi,retest_lo=h[i],l[i]
                continue
            if i<2: continue
            b=i-1
            # Bullish: b is the strong break candle: starts at/below range high, closes above it, bullish; gap low(c)>high(a)
            if l[i]>h[i-2] and l[b]<=lvl_hi<c[b] and c[b]>o[b]:
                pending=1; gap_lo,gap_hi,stop_ref=h[i-2],l[i],l[i-2]; retest_seen=False
            elif h[i]<l[i-2] and h[b]>=lvl_lo>c[b] and c[b]<o[b]:
                pending=-1; gap_lo,gap_hi,stop_ref=h[i],l[i-2],h[i-2]; retest_seen=False
    t=pd.DataFrame(trades,columns=['date','direction','R','R_net','pnl_pts','risk_pts'])
    if len(t): t['year']=pd.to_datetime(t.date).dt.year
    return t

for sym,cost in [('NQ',0.75),('ES',0.6),('GC',0.25)]:
    days=load_days(sym)
    base=run_sequential(days,cost=cost)
    strict=run_strict(days,cost)
    strict.to_csv(f'trades_{sym.lower()}_strict_impulse.csv',index=False)
    print(sym,'base',len(base),round(base.R.mean(),3),round(base.R_net.mean(),3),
          '| strict',len(strict),round(strict.R.mean(),3) if len(strict) else None,
          round(strict.R_net.mean(),3) if len(strict) else None,
          'win%',round((strict.R>0).mean()*100,1) if len(strict) else None)
    for lo,hi in [(2013,2020),(2021,2023),(2024,2026)]:
        s=strict[(strict.year>=lo)&(strict.year<=hi)]
        if len(s): print('  ',lo,hi,len(s),round(s.R.mean(),3),round(s.R_net.mean(),3))
