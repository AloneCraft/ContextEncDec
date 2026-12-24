# 仕様書 0.10 の文章だけから作った符号化器と復号器(整数演算のみ)
M64=(1<<64)-1; M32=(1<<32)-1
class Bad(Exception): pass          # 壊れた入力
class Arg(Exception): pass          # 書けない値

class BitM:
    __slots__=('p','n')
    def __init__(s): s.p=32768; s.n=0
class Cdf:
    __slots__=('c','n')
    def __init__(s,K):
        s.c=[32768 if i+1>=K else (i+1)*32768//K for i in range(15)]; s.n=0
def rate(n): return min(6,(n+1).bit_length()-1+1)
def upd_bit(m,b):
    r=rate(m.n)
    if b==0: m.p+=(65535-m.p)>>r
    else: m.p-=m.p>>r
    if m.n<31: m.n+=1
def upd_sym(m,s):
    r=rate(m.n); c=m.c
    for i in range(15):
        if i>=s: c[i]+=(32768-c[i])>>r
        else: c[i]-=c[i]>>r
    if m.n<31: m.n+=1
def freq(m): return [x-(x>>9)+4*(i+1) for i,x in enumerate(m.c)]

class Enc:
    dec=False
    def __init__(s):
        s.low=0; s.range=M64; s.carry=0; s.cache=0; s.pending=0; s.out=bytearray(); s.shifts=0; s.exact=0
    def _flush(s):
        if s.pending>0:
            s.out+=((s.cache+s.carry)&M32).to_bytes(4,'big')
            w=((M32+s.carry)&M32).to_bytes(4,'big')
            s.out+=w*(s.pending-1)
    def _shift(s):
        top=s.low>>32
        if s.pending==0 or top!=M32 or s.carry==1:
            s._flush(); s.cache=top; s.pending=1
        else: s.pending+=1
        s.low=(s.low<<32)&M64; s.range=(s.range<<32)&M64; s.carry=0; s.shifts+=1
    def narrow(s,off,w):
        if w<=0: raise Arg('width0')
        t=s.low+off
        if t>M64: s.carry=1
        s.low=t&M64; s.range=w
        if w<(1<<32): s._shift()
    def bit(s,b,m):
        bound=(s.range>>16)*m.p
        if b==0: s.narrow(0,bound)
        else: s.narrow(bound,s.range-bound)
        upd_bit(m,b); return b
    def symbol(s,v,m):
        r=s.range>>15; f=freq(m)
        lo=0 if v==0 else r*f[v-1]; hi=s.range if v==15 else r*f[v]
        s.narrow(lo,hi-lo); upd_sym(m,v); return v
    def raw(s,v,n):
        if n==0: return 0
        if n>16:
            s.raw(v>>16,n-16); s.raw(v&0xFFFF,16); return v
        r=s.range>>n; s.narrow(r*v,r); return v
    def uniform(s,v,n):
        if not 0<=v<n: raise Arg('uniform')
        if n==1: return 0
        r=s.range//n; s.narrow(r*v,r); return v
    def counted(s,v,t):
        T=t.total
        if T<=0 or not 0<=v<len(t.n) or t.n[v]<=0: raise Arg('counted')
        b=t.before(v); r=s.range//T; s.narrow(r*b,r*t.n[v]); return v
    def finish(s):
        u=s.range.bit_length()-1-1
        k=-(-(64-u)//8)
        step=1<<(64-8*k)
        v=-(-s.low//step)*step
        if v>M64: s.carry=1; v&=M64
        s._flush(); s.out+=v.to_bytes(8,'big')[:k]
        return bytes(s.out)

class Dec:
    dec=True
    def __init__(s,data):
        s.d=data; s.pos=0; s.range=M64; s.shifts=0; s.code=0
        for _ in range(8): s.code=s.code<<8|s._b()
    def _b(s):
        p=s.pos; s.pos+=1
        if p<len(s.d): return s.d[p]
        if s.pos-len(s.d)>7: raise Bad('overrun')
        return 0
    def narrow(s,off,w):
        if w<=0: raise Bad('width0')
        s.code-=off; s.range=w
        if s.code<0: raise Bad('neg')
        if w<(1<<32):
            x=0
            for _ in range(4): x=x<<8|s._b()
            s.code=((s.code<<32)|x)&M64; s.range=(w<<32)&M64; s.shifts+=1
    def bit(s,b,m):
        bound=(s.range>>16)*m.p
        if s.code<bound: b=0; s.narrow(0,bound)
        else: b=1; s.narrow(bound,s.range-bound)
        upd_bit(m,b); return b
    def symbol(s,v,m):
        r=s.range>>15; f=freq(m); q=min(s.code//r,32767)
        v=sum(1 for x in f if x<=q)
        lo=0 if v==0 else r*f[v-1]; hi=s.range if v==15 else r*f[v]
        s.narrow(lo,hi-lo); upd_sym(m,v); return v
    def raw(s,v,n):
        if n==0: return 0
        if n>16:
            a=s.raw(0,n-16); return a<<16|s.raw(0,16)
        r=s.range>>n; v=min(s.code//r,(1<<n)-1); s.narrow(r*v,r); return v
    def uniform(s,v,n):
        if n<=0: raise Bad('uniform0')
        if n==1: return 0
        r=s.range//n; v=min(s.code//r,n-1); s.narrow(r*v,r); return v
    def counted(s,v,t):
        T=t.total
        if T<=0: raise Bad('counted0')
        r=s.range//T; q=min(s.code//r,T-1); v,b=t.find(q)
        s.narrow(r*b,r*t.n[v]); return v
    def finish(s):
        u=s.range.bit_length()-2; k=-(-(64-u)//8)
        used=4*s.shifts+k
        if used>len(s.d): raise Bad('short')
        return used

class Table:       # 回数の表(二分木の累計)
    def __init__(s,n):
        s.n=list(n); s.total=sum(n); s.sz=1
        while s.sz<len(n): s.sz*=2
        s.t=[0]*(s.sz+1)
        for i,x in enumerate(n): s._add(i,x)
    def _add(s,i,x):
        i+=1
        while i<=s.sz: s.t[i]+=x; i+=i&-i
    def dec1(s,i): s.n[i]-=1; s.total-=1; s._add(i,-1)
    def before(s,i):
        r=0
        while i>0: r+=s.t[i]; i-=i&-i
        return r
    def find(s,q):
        p=0; step=s.sz; b=0
        while step:
            if p+step<=s.sz and b+s.t[p+step]<=q: p+=step; b+=s.t[p]
            step>>=1
        return p,b

# ---- 5.1 整数 ----
class Int:
    def __init__(s,ctx=1): s.ctx=ctx; s.len={}; s.top={}
    def code(s,c,v,x=0):
        if not 0<=x<s.ctx: raise Arg('ctx')
        if not c.dec and not 0<=v<=M64: raise Arg('int')
        bits=v.bit_length() if not c.dec else 0
        ln=0
        for i in range(5):
            m=s.len.get((x,i))
            if m is None: m=s.len[(x,i)]=Cdf(16)
            k=c.symbol(min(bits-ln,15) if not c.dec else 0,m); ln+=k
            if k<15: break
        if ln>64: raise Bad('len')
        if ln<=1: return ln
        h=min(ln-1,4); m=s.top.get(ln)
        if m is None: m=s.top[ln]=Cdf(1<<h)
        rest=ln-1-h
        t=c.symbol(((v>>rest)&((1<<h)-1)) if not c.dec else 0,m)
        if t>=1<<h: raise Bad('top')
        out=(1<<h)|t
        while rest>0:
            n=min(16,rest); rest-=n
            out=out<<n|c.raw((v>>rest)&((1<<n)-1),n)
        return out
    def signed(s,c,v,x=0):
        z=0 if c.dec else (v<<1 if v>=0 else ((-v)<<1)-1)
        z=s.code(c,z,x); return (z>>1)^-(z&1)
class Flag:
    def __init__(s,ctx=1): s.m=[BitM() for _ in range(ctx)]
    def code(s,c,v,x=0): return c.bit(int(v),s.m[x])

# ---- 5.7 ----
def within(c,v,mx):
    if not c.dec and not 0<=v<=mx: raise Arg('within')
    if mx==0: return 0
    s=max(0,mx.bit_length()-30); t=mx>>s
    a=c.uniform(v>>s,t+1)
    if s==0: return a
    low=(1<<s)-1
    if a==t: return a<<s|within(c,v&low,mx&low)
    o=0; n=s
    while n>0:
        k=min(16,n); n-=k; o=o<<k|c.raw((v>>n)&((1<<k)-1),k)
    return a<<s|o

# ---- 5.4 ----
class Frequent:
    def __init__(s,L=12): s.L=L; s.t={}
    def code(s,c,v,n,x=0):
        if n<=0: raise Bad('n0')
        if not c.dec and not 0<=v<n: raise Arg('num')
        if n==1: return 0
        bits=(n-1).bit_length(); low=max(0,bits-s.L); p=0
        for at in range(bits-1,low-1,-1):
            if (2*p+1)<<at>=n: p=2*p; continue
            k=(x,(1<<(bits-1-at))+p); m=s.t.get(k)
            if m is None: m=s.t[k]=BitM()
            p=2*p+c.bit((v>>at)&1,m)
        if low>0:
            b=p<<low; return b+c.uniform(v-b,min(1<<low,n-b))
        return p
class Runs:
    def __init__(s,L=12): s.f=Frequent(L); s.prev=-1; s.move=2; s.t={}
    def code(s,c,v,n,x=0):
        if n<=0: raise Bad('n0')
        if not c.dec and not 0<=v<n: raise Arg('num')
        if n==1: s.prev=0; return 0
        mv=0 if v==s.prev else 1 if v==s.prev+1 else 2
        m=s.t.get((x,s.move))
        if m is None: m=s.t[(x,s.move)]=Cdf(3)
        mv=c.symbol(mv,m)
        if mv>2: raise Bad('move')
        if mv==2:
            v=s.f.code(c,v,n,x)
            if v in (s.prev,s.prev+1): raise Bad('runs2')
        else: v=s.prev+mv
        if not 0<=v<n: raise Bad('range')
        s.prev=v; s.move=mv; return v
class Follow:
    def __init__(s,L=12): s.f=Frequent(L); s.a=s.n=None; s.run=0; s.two={}; s.one={}; s.m=[BitM() for _ in range(48)]
    def code(s,c,v,n,x=0):
        if n<=0: raise Bad('n0')
        if n>65536 or (not c.dec and not 0<=v<n): raise Arg('num')
        if s.n is None: s.n=n
        if s.n!=n or x: raise (Bad if c.dec else Arg)('follow use')
        if n==1: return 0
        if s.a is None: s.a=s.b=n
        h=((s.a*2654435761+s.b*2654445111)&M32)>>16
        g=s.two.get(h); st=2
        if g is None: g=s.one.get(s.a); st=1
        if g is None: g=s.a+1; st=0; g=0 if g>=n else g
        hit=c.bit(int(v==g),s.m[st*16+min(s.run,15)])
        if hit: v=g; s.run+=1
        else:
            s.run=0; v=s.f.code(c,v,n)
            if v==g: raise Bad('follow')
        s.two[h]=v; s.one[s.a]=v; s.b=s.a; s.a=v
        return v

# ---- 5.5 ----
class Counts:
    def __init__(s): s.flag=Flag(); s.i=Int(); s.t=None
    def begin(s,c,counts,kinds):
        one=s.flag.code(c,0 if c.dec else all(x==1 for x in counts))
        if one: cs=[1]*kinds
        else: cs=[s.i.code(c,0 if c.dec else counts[k]-1)+1 for k in range(kinds)]
        if sum(cs)>(1<<31)-1: raise Bad('total')
        s.t=Table(cs)
    def code(s,c,v):
        v=c.counted(v,s.t); s.t.dec1(v); return v

def int_list(c,vals,k):               # 5.5: 最小は引いてあるので最初の 0 は書かない。2番目から 差−1 を1つの Integer で
    im=Int(); out=[0]
    for i in range(1,k):
        out.append(out[-1]+1+im.code(c,0 if c.dec else vals[i]-vals[i-1]-1))
        if out[-1]>M64: raise Bad('list')
    return out

class Bytes:                          # 5.2 節の手順4と、繰返し予想
    def __init__(s,rep): s.rep=rep; s.hi={}; s.lo={}; s.past=bytearray(); s.where={}; s.m=[BitM() for _ in range(32)]
    def one(s,c,b,ctx):
        m=s.hi.get(ctx)
        if m is None: m=s.hi[ctx]=Cdf(16)
        h=c.symbol(b>>4,m); m=s.lo.get((ctx,h))
        if m is None: m=s.lo[(ctx,h)]=Cdf(16)
        return h<<4|c.symbol(b&15,m)
    def code(s,c,data,n,head=b''):    # head=共通する先頭
        ctx=head[-1] if head else 0; h=0; at=None; run=0; out=bytearray()
        for b in head[-4:]: h=(h<<8|b)&M32
        if s.rep and len(s.past)>=1048576: s.past=bytearray(); s.where={}
        for i in range(n):
            b=0 if c.dec else data[i]; done=False
            if s.rep:
                w=((h*2654435761)&M32)>>16
                if at is None: at=s.where.get(w); run=0
                s.where[w]=len(s.past)
                if at is not None:
                    g=s.past[at]
                    if c.bit(int(b==g),s.m[min(run,31)]): b=g; done=True; at+=1; run+=1
                    else: at=None; run=0
            if not done: b=s.one(c,b,ctx)
            if s.rep: s.past.append(b); h=(h<<8|b)&M32
            ctx=b; out.append(b)
        return bytes(out)
class SortedText:                     # 5.5 の部品。共通の数、残りの数、残りのバイト
    def __init__(s,rep): s.cm=Int(); s.rs=Int(); s.by=Bytes(rep); s.prev=b''
    def code(s,c,x):
        p=0; prev=s.prev
        if not c.dec:
            while p<min(len(x),len(prev)) and x[p]==prev[p]: p+=1
        p=s.cm.code(c,p)
        if p>len(prev): raise Bad('prefix')
        n=s.rs.code(c,0 if c.dec else len(x)-p); x=prev[:p]+s.by.code(c,b'' if c.dec else x[p:],n,prev[:p])
        s.prev=x; return x
def str_list(c,items,rep):            # 種類の数は使う側が整数で書く(ここでは新しい Integer)
    k=Int().code(c,0 if c.dec else len(items)); st=SortedText(rep); out=[]
    for i in range(k):
        x=st.code(c,None if c.dec else items[i])
        if i>0 and x<=out[-1]: raise Bad('order')
        out.append(x)
    return out

# ---- 10.5.5 数の列 ----
import math
LO=-(1<<63); HI=(1<<63)-1
def w64(d): return ((d+(1<<63))&M64)-(1<<63)      # 下位64ビットを符号つきとみなす
def from_ulong(u): return w64(u^(1<<63))           # 最上位のビットを反転
def to_ulong(v): return (v&M64)^(1<<63)
def prep(v):
    mn=min(v); mx=max(v); g=0
    for x in v: g=math.gcd(g,abs(x-v[0]))
    if mx-mn>=1<<62 or mx==mn: g=1
    return mn,g,[(x-mn)//g for x in v]
class Diff:
    def __init__(s,ctx): s.ctx=ctx; s.i=Int(65 if ctx else 1); s.f=Flag(2 if ctx else 1); s.last=0; s.sg=0
    def code(s,c,d):                               # d は符号つき64ビット
        a=s.i.code(c,abs(d),s.last if s.ctx else 0); s.last=a.bit_length()
        if a==0: return 0
        g=s.f.code(c,d<0,s.sg if s.ctx else 0); s.sg=g
        if a>1<<63 or (a==1<<63 and not g): raise Bad('mag')
        return -a if g else a
def encode(way,v,dlist=None):                      # 見出し、一覧、行を1本で続けて書く
    if not v: return Enc().finish()
    mn,g,x=prep(v); c=Enc(); run(c,way,len(v),mn,g,x,dlist); return c.finish()
def decode(b,N,lo=LO,hi=HI):
    c=Dec(b)
    if N==0: return 0,[],c.finish()
    way,mn,g,x=run(c,0,N,0,1,None,None); r=[mn+z*g for z in x]
    if any(not lo<=y<=hi for y in r): raise Bad('type')
    return way,r,c.finish()
def run(c,way,N,mn,g,x,dl):
    d=c.dec; way=c.uniform(way,32)
    if not 1<=way<=9: raise Bad('way')
    H=Int(3); mn=H.signed(c,mn,0); g=H.code(c,g-1,1)+1
    get=(lambda i:0) if d else (lambda i:x[i]); R=range(N)
    if way==1: return way,mn,g,[0]*N
    if way==2: mx=H.code(c,0 if d else max(x),2); return way,mn,g,[within(c,get(i),mx) for i in R]
    if way==3: m=Int(); return way,mn,g,[m.code(c,get(i)) for i in R]
    if way==4:
        m=Diff(True); p=0; out=[]
        for i in R: p=(p+m.code(c,0 if d else w64(x[i]-p)))&M64; out.append(p)
        return way,mn,g,out
    if way==8:
        k=H.code(c,0 if d else len(dl),2)
        if k>65535: raise Bad('kinds8')
        im=Int(2); L=[]
        for i in range(k):
            L.append(im.signed(c,0 if d else dl[0],0) if i==0 else L[-1]+1+im.code(c,0 if d else dl[i]-dl[i-1]-1,1))
            if L[-1]>HI: raise Bad('list8')
        ix={y:i+1 for i,y in enumerate(L)}; f=Frequent(16); m=Diff(False); p=0; out=[]
        for i in R:
            q=0 if d else w64(x[i]-p); j=f.code(c,ix.get(q,0),k+1)
            if j: q=L[j-1]
            else:
                q=m.code(c,q)
                if q in ix: raise Bad('escape')
            p=(p+q)&M64; out.append(p)
        return way,mn,g,out
    U=None if d else sorted(set(x)); k=H.code(c,0 if d else len(U),2)
    if k==0 or k>N: raise Bad('kinds')
    if way in(6,7) and k>65536 or way==9 and k>256: raise Bad('kinds max')
    L=int_list(c,U,k); ids=[0]*N
    if not d: ix={y:i for i,y in enumerate(L)}; ids=[ix[y] for y in x]
    if way==5:
        m=Counts(); cs=[0]*k
        if not d:
            for y in ids: cs[y]+=1
        m.begin(c,cs,k)
        if m.t.total!=N: raise Bad('sum')
        return way,mn,g,[L[m.code(c,y)] for y in ids]
    if way==9:
        m=Frequent(min(8,max(1,(k-1).bit_length()))); p=k; out=[]
        for y in ids: p=m.code(c,y,k,p); out.append(L[p])
        return way,mn,g,out
    m=Runs(16) if way==6 else Follow(16)
    return way,mn,g,[L[m.code(c,y,k)] for y in ids]
