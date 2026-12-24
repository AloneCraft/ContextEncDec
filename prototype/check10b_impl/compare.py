import json,sys,time,math,os,collections
from multiprocessing import Pool
import ced
from ced import *
cnt=collections.Counter(); _n=Enc.narrow
def narrow(s,off,w):
    if s.low+off>=1<<64: cnt['桁上がり']+=1
    _n(s,off,w)
Enc.narrow=narrow
def spec_dlist(x):                    # 10.5.5 の「試作では」の式。16,384 行以下は全部が見本
    N=len(x); h=collections.Counter(w64(b-a) for a,b in zip(x,x[1:])); m=N-1; o=[]
    for d,p in h.items():
        if p>=2:
            l=math.log2(float(abs(d))+1)
            if p*(N-1)/m*(l+2-math.log2(m/p))>30+l: o.append(d)
    return sorted(o)[:65535]
def one(a):
    i,line,ref=a; j=json.loads(line); cnt.clear(); f=None
    hx=ref.split()[1] if ref.startswith('ok ') else ref; note=''
    if j['k']=='way':
        v=[from_ulong(u) for u in j['u']] if 'u' in j else j['v']; dl=j.get('d')
        if 'auto' in j:
            t=ref.split(); dl=[int(z) for z in t[2].split(',')] if len(t)>2 else []
            if len(v)<=16384: note='式同じ' if spec_dlist(prep(v)[2])==dl else '式ちがう'
        b=encode(j['way'],v,dl); w,r,u=decode(b+b'\x5a\xa5',len(v)); ok2=r==v and u==len(b) and (w==j['way'] or not v)
        if 'u' in j: ok2=ok2 and [to_ulong(z) for z in r]==j['u']
    else:
        L=[bytes.fromhex(x) for x in j['v']]; c=Enc(); str_list(c,L,j['rep']); b=c.finish(); d=Dec(b); ok2=str_list(d,None,j['rep'])==L and d.finish()==len(b)
    return i,j['k'],j.get('way',('繰返しなし','繰返しあり')[j.get('rep',0)]),b.hex().upper()==hx,ok2,note,j.get('name'),len(j.get('v',j.get('u'))),j.get('wide'),dict(cnt)
if __name__=='__main__':
    C=open('cases.jsonl').read().splitlines(); P=open('proto.txt').read().splitlines()
    done=set(json.loads(l)[0] for l in open('res.jsonl',encoding='utf8')) if os.path.exists('res.jsonl') else set()
    t0=time.time(); todo=[(i,a,b) for i,(a,b) in enumerate(zip(C,P)) if i not in done]; o=open('res.jsonl','a',encoding='utf8')
    todo=todo[:int(sys.argv[1])] if len(sys.argv)>1 else todo
    with Pool(4) as p:
        for r in p.imap_unordered(one,todo,2):
            o.write(json.dumps(r,ensure_ascii=False)+'\n'); o.flush()
            if time.time()-t0>50: p.terminate(); break
    print('残り',len(C)-sum(1 for _ in open('res.jsonl',encoding='utf8')))
