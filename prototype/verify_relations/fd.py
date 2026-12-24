# 従属の数を、書き出した値から独立に数える。条件: 100 行以上の表、NULL でない行 100 以上、定数でない、同じ文脈の 2 回目以降が 1 割以上
import json,struct,sys,collections
W='D:/CodexTemp/ContextEncDec/verify_relations/ex_'+sys.argv[1]; sc=json.load(open(W+'.schema.json',encoding='utf-8')); f=open(W+'.values.bin','rb'); T={}
I=lambda:struct.unpack('<i',f.read(4))[0]
for t in sc:
    cols=[]
    for c in t['cols']:
        n=I(); v=struct.unpack('<%di'%n,f.read(4*n)); m=I(); f.seek(4*max(m,0),1); m=I()
        for _ in range(max(m,0)): f.seek(I(),1)
        cols.append(dict(c,v=v))
    T[t['name']]=cols
allp=st=p99=p95=ncol=solved=same=0; ma=ms=mk=mks=0; names=[]; excl=0
for tn,cs in T.items():
    if len(cs[0]['v'])<100: continue
    for x,c in enumerate(cs):
        v=c['v']; idx=[r for r in range(len(v)) if v[r]>=0]; n=len(idx)
        if n<100: continue
        top=max(collections.Counter(v[r] for r in idx).values())
        if top==n: continue
        mask=c['maskof']>=0; any_=any1=False
        if mask: mk+=1
        else: ncol+=1
        for a,ca in enumerate(cs):
            if a==x or ca['maskof']==x or c['maskof']==a: continue
            srcs=[(ca['name'],ca['v'],1)]
            if ca['fk']:
                for b,cb in enumerate(T[ca['fk']]):
                    if ca['fk']!=tn or (b!=x and cb['maskof']!=x and c['maskof']!=b): srcs.append((ca['name']+'→'+cb['name'],[cb['v'][i] if i>=0 else -1 for i in ca['v']],2))
            for nm,s,k in srcs:
                pc=collections.Counter((s[r],v[r]) for r in idx); kinds=len({q[0] for q in pc})
                if n-kinds<0.1*n: continue
                best={}
                for (q,_),m in pc.items(): best[q]=max(best.get(q,0),m)
                e=n-sum(best.values())
                if mask: ma+=1; ms+=e==0
                else: allp+=1; st+=e==0; 
                if e==0:
                    any_=True; any1|=k==1
                    if not mask: names.append(tn+': '+nm+' => '+c['name'])
                elif not mask and top/n<0.95: p99+=1-e/n>=0.99; p95+=0.95<=1-e/n<0.99
        if any_:
            if mask: mks+=1
            else: solved+=1
        same+=any1 and not mask
print(sys.argv[1],'値の組',allp,'完全',st,'99%',p99,'95%',p95,'列',ncol,'決まる列',solved,'同じ行だけ',same,'/ 印の組',ma,'完全',ms,'印',mk,'決まる印',mks); print(names)
