import random
from ced import *
R=random.Random(1); n=0
cols=[[0],[LO],[HI],[LO,HI],[HI,LO],[0,LO],[LO,0],[-(1<<62),1<<62],[1<<62,-(1<<62)],list(range(300)),[R.choice([0,0,0,7,9]) for _ in range(500)],[R.randint(LO,HI) for _ in range(100)],[from_ulong(u) for u in(0,M64,1<<63,(1<<63)-1,5)]]
for v in cols:
    x=prep(v)[2]
    for w in range(1,10):
        if w==1 and len(set(v))>1 or w==9 and len(set(v))>256: continue
        D=[w64(b-a) for a,b in zip([0]+x,x)]
        for dl in ([None] if w!=8 else [[],sorted(set(D)),sorted(set(D))[:1]]):
            b=encode(w,v,dl); q,r,u=decode(b,len(v)); assert (q,r,u)==(w,v,len(b)),(w,v[:4]); n+=1
print('自分の往復',n)
