import json,random
from ced import *
from mut import craft,head
# N=3 で、1 行目に起きる規則違反
def f7(c): head(c,7,k=3); im=Int(); im.code(c,0); im.code(c,0); c.bit(0,BitM()); Frequent(16).code(c,0,3)
def f6(c): head(c,6,k=3); im=Int(); im.code(c,0); im.code(c,0); c.symbol(2,Cdf(3)); Frequent(16).code(c,0,3)
def f6b(c): head(c,6,k=3); im=Int(); im.code(c,0); im.code(c,0); c.symbol(0,Cdf(3))
def ok7(c): head(c,7,k=3); im=Int(); im.code(c,0); im.code(c,0); m=Follow(16); [m.code(c,z,3) for z in (2,0,1)]
o=[('7 外れで予想と同じ',f7),('6 2で前+1',f6),('6 最初に前と同じ(-1)',f6b),('7 正しい',ok7)]
open('ex.jsonl','w').write(''.join(json.dumps(dict(k='dec',b=craft(f,3)[0],n=3))+'\n' for _,f in o))
import subprocess; subprocess.run(['./proto/bin/Release/net10.0/cmp.exe','ex.jsonl','ex.txt'],check=True)
for (n,f),q in zip(o,open('ex.txt',encoding='utf8')):
    try: m=str(decode(bytes.fromhex(craft(f,3)[0]),3))
    except Bad as e: m='EX '+str(e)
    print(n,'|',m,'|',q.strip())
# 見出しの Integer を列ごとに新しくするか、表で 1 つを使い続けるか
R=random.Random(5)
def heads(cols,share):
    c=Enc(); H=Int(3)
    for w,mn,g,x in cols:
        if not share: H=Int(3)
        c.uniform(w,32); H.signed(c,mn,0); H.code(c,g-1,1); H.code(c,x,2)
    return c.finish()
cols=[(R.choice([2,5,6,7,9]),R.randrange(-5,2000),1,R.randrange(1,60000)) for _ in range(12)]
a,b=heads(cols,0),heads(cols,1); print('見出し12列: 列ごとに新しい',len(a),'表で1つ',len(b),'同じバイトか',a==b,'2列目まで',heads(cols[:2],0)==heads(cols[:2],1))
def lists(share):
    c=Enc(); im=Int()
    for L in ([0,3,9,10,50,51,99],[0,5,9,30,31,70]):
        if not share: im=Int()
        for p,q in zip(L,L[1:]): im.code(c,q-p-1)
    return c.finish()
print('一覧2本: 同じバイトか',lists(0)==lists(1),len(lists(0)),len(lists(1)))
