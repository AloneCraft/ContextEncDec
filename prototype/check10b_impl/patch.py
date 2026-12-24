s=open('ced.py',encoding='utf8').read()
a=s.index('def int_list('); b=s.index('class Bytes:'); c=s.index('def str_list('); 
new_int='''def int_list(c,vals,k):               # 5.5: 最小は引いてあるので最初の 0 は書かない。2番目から 差−1 を1つの Integer で
    im=Int(); out=[0]
    for i in range(1,k):
        out.append(out[-1]+1+im.code(c,0 if c.dec else vals[i]-vals[i-1]-1))
        if out[-1]>M64: raise Bad('list')
    return out

'''
new_str='''class SortedText:                     # 5.5 の部品。共通の数、残りの数、残りのバイト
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
'''
s=s[:a]+new_int+s[b:c]+new_str
s=s.replace("""        if s.a is None: s.a=s.b=n
""","""        if s.n is None: s.n=n
        if s.n!=n or x: raise (Bad if c.dec else Arg)('follow use')
        if n==1: return 0
        if s.a is None: s.a=s.b=n
""").replace("""        if n>65536 or (not c.dec and not 0<=v<n): raise Arg('num')
        if n==1: return 0
""","""        if n>65536 or (not c.dec and not 0<=v<n): raise Arg('num')
""").replace("s.f=Frequent(L); s.a=None;","s.f=Frequent(L); s.a=s.n=None;")
open('ced.py','w',encoding='utf8').write(s)
