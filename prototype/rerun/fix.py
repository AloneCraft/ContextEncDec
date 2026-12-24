import glob
for p in glob.glob('*/lib/Coder.cs'):
    s=open(p,encoding='utf-8').read()
    a=s.find('        if (n <= 65536) { if (n > 1) Step(value, n); return value; }')
    print(p,a>0)
    b=s.index('        return value;\n    }',a); s=s[:a]+'        if (n > 1) Step(value, n);\n'+s[b:]
    a=s.index('        if (n <= 65536) return n > 1 ? Step(n) : 0;'); b=s.index('    }',a); s=s[:a]+'        return n > 1 ? Step(n) : 0;\n'+s[b:]
    open(p,'w',encoding='utf-8').write(s)
