import json,struct,sys,os
def load(n):
    W='D:/CodexTemp/ContextEncDec/verify_relations/ex_'+n;sc=json.load(open(W+'.schema.json',encoding='utf-8-sig'));b=open(W+'.values.bin','rb').read();p=0;L=[]
    def i():
        nonlocal p;v=struct.unpack_from('<i',b,p)[0];p+=4;return v
    for t in sc:
        for c in t['cols']:
            n1=i();p+=4*n1;n2=i();nums=None
            if n2>=0: nums=n2;p+=4*n2
            n3=i();w=None
            if n3>=0:
                w=[]
                for _ in range(n3): k=i();w.append(b[p:p+k]);p+=k
            L.append((t['name']+'.'+c['name'],n1,nums,w,c['text']))
    assert p==len(b);return L
if __name__=='__main__':
    for n in ('net10','asp','files'):
        L=load(n);T=[(a,w) for a,_,_,w,_ in L if w];tot=sum(len(x) for _,w in T for x in w);cnt=sum(len(w) for _,w in T);seen=set();dup=dc=0;R=[]
        for a,w in T:
            d=[x for x in w if x in seen];dup+=sum(map(len,d));dc+=len(d);R.append((sum(map(len,w)),a,len(w),len(d),sum(map(len,d))));seen.update(w)
        print(n,'一覧のある列',len(T),'値',cnt,'バイト',tot,'先の一覧にもある値',dc,'バイト',dup)
        for r in sorted(R,reverse=True)[:9]: print('   ',r)
