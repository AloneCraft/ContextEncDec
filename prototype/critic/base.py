import csv
B='D:/CodexTemp/ContextEncDec/'
R=list(csv.reader(open(B+'choose_ints/big_16x1024.tsv',encoding='utf-8-sig'),delimiter='\t'));h=R[0];W=(len(h)-11)//3;N=h[11:11+W]
for r in R[1:]:
    s={n:int(x or 0) for n,x in zip(N,r[11:11+W])};b=min((v,n) for n,v in s.items() if v>0 and '塊ごと' not in n)
    o=min((v,n) for n,v in s.items() if v>0 and n in('定数','整数','差(仕様の符号つき)','範囲で公平','一覧+公平','一覧+固定の表','一覧+Frequent','一覧+Runs'))
    print(r[0],r[2],r[3],'関係の担当にもある単独の最小',o,'全体の最小',b,f'{(o[0]/b[0]-1)*100:.1f}%')
