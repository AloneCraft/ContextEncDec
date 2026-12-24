# Uniform の 3 つの作り方の損(ビット/件)。range の動きだけをまねる。low は大きさに影響しない
import random,math
M=1<<64
class C:
    def __init__(s): s.r=M-1; s.sh=0
    def nar(s,w):
        assert w>=1; s.r=w
        if w<1<<32: s.r=(w<<32)%M; s.sh+=1
    def u1(s,n): s.nar(s.r//n)
    def bits(s): return s.sh*32+64-math.log2(s.r)
    def raw(s,n): s.nar(s.r>>n)
def spec(c,v,n):
    if n<=65536: c.u1(n);return
    t=(n-1)>>16; c.u1(t+1); h=v>>16; c.u1(((n-1)&65535)+1 if h==t else 65536)
def one(c,v,n): c.u1(n)
def cut(c,v,n):
    mx=n-1
    while True:
        if mx==0: return
        s=max(0,mx.bit_length()-16); t=mx>>s; h=v>>s; c.u1(t+1)
        if s==0: return
        k=(1<<s)-1
        if h==t: v&=k; mx&=k; continue
        while s>0: q=min(16,s); s-=q; c.raw(q)
        return
random.seed(5); K=60000
for n in (65537,65909,70000,100001,131073,200000,1000000,1<<24,(1<<24)+1,10**8,10**9,(1<<31)-1):
    V=[random.randrange(n) for _ in range(K)]; o=[]
    for f in (spec,one,cut):
        c=C(); [f(c,v,n) for v in V]; o.append(c.bits()/K-math.log2(n))
    print(f'{n:>11} 仕様 {o[0]:.5f}  1回で割る {o[1]:.5f}  上を細かく {o[2]:.5f}')
