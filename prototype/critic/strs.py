import collections
B='D:/CodexTemp/ContextEncDec/'
def load(p):
    D=collections.OrderedDict()
    for l in open(B+p,encoding='utf-8-sig'):
        t=l.rstrip('\n').split('\t')
        if t[0]=='列': D[t[1]]=dict(real=t[2],s={},info=t)
        elif t[0]=='大' and t[1] in D: D[t[1]]['s'][t[2]]=int(t[3])
    return D
F={'元66':'choose_strings/full.tsv','初見23':'choose_strings/fresh.tsv','実17':'verify_strings/v2.tsv','DLL9':'verify_strings/wd.tsv'}
D={k:load(p) for k,p in F.items()}
names=collections.Counter()
for k in D:
    for c in D[k].values(): names.update(c['s'].keys())
print(names)
for k in D: print(k,len(D[k]),collections.Counter(c['real'] for c in D[k].values()))
G={k+'実':[c for c in d.values() if c['real']=='実'] for k,d in D.items()}
def ex(rs,ok):
    a=b=n=0
    for c in rs:
        x=[v for q,v in c['s'].items() if not q.startswith('Brotli')];y=[v for q,v in c['s'].items() if ok(q) and not q.startswith('Brotli')]
        if not y: continue
        a+=min(y);b+=min(x);n+=min(y)>min(x)*1.01+8
    return f'{(a/b-1)*100:.3f}%({n})'
for x in sorted(names):
    print(f'外す {x:28}',' '.join(f'{g} {ex(rs,lambda q:q!=x)}' for g,rs in G.items() if rs))
import re
for x in ('次を予想','Runs','木','形','欄','減らす','回数で学ぶ','前の行との差','共通の先頭','繰返し','公平','1回ずつ','印','長さ'):
    print(f'含む物を全部外す {x:14}',' '.join(f'{g} {ex(rs,lambda q:x not in q)}' for g,rs in G.items() if rs))
