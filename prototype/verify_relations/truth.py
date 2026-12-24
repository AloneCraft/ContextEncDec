# 元のデータを Python だけで読み直し、復号した値と比べる
import os,pickle,struct,sys,math,collections
W='D:/CodexTemp/ContextEncDec/verify_relations/'
# --- ファイル一覧 ---
T=pickle.load(open(W+'ex_files.dec.pickle','rb')); fo,fi=T; C={c['name']:c for c in fi['cols']}; G={c['name']:c for c in fo['cols']}
def num(c): return c['v'] if c['numbers'] is None else [c['numbers'][x] for x in c['v']]
def txt(c): return [c['words'][x] for x in c['v']]
path=[]; 
for r in range(fo['rows']): p=G['Parent']['v'][r]; path.append(r'C:\Program Files\dotnet' if p<0 else path[p]+'\\'+txt(G['Name'])[r] if r<0 else None) if False else path.append(None)
names=txt(G['Name'])
for r in range(fo['rows']): p=G['Parent']['v'][r]; path[r]=r'C:\Program Files\dotnet' if p<0 else path[p]+'\\'+names[r].decode()
st=txt(C['Stem']); ex=txt(C['Ext']); sz=num(C['Size']); mo=num(C['Modified']); cr=num(C['Created']); fd=C['Folder']['v']
EP=11644473600; base=315532800
ok=miss=0
for r in range(fi['rows']):
    s=os.stat(path[fd[r]]+'\\'+(st[r]+ex[r]).decode()); 
    good=s.st_size==sz[r] and (s.st_mtime_ns//10**9)-base==mo[r] and (s.st_birthtime_ns//10**9)-base==cr[r]; ok+=good; miss+=not good
total=sum(len(f) for _,_,f in os.walk(r'C:\Program Files\dotnet'))
print('ファイル一覧: os.stat と一致',ok,'不一致',miss,'、os.walk のファイル数',total)
d=collections.Counter(c-m for c,m in zip(cr,mo)); print('作成日時-更新日時の差:',len(d),'種、多い順',d.most_common(6))
# --- メタデータ表の行数 ---
def rows(p):
    b=open(p,'rb').read(); 
    if b[:2]!=b'MZ': return None
    pe=struct.unpack_from('<I',b,0x3c)[0]; n=struct.unpack_from('<H',b,pe+6)[0]; os_=struct.unpack_from('<H',b,pe+20)[0]; opt=pe+24; m=struct.unpack_from('<H',b,opt)[0]; dd=opt+(112 if m==0x20b else 96)
    rva=struct.unpack_from('<I',b,dd+14*8)[0]
    if rva==0: return None
    sec=[struct.unpack_from('<IIII',b,opt+os_+40*i+8) for i in range(n)]
    def off(r):
        for vs,va,rs,ra in sec:
            if va<=r<va+max(vs,rs): return r-va+ra
    c=off(rva); md=off(struct.unpack_from('<I',b,c+8)[0]); L=struct.unpack_from('<I',b,md+12)[0]; q=md+16+L; k=struct.unpack_from('<H',b,q+2)[0]; q+=4
    for _ in range(k):
        o,s=struct.unpack_from('<II',b,q); e=b.index(b'\0',q+8); nm=b[q+8:e].decode(); q=q+8+((e-q-8)//4+1)*4
        if nm=='#~': t=md+o; v=struct.unpack_from('<Q',b,t+8)[0]; z=t+24; r={}
    for i in range(64):
        if v>>i&1: r[i]=struct.unpack_from('<I',b,z)[0]; z+=4
    return r
names={0x20:'Assembly',0x23:'AssemblyRef',1:'TypeRef',0x1b:'TypeSpec',0x11:'StandaloneSig',2:'TypeDef',9:'InterfaceImpl',4:'Field',6:'Method',8:'Param',0xa:'MemberRef',0x2b:'MethodSpec',0x17:'Property',0x14:'Event',0x19:'MethodImpl',0x2a:'GenericParam',0xb:'Constant',0xc:'CustomAttribute'}
tot=collections.Counter(); d=r'C:\Program Files\dotnet\shared\Microsoft.NETCore.App\10.0.16'
for root,_,fs in os.walk(d):
    for f in fs:
        if f.lower().endswith('.dll'):
            r=rows(os.path.join(root,f))
            if r and 0x20 in r:
                for k,n in names.items(): tot[n]+=r.get(k,0)
print('PE を直接読んだ行数:',dict(tot))
