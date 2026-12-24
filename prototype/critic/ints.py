import csv,sys
B='D:/CodexTemp/ContextEncDec/'
sets={'調整68':'choose_ints/result','確認49':'choose_ints/held','全DLL28':'choose_ints/big','新実60':'verify_ints/mine/real','種501':'verify_ints/mine/seed501','種777':'verify_ints/mine/seed777','罠17':'verify_ints/mine/trap'}
D={}
for n,p in sets.items():
    R=list(csv.reader(open(B+p+'_16x1024.tsv',encoding='utf-8-sig'),delimiter='\t'));h=R[0];W=(len(h)-11)//3;N=h[11:11+W]
    D[n]=[dict(name=r[0],real=r[1]=='1',rows=int(r[2]),K=r[3],br=int(r[10]),s=[int(x or 0) for x in r[11:11+W]],e=[int(x or 0) for x in r[11+W:11+2*W]]) for r in R[1:]]
ix={x:i for i,x in enumerate(N)}
A=[i for i in range(W) if N[i] not in('塊ごとに選ぶ','塊ごとに選ぶ(一覧つき)')]
def m(s,S):return min((s[i] for i in S if s[i]>0),default=10**12)
real=lambda n:[r for r in D[n] if r['real']]
print(N)
for n in D: print(n,len(D[n]),'実',len(real(n)),'最小合計(実)',sum(m(r['s'],A) for r in real(n)))
groups={'元の実':real('調整68')+real('確認49'),'全DLL':real('全DLL28'),'新実60':real('新実60')}
def ex(S,rs):
    b=sum(m(r['s'],A) for r in rs);return (sum(m(r['s'],S) for r in rs)/b-1)*100, sum(1 for r in rs if m(r['s'],S)-m(r['s'],A)>max(8,.01*m(r['s'],A)))
base=['定数','等差','整数','差+前のけた','範囲で公平','一覧+減らす','一覧+Runs','一覧+Frequent','よく出る差だけ一覧','一覧+続きの予想','一覧+直前の値']
def show(t,L):
    S=[ix[x] for x in L];print(f'{t:26}',' '.join(f'{g} {ex(S,r)[0]:.3f}%({ex(S,r)[1]})' for g,r in groups.items()))
show('全候補から塊除く',[N[i] for i in A]);show('11通り',base)
for x in base: show('外す '+x,[y for y in base if y!=x])
for x in N:
    if x not in base and ix[x] in A: show('足す '+x,base+[x])
# 仕様の今の候補
show('仕様の今(差は符号つき)',['定数','整数','整数そのまま','差(仕様の符号つき)','範囲で公平','一覧+公平','一覧+減らす','一覧+Frequent','一覧+Runs'])
# 2位を書く条件
print('2 位まで丸ごと書く条件')
C=[ix[x] for x in base]
for g,rs in list(groups.items())+[('罠17',D['罠17']),('種2組',D['種501']+D['種777'])]:
    b=sum(m(r['s'],C) for r in rs);o=[]
    for t in (0,.01,.02,.05,.1,.2,9):
        tot=0;k=0
        for r in rs:
            q=sorted((r['e'][i],i) for i in C if r['e'][i]>0 and r['s'][i]>0)
            c=q[0][1]
            if len(q)>1 and q[1][0]<=q[0][0]*(1+t) : 
                k+=1;c=min((q[0][1],q[1][1]),key=lambda i:r['s'][i])
            tot+=r['s'][c]
        o.append(f'{t*100:.0f}%:{(tot/b-1)*100:.3f}%/{k}列')
    print(g,len(rs),' '.join(o))
# 公約数
print('そのままの整数だけ->最小値と公約数の整数, 実')
for g,rs in groups.items(): print(g,sum(r['s'][ix['整数そのまま']] for r in rs),sum(r['s'][ix['整数']] for r in rs))
