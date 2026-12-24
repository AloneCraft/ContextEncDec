exec(open('D:/CodexTemp/ContextEncDec/critic/ints.py',encoding='utf-8').read().split("print(N)")[0])
real=lambda n:[r for r in D[n] if r['real']]
G={'元の実82':real('調整68')+real('確認49'),'全DLL28':real('全DLL28'),'新実60':real('新実60'),'人工35':[r for r in D['調整68'] if not r['real']],'種2組':D['種501']+D['種777'],'罠17':D['罠17']}
def go(t,L,extra=()):
    C=[ix[x] for x in L];print(t,len(L))
    for g,rs in G.items():
        b=sum(m(r['s'],A) for r in rs);best=sum(m(r['s'],C) for r in rs);w=max((m(r['s'],C)/m(r['s'],A)-1,r['name']) for r in rs if m(r['s'],C)-m(r['s'],A)>8 or 1)
        o=[]
        for th in (0,.02,.05,.1):
            tot=k=0
            for r in rs:
                q=sorted((r['e'][i],i) for i in C if r['e'][i]>0 and r['s'][i]>0);c=q[0][1]
                if th and len(q)>1 and q[1][0]<=q[0][0]*(1+th): k+=1;c=min((q[0][1],q[1][1]),key=lambda i:r['s'][i])
                tot+=r['s'][c]
            o.append(f'{th*100:.0f}%→{(tot/b-1)*100:.3f}%({k}/{len(rs)})')
        print(f'   {g}: 組の最小 {(best/b-1)*100:.3f}% 最悪{w[0]*100:.0f}% {w[1]} | 見積り選択, 2位確認の幅:',' '.join(o))
s=['定数','範囲で公平','整数','一覧+減らす','一覧+Runs','一覧+続きの予想','よく出る差だけ一覧']
go('甲',s); go('乙 甲+直前の値',s+['一覧+直前の値']); go('丙 乙+差+前のけた',s+['一覧+直前の値','差+前のけた']); go('丁 丙+よく出る値',s+['一覧+直前の値','差+前のけた','よく出る値だけ一覧'])
go('戊 丁+整数そのまま+整数+前のけた',s+['一覧+直前の値','差+前のけた','よく出る値だけ一覧','整数そのまま','整数+前のけた'])
go('丁-Runs',[x for x in s if x!='一覧+Runs']+['一覧+直前の値','差+前のけた','よく出る値だけ一覧'])
go('丁-続き',[x for x in s if x!='一覧+続きの予想']+['一覧+直前の値','差+前のけた','よく出る値だけ一覧'])
rs=[r for r in D['全DLL28'] if '順不同' not in r['name']]; O=[ix[x] for x in ('定数','整数','差(仕様の符号つき)','範囲で公平','一覧+公平','一覧+固定の表','一覧+Frequent','一覧+Runs')]
print('全DLL 並んだ列',len(rs),'関係の担当の単独候補の最小',sum(m(r['s'],O) for r in rs),'続きの予想などを含む最小',sum(m(r['s'],A) for r in rs))
