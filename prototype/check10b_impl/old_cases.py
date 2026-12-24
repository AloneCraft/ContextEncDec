import random, json, sys
from align import *
R=random.Random(10); lo=-(1<<63); hi=(1<<63)-1
S={}
def add(n,v): S[n]=v
add('1行0',[0]); add('1行最小',[lo]); add('1行最大',[hi]); add('K=1を300行',[7]*300); add('K=1最小を50行',[lo]*50)
add('最小と最大2行',[lo,hi]); add('最大と最小2行',[hi,lo]); add('2行の差が2^63',[0-(1<<62),(1<<62)]); add('2^63の差、逆順',[(1<<62),0-(1<<62)]); add('2^63-1の差',[0,hi,0,hi])
add('最小最大の交互1025',[lo if i%2==0 else hi for i in range(1025)]); add('最小0最大の乱れ',[R.choice([lo,0,hi]) for _ in range(500)])
add('64ビット乱数',[R.randint(lo,hi) for _ in range(2000)]); add('62ビット乱数',[R.getrandbits(62) for _ in range(1000)]); add('負だけ',[-R.getrandbits(40) for _ in range(1000)])
add('2行',[5,3]); add('3種',[-1,0,1]); add('等差',[i*60 for i in range(1500)]); add('下がる等差',[hi-3*i for i in range(1500)])
add('乱れ40種',[R.randrange(40) for _ in range(3000)]); add('連なり',[i//7%90 for i in range(3000)]); add('周期200',[i*37%200 for i in range(3000)])
add('たまに飛ぶ',[(R.randrange(1<<30) if R.randrange(50)==0 else i*4) for i in range(3000)]); add('固有の並べ替え',R.sample(range(5000),5000))
add('偏り',[min(int(R.expovariate(.3)),300)*10-50 for _ in range(4000)]); add('256種',[R.randrange(256) for _ in range(3000)]+list(range(256))); add('257種',[R.randrange(257) for _ in range(3000)]+list(range(257)))
add('周期の語',[ord(ch) for ch in 'the cat sat on the mat and the dog sat on the cat '*60])
for e in (30,31,32,62,63):
    for dd in (-1,0,1):
        m=(1<<e)+dd
        if m<=hi*2+1: add(f'範囲2^{e}{dd:+d}',[lo,lo+m if lo+m<=hi else hi]+[lo+R.randint(0,m) for _ in range(300)]+[lo+m-R.randrange(4) for _ in range(20)])
p=list(range(65536)); R.shuffle(p); add('65536種の順不同',p+[R.choice(p) for _ in range(1500)])
add('65536種の並び',list(range(65536))+p[:800]+p[:800])
for t in range(60):
    n=R.randrange(1,600); k=R.choice([1,2,3,5,16,17,100,1000]); base=[R.randint(lo,hi)>>R.randrange(0,63) for _ in range(k)]
    kind=R.randrange(3); x=[]; cur=0
    for i in range(n):
        cur=R.randrange(k) if kind==0 or R.random()<.1 else (cur+1)%k if kind==1 else cur
        x.append(base[cur])
    add(f'乱数の列{t}',x)
def w64(d): return ((d+(1<<63))&M64)-(1<<63)
out=[]
for n,v in S.items():
    mn,g,x=prep(v); K=len(set(x)); N=len(v)
    ds={}
    q=0
    for z in x: ds[w64(z-q)]=ds.get(w64(z-q),0)+1; q=z
    wide=max(abs(b-a) for a,b in zip([0]+x,x))>=1<<63
    for way in range(1,10):
        if way==1 and K>1: continue
        if way==9 and K>256: continue
        if way in(5,6,7) and K>65536: continue
        base=dict(k='way',name=n,way=way,id=ID[way],v=v,wide=wide,K=K)
        if way!=8: out.append(base); continue
        two=sorted(a for a,b in ds.items() if b>=2)[:65535]
        lists=[[],two,sorted(ds)[:65535]] if K<60000 else [two,sorted(ds)[:65535]]
        seen=[]
        for L in lists:
            if L not in seen: seen.append(L); out.append(dict(base,d=L))
json.dump(None,sys.stdout)
# 文字列の一覧
def sl(L): return sorted(set(L))
T=['System','Text','Json','.dll','/','ja','en-US','runtimes','日本','é','😀','\0','a','ab','abc','_','0','1','9.0']
LS=[[b''],[b'a'],[b'',b'\x00'],[b'\xff'],sl([b'a'*i for i in range(60)]),sl([''.join(R.choice(T) for _ in range(R.randrange(1,8))).encode() for _ in range(1500)]),sl([bytes(R.randrange(256) for _ in range(R.randrange(0,6))) for _ in range(800)]),sl(['長い文字列'.encode()*400,b'x'*70000,b'x'*70001+b'y'])]
for t in range(40): LS.append(sl([''.join(R.choice(T[:R.randrange(2,19)]) for _ in range(R.randrange(0,9))).encode() for _ in range(R.randrange(1,200))]))
for L in LS:
    for rep in (False,True): out.append(dict(k='list',v=[x.hex() for x in L],rep=rep))
# 記号を混ぜた列
def straddle(n,end):   # 桁上がりの境目(2^64)をまたぐ区間を選び続ける
    c=Enc(); o=[]; ex=0
    for i in range(n):
        X=(1<<64)-c.low
        if c.low+c.range>=(1<<64) and not c.carry and i>3:
            if end and i>n-6:   # 和がちょうど 2^64 になる区切りを探す
                for v in range(1,3000):
                    if X%v==0:
                        r=X//v; m=c.range//r
                        if m<1<<31 and m>v and c.range//m==r: o.append(['U',v,m]); c.uniform(v,m); ex+=1; break
                else: m=R.randrange(2,1<<20); v=min(X//(c.range//m),m-1); o.append(['U',v,m]); c.uniform(v,m)
                continue
        b=R.choice([1,3,8,13,16]); r=c.range>>b
        v=max(0,min(X//r,(1<<b)-1)) if X>0 else 0
        if i%40==39: v=R.randrange(1<<b)
        o.append(['R',v,b]); c.raw(v,b)
    return o,ex
exact=0
base=dict(k='ops',K=[16,1,2,3,15],cnt=[1],num=[])
for t in range(300):
    o,e=straddle(R.randrange(5,150),t%2); exact+=e; out.append(dict(base,ops=o))
for t in range(150):
    ks=[R.randrange(1,17) for _ in range(5)]; cnt=[R.choice([0,1,1,2,5,1000]) for _ in range(R.randrange(1,40))]+[1]; left=cnt[:]
    if t%10==0: cnt=[(1<<31)-1-3,1,2]; left=cnt[:]
    nums=[[R.choice(['Runs','Frequent','Even']),R.randrange(1,4),R.randrange(1,17)] for _ in range(4)]; o=[]; last=[0]*4
    for _ in range(R.randrange(0,500)):
        k=R.choice('BSRUCWNNN')
        if k=='B': o.append(['B',R.randrange(4),int(R.random()<.1)])
        elif k=='S': o.append(['S',R.randrange(5),R.randrange(16)])
        elif k=='R': b=R.randrange(1,33); o.append(['R',R.choice([0,(1<<b)-1,R.getrandbits(b)]),b])
        elif k=='U': n=R.choice([1,2,3,65535,65536,65537,(1<<30)-1,1<<30,(1<<30)+1,(1<<31)-2,(1<<31)-1,R.randrange(1,1<<31)]); o.append(['U',R.choice([0,n-1,R.randrange(n)]),n])
        elif k=='C':
            z=[i for i,x in enumerate(left) if x]
            if z: i=R.choice(z); left[i]-=1; o.append(['C',i])
        elif k=='W': m=R.choice([0,1,(1<<30)-1,1<<30,(1<<30)+1,(1<<31)-1,1<<31,(1<<31)+1,(1<<46)-1,1<<46,1<<47,1<<63,M64,M64-1,R.getrandbits(64)>>R.randrange(64)]); o.append(['W',R.choice([0,m,m//2,R.randint(0,m),max(0,m-R.randrange(9))]),m])
        else:
            i=R.randrange(4); n=R.choice([1,2,3,17,4097,65536,100000,(1<<31)-1,last[i]+1,last[i]+2]); n=min(n,(1<<31)-1)
            v=min(n-1,R.choice([last[i],last[i]+1,R.randrange(n),n-1,0])); last[i]=v; o.append(['N',i,v,n,R.randrange(nums[i][1])])
    out.append(dict(k='ops',K=ks,cnt=cnt,num=nums,ops=o))
with open('cases.jsonl','w') as f:
    for x in out: f.write(json.dumps(x)+'\n')
print(len(out),'件  うち ways',sum(x['k']=='way' for x in out),'list',sum(x['k']=='list' for x in out),'ops',sum(x['k']=='ops' for x in out),' ちょうど2^64',exact)
