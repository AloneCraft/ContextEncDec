# 壊した入力と、試作の書込み器では作れない入力を、両方の復号器で読む
import json,sys,random,collections
from multiprocessing import Pool
from ced import *
R=random.Random(77)
def craft(f,N):
    c=Enc(); f(c); return c.finish().hex(),N
def head(c,way,mn=0,g=1,k=None): 
    c.uniform(way,32); H=Int(3); H.signed(c,mn,0); H.code(c,g-1,1)
    if k is not None: H.code(c,k,2)
def crafted():
    o=[]
    def add(n,f,N): b,N=craft(f,N); o.append((n,b,N))
    for w in (0,10,17,31): add(f'書き方の番号{w}',lambda c:head(c,w),1)
    add('種類0',lambda c:head(c,5,k=0),3); add('種類がNより多い',lambda c:head(c,6,k=4),3)
    def mag(w,a,neg):
        def f(c):
            head(c,w,k=0 if w==8 else None); m=Int(65 if w==4 else 1); s=Flag(2)
            m.code(c,a,0); s.code(c,neg,0)
        return f
    for w in (4,8):
        add(f'{w}: 大きさ2^63で負',mag(w,1<<63,1),1); add(f'{w}: 大きさ2^63で正',mag(w,1<<63,0),1); add(f'{w}: 大きさ2^63+1',mag(w,(1<<63)+1,1),1); add(f'{w}: 大きさ2^64-1',mag(w,M64,0),1)
    def esc(c): head(c,8,k=1); im=Int(2); im.signed(c,5,0); Frequent(16).code(c,0,2); Int().code(c,5); Flag().code(c,0)
    add('8: 一覧にある差が0番',esc,1)
    def l8(c): head(c,8,k=2); im=Int(2); im.signed(c,HI,0); im.code(c,0,1); Frequent(16).code(c,1,3)
    add('8: 一覧の差があふれる',l8,1)
    def l5(c): head(c,6,k=3); im=Int(); im.code(c,M64); im.code(c,0); Runs(16).code(c,0,3); 
    add('一覧があふれる(1行目だけ使う)',lambda c:(l5(c)),1)
    def l5b(c):
        head(c,6,mn=LO,k=3); im=Int(); im.code(c,M64-1); im.code(c,5); r=Runs(16)
        for z in (0,1,2): r.code(c,z,3)
    add('一覧があふれて小さい順でない',l5b,3)
    add('最小+値x公約数が型を超える',lambda c:(head(c,3,mn=HI),Int().code(c,1)),1)
    add('公約数が大きく2^64を超える',lambda c:(head(c,3,mn=0,g=1<<63),Int().code(c,2)),1)
    add('公約数2^64',lambda c:(c.uniform(3,32),(lambda H:(H.signed(c,0,0),H.code(c,M64,1)))(Int(3)),Int().code(c,0)),1)
    def cn(cs,N):
        def f(c): head(c,5,k=len(cs)); Int().code(c,0) if 0 else None; im=Int(); [im.code(c,0) for _ in cs[1:]]; Flag().code(c,0); z=Int(); [z.code(c,x-1) for x in cs]
        return f
    add('回数の合計がNと違う',cn([1,1,5],3),3); add('回数の合計が2^31',cn([1<<31,1],3),3)
    def k257(c): head(c,9,k=257); im=Int(); [im.code(c,0) for _ in range(256)]; f=Frequent(8); f.code(c,1,257,0)
    add('9: 種類257',k257,257)
    def big(way):
        def f(c): head(c,way,k=65537); im=Int(); [im.code(c,0) for _ in range(65536)]; c.bit(1,BitM())
        return f
    add('6: 種類65,537',big(6),65537); add('7: 種類65,537',big(7),65537)
    def fo(c): head(c,7,k=3); im=Int(); im.code(c,0); im.code(c,0); c.bit(0,BitM()); Frequent(16).code(c,0,3)
    add('7: 外れで予想と同じ番号',fo,1)
    def fo2(c): fo.__wrapped__(c) if 0 else None; head(c,6,k=3); im=Int(); im.code(c,0); im.code(c,0); c.symbol(2,Cdf(3)); Frequent(16).code(c,0,3)
    add('6: 2で前+1の番号',fo2,1)
    return o
def dec(a):
    b,N=a
    try: w,r,u=decode(bytes.fromhex(b),N); return f'ok {w} '+','.join(map(str,r))
    except Bad as e: return 'EX '+str(e)
    except Exception as e: return '!! '+repr(e)
if __name__=='__main__':
    if sys.argv[1]=='make':
        o=crafted(); ncraft=len(o); C=open('cases.jsonl').read().splitlines(); P=open('proto.txt').read().splitlines(); z=[]
        for a,b in zip(C,P):
            j=json.loads(a)
            if j['k']!='way': break
            n=len(j.get('v',j.get('u')))
            if 0<n<=700: z.append((f"{j['way']}",b.split()[1],n))
        for t in range(int(sys.argv[2])):
            n,h,N=R.choice(z); b=bytearray.fromhex(h); q=R.randrange(4)
            if q<3: 
                for _ in range(1 if q else 3): p=R.randrange(min(len(b),R.choice([4,12,10**6]))); b[p]^=1<<R.randrange(8)
            else: b=b[:R.randrange(len(b))]
            o.append(('壊し '+n,b.hex(),N))
        json.dump(o,open('mut.json','w')); open('mut.jsonl','w').write(''.join(json.dumps(dict(k='dec',b=b,n=N))+'\n' for _,b,N in o)); print(ncraft,len(o))
    else:
        o=json.load(open('mut.json')); P=open('mut.txt',encoding='utf8').read().splitlines(); t=collections.Counter(); show=collections.Counter()
        with Pool(4) as p: M=p.map(dec,[(b,N) for _,b,N in o],20)
        for (n,b,N),m,q in zip(o,M,P):
            q=q.rstrip(); m=m.rstrip(); same='値が同じ' if m==q and m[:2]=='ok' else '両方例外' if m[:2]=='EX' and q[:2]=='EX' else '自分だけ例外' if q[:2]=='ok' and m[:2]!='ok' else '試作だけ例外' if m[:2]=='ok' and q[:2]=='EX' else '値が違う'
            t[same]+=1
            if not n.startswith('壊し'): print(n,'|',same,'|',m[:50],'|',q[:90])
            elif same not in('値が同じ','両方例外'):
                k=(n,same,m[:20] if m[:2]!='ok' else 'ok',q[:60] if q[:2]!='ok' else 'ok'); show[k]+=1
        for k,c in show.most_common(): print(c,k)
        print(dict(t),len(o))
