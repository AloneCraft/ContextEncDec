import re
exec(open('D:/CodexTemp/ContextEncDec/critic/strs.py',encoding='utf-8').read().split("print(names)")[0])
G={'元の実32':[c for c in D['元66'].values() if c['real']=='実'],'初見23':list(D['初見23'].values()),'実17':list(D['実17'].values()),'DLL9':list(D['DLL9'].values()),'人工34':[c for c in D['元66'].values() if c['real']!='実']}
def ex(rs,S):
    a=b=n=0;w=(0,'')
    for c in rs:
        y=[v for q,v in c['s'].items() if q in S];x=min(c['s'].values());y=min(y);a+=y;b+=x;n+=y>x*1.01+8;w=max(w,(y/x-1 if y-x>8 else 0,c['info'][1]))
    return f'{(a/b-1)*100:.2f}%({n}列,最悪{w[0]*100:.0f}% {w[1]})'
sets={
 '仕様の今に近い(一覧は実際より良い)':['定数','既出つきText','Text+繰返し','一覧+公平','一覧+回数表を減らす','一覧+Frequent','一覧+Runs'],
 'A 6通り':['定数','Text+繰返し','共通の先頭+繰返し','一覧+回数表を減らす','一覧+次を予想(木)','一覧+Runs'],
 'A2 +次を予想(減らす)':['定数','Text+繰返し','共通の先頭+繰返し','一覧+回数表を減らす','一覧+次を予想(木)','一覧+次を予想(減らす)'],
 'B A2+形・欄ごと':['定数','Text+繰返し','共通の先頭+繰返し','一覧+回数表を減らす','一覧+次を予想(木)','一覧+次を予想(減らす)','形・欄ごと'],
 'C B+形・前の行との差':['定数','Text+繰返し','共通の先頭+繰返し','一覧+回数表を減らす','一覧+次を予想(木)','一覧+次を予想(減らす)','形・欄ごと','形・前の行との差','形・公平'],
 'D C+印つき':['定数','Text+繰返し','共通の先頭+繰返し','一覧+回数表を減らす','一覧+次を予想(木)','一覧+次を予想(減らす)','形・欄ごと','形・前の行との差','形・公平','印つき形・欄ごと','印つき形・前の行との差','印つき形・公平'],
}
for k,S in sets.items():
    print(k); [print('   ',g,ex(rs,S)) for g,rs in G.items()]
print('形の得が出た列'); 
for g,rs in G.items():
    if g=='人工34': continue
    for c in rs:
        a=min(v for q,v in c['s'].items() if '形' not in q);b=min([v for q,v in c['s'].items() if '形' in q],default=10**12)
        if b<a: print('  ',g,c['info'][1],a,'->',b)
