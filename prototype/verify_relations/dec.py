# 独立した復号器。C# のコードを使わず、圧縮されたバイト列と表の定義(名前、外部キー、NULL の印の対応、文字列か)だけから戻す
import sys, struct, json, time
from bisect import bisect_right
M64=(1<<64)-1
RATE=[1,2,2,3,3,3,3,4,4,4,4,4,4,4,4]+[5]*16+[6]
class Dec:
    def __init__(s,b): s.b=b; s.p=0; s.code=0; s.range=M64; s.shifts=0; s.code=(s.word()<<32)|s.word()
    def word(s):
        w=s.b[s.p:s.p+4]; s.p+=4
        if len(w)<4: w=w+b'\0'*(4-len(w))
        return int.from_bytes(w,'big')
    def narrow(s,o,r):
        s.code-=o; s.range=r
        if r<1<<32: s.code=((s.code<<32)|s.word())&M64; s.range=r<<32; s.shifts+=1
    def bit(s,m):
        P=m[0]; n=m[1]; bound=(s.range>>16)*P; k=RATE[n]
        if s.code<bound: s.narrow(0,bound); m[0]=P+((65535-P)>>k); b=0
        else: s.narrow(bound,s.range-bound); m[0]=P-(P>>k); b=1
        if n<31: m[1]=n+1
        return b
    def sym(s,m):
        r=s.range>>15; q=s.code//r
        if q>32767: q=32767
        i=0; lo=0
        while i<15:
            c=m[i]; f=c-(c>>9)+4*(i+1)
            if f<=q: lo=f; i+=1
            else: break
        hi=s.range if i==15 else r*f
        s.narrow(r*lo,hi-r*lo)
        k=RATE[m[15]]
        for j in range(i): m[j]-=m[j]>>k
        for j in range(i,15): m[j]+=(32768-m[j])>>k
        if m[15]<31: m[15]+=1
        return i
    def raw(s,n):
        r=s.range>>n; v=min(s.code//r,(1<<n)-1); s.narrow(r*v,r); return v
    def step(s,n): r=s.range//n; v=min(s.code//r,n-1); s.narrow(r*v,r); return v
    def uniform(s,n):
        if n<=65536: return s.step(n) if n>1 else 0
        last=(n-1)>>16; h=s.step(last+1); return h<<16|s.step(((n-1)&65535)+1 if h==last else 65536)
    def target(s,t): return min(s.code//(s.range//t),t-1)
    def interval(s,f,w,t): r=s.range//t; s.narrow(r*f,r*w)
    def used(s):
        u=s.range.bit_length()-2; k=8 if u<0 else (64-u+7)//8; return s.shifts*4+k
def cdf(n=16): return [32768 if i+1>=n else (i+1)*32768//n for i in range(15)]+[0]
U16=cdf()
class IntM:
    def __init__(s): s.len={}; s.top=[cdf(1<<max(0,min(4,l-1))) for l in range(65)]
    def code(s,c,x=0):
        L=0; st=0
        while True:
            m=s.len.get((x,st))
            if m is None: m=s.len[(x,st)]=U16[:]
            v=c.sym(m); L+=v; st+=1
            if v!=15 or st>=5: break
        if L<=1: return L
        rest=L-1; head=min(rest,4); rest-=head; y=1<<head|c.sym(s.top[L])
        while rest>0: n=min(rest,16); rest-=n; y=y<<n|c.raw(n)
        return y
    def signed(s,c,x=0): z=s.code(c,x); return (z>>1)^-(z&1)
class Tree:
    def __init__(s,log): s.log=log; s.t={}
    def code(s,c,count,ctx=-1):
        if count<=1: return 0
        bits=(count-1).bit_length(); low=max(0,bits-16); p=0; t=s.t
        for at in range(bits-1,low-1,-1):
            if (p*2+1)<<at>=count: p<<=1; continue
            node=(1<<(bits-1-at))+p
            i=node if ctx<0 else ((((ctx*0x9E3779B97F4A7C15)&M64)^((node*0xC2B2AE3D27D4EB4F)&M64))*0xD6E8FEB86659FD93&M64)>>(64-s.log)
            m=t.get(i)
            if m is None: m=t[i]=[32768,0]
            p=p<<1|c.bit(m)
        if low==0: return p
        f=p<<low; return f+c.uniform(min(1<<low,count-f))
def treelog(count,split): return 20 if split else max(1,min(17,(max(count-1,1)&0xffffffff).bit_length()+1))
S=['Even','Fixed','Freq','Runs','Asc','Int','Delta','Const','NarrowEven','NarrowFreq']; Rn=['None','Strict','Last','Split','Ppm','Diff','LastDiff']
def through(f,v): n=len(v); return [v[i] if 0<=i<n else -1 for i in f]
def dense(a):
    d={}; return [d.setdefault(x,len(d)) for x in a]
def srcv(t,s):
    k,a,b,z=s
    if k==0: return [0]*t['rows']
    if k==1: return t['cols'][a]['v']
    if k==2: f=t['cols'][a]; return through(f['v'],f['fkt']['cols'][b]['v'])
    if k==7: f=t['cols'][a]; g=f['fkt']['cols'][b]; return through(through(f['v'],g['v']),g['fkt']['cols'][z]['v'])
    if k==5:
        g=t['cols'][t['group']]['v']; o=[0]*t['rows']
        for r in range(1,t['rows']): o[r]=min(o[r-1]+1,255) if g[r]==g[r-1] else 0
        return o
    if k==6: return list(range(t['rows']))
    return None
def rawv(t,s):
    k,a,b,z=s; v=srcv(t,s); n=None
    if k==1: n=t['cols'][a]['numbers']
    if k==2: n=t['cols'][a]['fkt']['cols'][b]['numbers']
    return v if v is None or n is None else [-1 if x<0 else n[x] for x in v]
def column(c,t,x,S_,R_,A,B,sign,value,path):
    col=t['cols'][x]; rows=t['rows']; dom=col['fkt']['rows'] if col['fkt'] else col['k']; mask=t['cols'][col['mask']]['v'] if col['mask']>=0 else None
    grp=t['cols'][t['group']]['v'] if t['group']>=0 else None; v=[0]*rows; col['v']=v; st={'prev':-1,'last':2,'hit':0}
    hit=[[32768,0] for _ in range(512)]; move=[cdf(3) for _ in range(3)]; s=S[S_]; R=Rn[R_]; num=col['numbers']
    ctx=ctxb=online=None
    if R not in('None','Diff'):
        a=srcv(t,A); two=B[0]>0
        if a is not None and not two: ctx=dense(a)
        else: ctx=a; ctxb=srcv(t,B) if two else None; online={}
    diff=rawv(t,A) if R=='Diff' else None; index={n:i for i,n in enumerate(num)} if R=='Diff' and num is not None else None
    if S_>=8:
        u=col['fkt']; d=u['cols'][path[0]]; key=d['v'] if path[1]<0 else through(d['v'],d['fkt']['cols'][path[1]]['v']); items={}
        for i,k in enumerate(key):
            if k>=0: items.setdefault(k,[]).append(i)
        row=srcv(t,path[2]); inside=Tree(treelog(dom,False)); exact=path[3]
    tree=Tree(treelog(dom,False)) if s in('Freq','Runs','NarrowFreq','NarrowEven') else None
    split=Tree(20) if R=='Split' and s not in('Int','Delta') else None; im=IntM(); rel=IntM()
    if s=='Fixed':
        m=IntM(); cum=[0]
        for i in range(dom): cum.append(cum[-1]+m.code(c))
    def single(r):
        if s=='Even': return c.uniform(dom)
        if s=='Fixed': q=c.target(cum[-1]); i=bisect_right(cum,q)-1; c.interval(cum[i],cum[i+1]-cum[i],cum[-1]); return i
        if s=='Freq': return tree.code(c,dom)
        if s=='Runs': m=c.sym(move[st['last']]); st['last']=m; return st['prev']+m if m<2 else tree.code(c,dom)
        if s=='Asc': d=im.code(c,st['last']); st['last']=min(d,2); return max(st['prev'],0)+d
        if s=='Int': return im.code(c)
        if s=='Delta': d=im.signed(c,st['last']); st['last']=0 if d==0 else 1 if d==1 else 2; return max(st['prev'],0)+d
        if s=='Const': return value
        k=row[r]; it=items.get(k,())
        if not exact:
            if not it: return tree.code(c,dom)
            ins=c.bit(hit[256+(st['last']&7)]); st['last']=st['last']<<1|ins
            if not ins: return tree.code(c,dom)
        return it[c.uniform(len(it)) if s=='NarrowEven' else inside.code(c,len(it))]
    def self_(k,r): return -3 if r==0 else -2 if k==4 and grp[r]!=grp[r-1] else v[r-1]
    known={}; nodes={}
    def add(n,y):
        if len(n[0])>=256 or y in n[0]: return
        n[0].append(y); n[1].append(1); n[2]+=1
    cls=lambda d:0 if d==0 else 1 if d==1 else 2
    for r in range(rows):
        if mask is not None and mask[r]==0: v[r]=-1; continue
        if R=='None': y=single(r)
        elif R=='Diff':
            h=st['hit']; d=rel.signed(c,h) if sign==0 else rel.code(c,h) if sign==1 else -rel.code(c,h); st['hit']=cls(d); y=diff[r]+d; y=index[y] if index is not None else y
        else:
            if online is None: q=ctx[r]
            else:
                a=self_(A[0],r) if A[0] in(3,4) else ctx[r]; b=0 if B[0]==0 else self_(B[0],r) if B[0] in(3,4) else ctxb[r]; q=online.setdefault((a,b),len(online))
            if R=='Strict':
                y=known.get(q)
                if y is None: y=known[q]=single(r)
            elif R=='Last':
                k=known.get(q)
                if k is None: y=known[q]=single(r)
                else:
                    h=c.bit(hit[st['hit']&15]); st['hit']=(st['hit']<<1|h)&15; y=k if h else single(r); known[q]=y
            elif R=='LastDiff':
                k=known.get(q)
                if k is None: y=known[q]=single(r)
                else: d=rel.signed(c,st['hit']); st['hit']=cls(d); y=known[q]=k+d
            elif R=='Split':
                y=split.code(c,dom,q) if split else im.code(c,q) if s=='Int' else max(st['prev'],0)+im.signed(c,q)
            else:
                n=nodes.get(q)
                if n is None: n=nodes[q]=[[],[],0,0]; y=single(r); add(n,y)
                else:
                    D=len(n[0]); h=c.bit(hit[min(D,7)*16+min(n[2].bit_length()-1,7)*2+n[3]]); n[3]=1-h
                    if not h: y=single(r); add(n,y)
                    else:
                        at=0; sy,ct=n[0],n[1]
                        if D>1:
                            z=c.target(n[2]); f=0
                            while f+ct[at]<=z: f+=ct[at]; at+=1
                            c.interval(f,ct[at],n[2])
                        ct[at]+=1; n[2]+=1
                        if n[2]>4096: ct[:]=[(w+1)//2 for w in ct]; n[2]=sum(ct)
                        y=sy[at]
                        if at>0 and ct[at]>ct[at-1]: sy[at],sy[at-1]=sy[at-1],sy[at]; ct[at],ct[at-1]=ct[at-1],ct[at]
        st['prev']=y; v[r]=y
def lists(c,col):
    k=col['k']; a=IntM(); b=IntM(); col['numbers']=None; col['words']=None
    if col['fkt'] or k==0: return
    if not col['text']:
        if col['maskof']>=0: return
        p=-1; o=[]
        for _ in range(k): p+=1+a.code(c); o.append(p)
        col['numbers']=o; return
    hi={}; lo={}; last=b''; w=[]
    for _ in range(k):
        same=a.code(c); rest=b.code(c); q=bytearray(last[:same]); prev=0 if same==0 else q[-1]
        for _ in range(rest):
            m=hi.get(prev)
            if m is None: m=hi[prev]=U16[:]
            h=c.sym(m); m=lo.get((prev,h))
            if m is None: m=lo[(prev,h)]=U16[:]
            prev=h<<4|c.sym(m); q.append(prev)
        last=bytes(q); w.append(last)
    col['words']=w
def decode(b,schema):
    T=[]; 
    for t in schema: T.append({'name':t['name'],'cols':[dict(c,v=None,numbers=None,words=None,k=0) for c in t['cols']]})
    by={t['name']:t for t in T}
    for t in T:
        for c_ in t['cols']: c_['fkt']=by[c_['fk']] if c_['fk'] else None
    c=Dec(b); head=IntM(); marks=[]; heads=0.0
    def source(n):
        k=c.uniform(8); a=bb=z=0
        if k in(1,2,7): a=c.uniform(n)
        if k in(2,7): bb=c.uniform(64)
        if k==7: z=c.uniform(64)
        return(k,a,bb,z)
    for t in T:
        n=len(t['cols']); t['rows']=head.code(c); t['group']=head.code(c)-1
        for _ in range(n):
            x=c.uniform(n); col=t['cols'][x]
            if not col['fkt']: col['k']=head.code(c)
            s=c.uniform(10); r=c.uniform(7); A=source(n) if r else(0,0,0,0); B=source(n) if r not in(0,5) else(0,0,0,0); sign=c.uniform(3) if r==5 else 0; val=head.code(c) if s==7 else 0; path=None
            if s>=8: path=(c.uniform(64),c.uniform(64)-1,source(n),c.uniform(2)==1)
            lists(c,col); column(c,t,x,s,r,A,B,sign,val,path)
    if c.used()!=len(b): raise SystemExit('長さが違う %d %d'%(c.used(),len(b)))
    return T
if __name__=='__main__':
    base=sys.argv[1]
    schema=json.load(open(base+'.schema.json',encoding='utf-8'))
    for kind in sys.argv[2:]:
        b=open(base+'.'+kind+'.bin','rb').read(); t0=time.time(); T=decode(b,schema)
        f=open(base+'.values.bin','rb'); bad=0; cells=0
        for t in T:
            for c_ in t['cols']:
                n=struct.unpack('<i',f.read(4))[0]; v=list(struct.unpack('<%di'%n,f.read(4*n))); cells+=n
                if v!=c_['v']: bad+=1
                m=struct.unpack('<i',f.read(4))[0]
                if m>=0:
                    if list(struct.unpack('<%di'%m,f.read(4*m)))!=c_['numbers']: bad+=1
                m=struct.unpack('<i',f.read(4))[0]
                if m>=0:
                    w=[]
                    for _ in range(m): L=struct.unpack('<i',f.read(4))[0]; w.append(f.read(L))
                    if w!=c_['words']: bad+=1
        print(base.split('/')[-1],kind,'全体',len(b),'バイト、値',cells,'個、違う列',bad,'、%.0f 秒'%(time.time()-t0),flush=True)
        if base.endswith('files') and kind=='one':
            import pickle; pickle.dump([{k:v for k,v in t.items() if k!='cols'}|{'cols':[{k:v for k,v in c.items() if k!='fkt'} for c in t['cols']]} for t in T],open(base+'.dec.pickle','wb'))
