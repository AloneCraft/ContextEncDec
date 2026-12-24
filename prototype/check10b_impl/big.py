import json,sys
src=open('ced.py',encoding='utf8').read(); g={}
if sys.argv[1]=='1': assert 'len(s.past)>=1048576' in src; src=src.replace('len(s.past)>=1048576','False')
exec(src,g); L=[bytes.fromhex(x) for x in json.loads(open('../check10_impl/big.jsonl').read())['v']]
c=g['Enc'](); g['str_list'](c,L,True); b=c.finish(); ref=open('big.txt').read().split()[1]
print('空にしない' if sys.argv[1]=='1' else '仕様どおり',len(b),'試作',len(ref)//2,'一致',b.hex().upper()==ref)
