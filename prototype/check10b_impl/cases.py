import re,random,json,struct
import ced
from ced import *
src=open('old_cases.py',encoding='utf8').read()
# 前回と同じ列の作り方を使う(列だけ)
R=random.Random(10); S={}
ns=dict(random=random,R=R,lo=LO,hi=HI,S=S,M64=M64)
body0=src[src.index('def add('):src.index('def w64(')]
exec(body0,ns); add=ns['add']
# 端の追加
add('0行',[]); add('2^62の幅',[LO,LO+(1<<62)]); add('[-2^62,2^62]の反復',[(-(1<<62),1<<62)[i&1] for i in range(1000)]); add('[-2^62,2^62]の3種',[R.choice([-(1<<62),0,1<<62]) for _ in range(900)])
add('0と最小',[0,LO]); add('最小と0',[LO,0]); add('最小と0の交互',[(LO,0)[i&1] for i in range(700)]); add('差2^63が続く',[(LO,0,LO,0,5)[i%5] for i in range(700)])
add('最大と-1',[HI,-1,HI,-1,0]); add('幅2^63以上の乱れ',[R.choice([LO+R.randrange(9),HI-R.randrange(9),R.randint(LO,HI)]) for _ in range(1500)])
for e in (2,3,5): add(f'公約数2^{62-e}',[((1<<(62-e))*R.randrange(2**e-1))-5 for _ in range(200)])
add('幅2^62-2の2種',[0,(1<<62)-2]); add('幅2^62-1の2種',[7,7+(1<<62)-1]); add('公約数3、幅2^62以上',[0,3*((1<<62)//3+1),3]); add('最初が最小でない公約数',[30,10,50,-90])
for k in (2,3,4,15,16,17,128,129,255,256,257): add(f'{k}種の全部',list(range(k))+[R.randrange(k) for _ in range(1200)]); add(f'{k}種が1回ずつ',R.sample(range(k),k))
for k in (32768,32769,65535,65536,65537):
    p=list(range(k)); R.shuffle(p); add(f'{k}種',[z*3-9 for z in p]+[R.choice(p)*3-9 for _ in range(400)]); add(f'{k}種の順',list(range(k)))
q=[0]
for d in R.sample(range(-40000,40000),66000): q.append(q[-1]+d)
add('差が66000種',q)
U=[('u 端',[0,M64,1<<63,(1<<63)-1]),('u 最大だけ',[M64]*20),('u 0だけ',[0]),('u 乱数',[R.getrandbits(64) for _ in range(1500)]),('u 2^63以上',[(1<<63)+R.randrange(1000) for _ in range(1500)]),('u 小さい値',[R.randrange(300) for _ in range(1500)]),('u 2^63をまたぐ',[(1<<63)-50+i for i in range(100)]),('u 0と2^63',[0,1<<63]*100),('u 最大と0',[M64,0]*100),('u 2^32の倍数',[R.randrange(1<<32)<<32 for _ in range(600)])]
for t in range(120):
    n=R.randrange(1,500); k=R.choice([1,2,3,7,40,300]); base=[R.choice([LO,HI,0,1<<62,-(1<<62),R.randint(LO,HI),R.randrange(-9,9),LO+R.randrange(5),HI-R.randrange(5)]) for _ in range(k)]; mode=R.randrange(4); x=[]; cur=0
    for i in range(n):
        cur=R.randrange(k) if mode==0 or R.random()<.08 else (cur+1)%k if mode==1 else cur if mode==2 else (cur*5+3)%k
        x.append(base[cur])
    add(f'端の混ぜ合わせ{t}',x)
# 実データ(ファイル一覧の列の番号)
def real(path,limit=20000):
    f=open(path+'.values.bin','rb'); rd=lambda n:f.read(n)
    def ints():
        n,=struct.unpack('<i',rd(4)); return list(struct.unpack(f'<{n}i',rd(4*n))) if n>0 else []
    for t in json.load(open(path+'.schema.json',encoding='utf8')):
        for c in t['cols']:
            v=ints(); num=ints(); n,=struct.unpack('<i',rd(4)); sv=[]
            for _ in range(max(n,0)): z,=struct.unpack('<i',rd(4)); sv.append(rd(z))
            yield t['name']+'.'+c['name'],[num[z] for z in v] if num else v,sv
rl=[]; RS=[]; 
for nm in ('files','net10','asp'):
    for name,v,sv in real('D:/CodexTemp/ContextEncDec/verify_relations/ex_'+nm):
        if v and max(v)-min(v)>0: rl.append((nm+' '+name,v))
        if sv: RS.append((nm+' '+name,sv))
rl=[x for x in rl if len(x[1])>300]; R.shuffle(rl)
for n,v in rl[:45]: add('実 '+n,v[:6000])
out=[]; ded=[]
def emit(n,v,u=None):
    mn,g,x=prep(v) if v else (0,1,[]); K=len(set(x)); q=0; ds={}
    for z in x: d=w64(z-q); ds[d]=ds.get(d,0)+1; q=z
    for way in range(1,10) if v else [1]:
        if way==1 and K>1 or way==9 and K>256 or way in(5,6,7) and K>65536: continue
        b=dict(k='way',name=n,way=way,K=K,wide=bool(v) and max(v)-min(v)>=1<<63); b['u' if u else 'v']=u or v
        if way!=8: out.append(b); continue
        two=sorted(a for a,c in ds.items() if c>=2)[:65535]; al=sorted(ds)[:65535]; seen=[]
        for L in ([],two,al):
            if L not in seen: seen.append(L); out.append(dict(b,d=L))
        out.append(dict(b,auto=1))
for n,v in S.items(): emit(n,v)
for n,u in U: emit(n,[from_ulong(z) for z in u],u)
# 文字列の一覧
def sl(L): return sorted(set(L))
s1=src.index("T=['System'"); s2=src.index("for L in LS:")
g=dict(R=R,sl=sl); exec(src[s1:s2],g); LS=g['LS']
LS+=[[b''],[b'',b'a'],[b'a',b'a\x00'],sl([b'abcd'*i for i in range(1,50)]),sl([b'abc',b'abcd',b'abcde',b'abcdef',b'abcdefg']*2),sl(['か'.encode(),'が'.encode(),'\ue000'.encode(),'😀'.encode(),'\uffff'.encode()]),sl([bytes([i]) for i in range(256)]),sl([bytes([i,j]) for i in range(0,256,5) for j in range(0,256,7)])]
R.shuffle(RS)
for n,sv in RS:
    a=sl(sv)
    if 2<len(a) and sum(map(len,a))<60000: LS.append(a)
    if len(LS)>=110: break
for L in LS:
    for rep in (False,True): out.append(dict(k='list',v=[x.hex() for x in L],rep=rep))
with open('cases.jsonl','w') as f:
    for x in out: f.write(json.dumps(x)+'\n')
print(len(out),'件 列',len(S)+len(U),'数',sum(x['k']=='way' for x in out),'文字列の一覧',sum(x['k']=='list' for x in out),'実データの列',min(45,len(rl)))
