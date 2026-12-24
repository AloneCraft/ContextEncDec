import json,collections
R=[json.loads(l) for l in open('res.jsonl',encoding='utf8')]; R=list({r[0]:r for r in R}.values()); t=collections.defaultdict(lambda:[0,0,0]); st=collections.Counter()
for r in R:
    k=(r[1],str(r[2])); t[k][0]+=1; t[k][1]+=r[3]; t[k][2]+=r[4]; st.update(r[9]); st[r[5]]+=bool(r[5])
    if not r[3] or not r[4]: print('違い',r)
for k in sorted(t): print(k,'件数',t[k][0],'バイト一致',t[k][1],'往復',t[k][2])
print('合計',[sum(x[i] for x in t.values()) for i in range(3)],'幅2^63以上',sum(bool(r[8]) for r in R),dict(st))
