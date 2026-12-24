# 見出しと一覧の並びだけを試作に合わせる
import ced, math
from ced import *
ID={1:1,2:9,3:3,4:7,5:12,6:14,7:23,8:17,9:15}
class A:
    H=None
def il(c,vals,im):            # 種類の数は見出しの表、最初の値は書かない、差−1 は別の表
    k=A.H.code(c,len(vals),2); out=[0] if k else []; t=Int()
    for i in range(1,k): out.append(out[-1]+1+t.code(c,0 if c.dec else vals[i]-vals[i-1]-1))
    return out
def dl(c,L):                  # 個数は見出しの表、最初の差は文脈0、続きは文脈1
    k=A.H.code(c,len(L),2); t=Int(2); out=[]
    for i in range(k): out.append(t.signed(c,0 if c.dec else L[0],0) if i==0 else out[-1]+1+t.code(c,0 if c.dec else L[i]-L[i-1]-1,1))
    return out
ced.int_list=il; ced.delta_list=dl
def prep(v):
    mn=min(v); mx=max(v); g=0
    for x in v: g=math.gcd(g,abs(x-v[0]))
    if mx-mn>=1<<62 or g==0: g=1
    return mn,g,[(x-mn)//g for x in v]
def enc(way,v,d=None):
    mn,g,x=prep(v); c=Enc(); A.H=Int(3); c.uniform(ID[way],32); A.H.signed(c,mn,0); A.H.code(c,g-1,1)
    if way==2: A.H.code(c,max(x),2)
    body(c,way,x,len(v),max(x),d); return c.finish()
def dec(b,N):
    c=Dec(b); A.H=Int(3); i=c.uniform(0,32); way={b:a for a,b in ID.items()}[i]
    mn=A.H.signed(c,0,0); g=A.H.code(c,0,1)+1; mx=A.H.code(c,0,2) if way==2 else None
    r=[mn+z*g for z in body(c,way,None,N,mx)]; return r,c.finish()
def ops(j):
    c=Enc(); bits=[BitM() for _ in range(4)]; sy=[Cdf(k) for k in j['K']]; t=Table(j['cnt'])
    nm=[{'Runs':Runs,'Frequent':Frequent}[s](L) if s!='Even' else None for s,_,L in j['num']]
    run_ops(c,j,bits,sy,t,nm); b=c.finish()
    d=Dec(b+b'\xff\xff\xff'); bits=[BitM() for _ in range(4)]; sy=[Cdf(k) for k in j['K']]; t=Table(j['cnt'])
    nm=[{'Runs':Runs,'Frequent':Frequent}[s](L) if s!='Even' else None for s,_,L in j['num']]
    run_ops(d,j,bits,sy,t,nm); assert d.finish()==len(b)
    return b
def run_ops(c,j,bits,sy,t,nm):
    q=c.dec
    for p in j['ops']:
        k=p[0]
        if k=='B': v=p[2]; r=c.bit(0 if q else v,bits[p[1]])
        elif k=='S': v=p[2]; r=c.symbol(0 if q else v,sy[p[1]])
        elif k=='R': v=p[1]; r=c.raw(0 if q else v,p[2])
        elif k=='U': v=p[1]; r=c.uniform(0 if q else v,p[2])
        elif k=='C': v=p[1]; r=c.counted(0 if q else v,t); t.dec1(r)
        elif k=='W': v=p[1]; r=within(c,0 if q else v,p[2])
        else:
            v=p[2]; m=nm[p[1]]
            r=c.uniform(0 if q else v,p[3]) if m is None else m.code(c,0 if q else v,p[3],p[4])
        assert r==v,(p,r)
