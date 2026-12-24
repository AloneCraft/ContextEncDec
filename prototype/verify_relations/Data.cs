using System.Reflection; using System.Reflection.Metadata; using System.Reflection.Metadata.Ecma335; using System.Reflection.PortableExecutable; using System.Text;
namespace ContextEncDec;

/// 値は 0 以上の整数。-1 は NULL。文字列とバイト列は、並べた一覧の番号に直す
public sealed class Col
{
    public string Name = ""; public int[] V = []; public Table? Fk;            // Fk があれば番号の範囲は親の行数
    public int K;                                                              // 0 なら、一覧を使わないただの数
    public byte[][]? Words; public int[]? Numbers;                              // 値の一覧
    public int Mask = -1;                                                      // この列の「有無」を持つ列
    public int MaskOf = -1;
    public int Domain => Fk is not null ? Fk.Rows : K;
}
public sealed class Table
{
    public string Name = ""; public int Rows; public List<Col> Cols = [];
    public int Group = -1;                                                     // 小さい順に並んだ、親を指す列
    public Col this[string n] => Cols.First(c => c.Name == n);
    public int At(string n) => Cols.FindIndex(c => c.Name == n);
}
public sealed class Db
{
    public string Name = ""; public List<Table> Tables = [];
    public Table this[string n] => Tables.First(t => t.Name == n);
    /// 復号の入れ物。形と件数だけを写し、値と一覧は空にする
    public Db Empty()
    {
        var d = new Db { Name = Name }; var map = new Dictionary<Table, Table>();
        foreach (var t in Tables) { var u = new Table { Name = t.Name, Rows = t.Rows, Group = t.Group }; map[t] = u; d.Tables.Add(u); }
        foreach (var t in Tables) foreach (var c in t.Cols)
            map[t].Cols.Add(new Col { Name = c.Name, Fk = c.Fk is null ? null : map[c.Fk], K = c.K, Mask = c.Mask, MaskOf = c.MaskOf, V = new int[t.Rows], Words = c.Words is null ? null : new byte[c.Words.Length][], Numbers = c.Numbers is null ? null : new int[c.Numbers.Length] });
        return d;
    }
}

public sealed class Builder
{
    readonly Db _db; public Builder(string name) => _db = new Db { Name = name };
    public sealed class T(Table table)
    {
        public Table Table = table; readonly List<(string n, List<int> v, Table? fk, List<byte[]?>? w)> _c = [];
        public List<int> Num(string n, Table? fk = null) { var l = new List<int>(); _c.Add((n, l, fk, null)); return l; }
        public List<byte[]?> Text(string n) { var l = new List<byte[]?>(); _c.Add((n, [], null, l)); return l; }
        public void Finish()
        {
            foreach (var (n, v, fk, w) in _c)
            {
                var col = new Col { Name = n, Fk = fk };
                if (w is not null)
                {
                    var words = w.Where(x => x is not null).Select(x => x!).Distinct(Bytes.Same).ToArray(); Array.Sort(words, Bytes.Order);
                    var at = new Dictionary<byte[], int>(Bytes.Same); for (int i = 0; i < words.Length; i++) at[words[i]] = i;
                    col.V = [.. w.Select(x => x is null ? -1 : at[x])]; col.K = words.Length; col.Words = words;
                }
                else col.V = [.. v];
                Table.Rows = col.V.Length;
                int me = Table.Cols.Count;
                if (col.V.Contains(-1)) { Table.Cols.Add(new Col { Name = n + "?", K = 2, V = [.. col.V.Select(x => x < 0 ? 0 : 1)], MaskOf = me + 1 }); col.Mask = me; }
                Table.Cols.Add(col);
            }
            foreach (var c in Table.Cols) if (c.V.Length != Table.Rows) throw new Exception(Table.Name + "." + c.Name + " の行数が違う");
        }
    }
    readonly List<T> _t = []; public T Add(string n) { var t = new T(new Table { Name = n }); _t.Add(t); return t; }
    public Db Done()
    {
        foreach (var t in _t) { t.Finish(); if (t.Table.Rows > 0) _db.Tables.Add(t.Table); }
        foreach (var t in _db.Tables) for (int i = 0; i < t.Cols.Count && t.Group < 0; i++)
        {
            var c = t.Cols[i]; if (c.Fk is null || c.Fk == t || c.Mask >= 0) continue; bool ok = true;
            for (int r = 1; r < t.Rows && ok; r++) ok = c.V[r] >= c.V[r - 1];
            if (ok) t.Group = i;
        }
        return _db;
    }
}
public static class Bytes
{
    sealed class Eq : IEqualityComparer<byte[]> { public bool Equals(byte[]? a, byte[]? b) => a.AsSpan().SequenceEqual(b); public int GetHashCode(byte[] a) { var h = new HashCode(); h.AddBytes(a); return h.ToHashCode(); } }
    public static readonly IEqualityComparer<byte[]> Same = new Eq(); public static readonly Comparison<byte[]> Order = (a, b) => a.AsSpan().SequenceCompareTo(b);
}

public static class Load
{
    /// .NET の DLL のメタデータ表。1 つのフォルダーの全 DLL を 1 つの DB とみなす
    public static Db Metadata(string dir, string name)
    {
        var b = new Builder(name);
        var asm = b.Add("Assembly"); var asmName = asm.Text("Name"); var asmVer = asm.Text("Version"); var asmFlags = asm.Num("Flags"); var asmKey = asm.Text("Key"); var asmMvid = asm.Text("Mvid");
        var ar = b.Add("AssemblyRef"); var arA = ar.Num("Asm", asm.Table); var arN = ar.Text("Name"); var arV = ar.Text("Version"); var arK = ar.Text("Token");
        var tr = b.Add("TypeRef"); var trA = tr.Num("Asm", asm.Table); var trS = tr.Num("ScopeAsm", ar.Table); var trT = tr.Num("ScopeType", tr.Table); var trNs = tr.Text("Namespace"); var trN = tr.Text("Name");
        var ts = b.Add("TypeSpec"); var tsA = ts.Num("Asm", asm.Table); var tsS = ts.Text("Sig");
        var ss = b.Add("StandaloneSig"); var ssA = ss.Num("Asm", asm.Table); var ssS = ss.Text("Sig");
        var td = b.Add("TypeDef"); var tdA = td.Num("Asm", asm.Table); var tdF = td.Num("Attr"); var tdNs = td.Text("Namespace"); var tdN = td.Text("Name"); var tdBD = td.Num("BaseDef", td.Table); var tdBR = td.Num("BaseRef", tr.Table); var tdBS = td.Num("BaseSpec", ts.Table); var tdO = td.Num("Outer", td.Table); var tdP = td.Num("Pack"); var tdSz = td.Num("Size");
        var ii = b.Add("InterfaceImpl"); var iiT = ii.Num("Type", td.Table); var iiD = ii.Num("Def", td.Table); var iiR = ii.Num("Ref", tr.Table); var iiS = ii.Num("Spec", ts.Table);
        var fd = b.Add("Field"); var fdT = fd.Num("Type", td.Table); var fdF = fd.Num("Attr"); var fdN = fd.Text("Name"); var fdS = fd.Text("Sig"); var fdO = fd.Num("Offset");
        var md = b.Add("Method"); var mdT = md.Num("Type", td.Table); var mdF = md.Num("Attr"); var mdI = md.Num("Impl"); var mdN = md.Text("Name"); var mdS = md.Text("Sig"); var mdZ = md.Num("CodeSize"); var mdM = md.Num("MaxStack"); var mdL = md.Num("Locals", ss.Table);
        var pa = b.Add("Param"); var paM = pa.Num("Method", md.Table); var paQ = pa.Num("Seq"); var paF = pa.Num("Attr"); var paN = pa.Text("Name");
        var mr = b.Add("MemberRef"); var mrA = mr.Num("Asm", asm.Table); var mrR = mr.Num("ParentRef", tr.Table); var mrP = mr.Num("ParentSpec", ts.Table); var mrD = mr.Num("ParentDef", td.Table); var mrN = mr.Text("Name"); var mrS = mr.Text("Sig");
        var ms = b.Add("MethodSpec"); var msA = ms.Num("Asm", asm.Table); var msD = ms.Num("Def", md.Table); var msR = ms.Num("Ref", mr.Table); var msI = ms.Text("Inst");
        var pr = b.Add("Property"); var prT = pr.Num("Type", td.Table); var prF = pr.Num("Attr"); var prN = pr.Text("Name"); var prS = pr.Text("Sig");
        var ev = b.Add("Event"); var evT = ev.Num("Type", td.Table); var evN = ev.Text("Name"); var evD = ev.Num("TypeDef", td.Table); var evR = ev.Num("TypeRef", tr.Table); var evS = ev.Num("TypeSpec", ts.Table);
        var pm = b.Add("PropertyMethod"); var pmP = pm.Num("Property", pr.Table); var pmK = pm.Num("Kind"); var pmM = pm.Num("Method", md.Table);
        var mi = b.Add("MethodImpl"); var miT = mi.Num("Type", td.Table); var miB = mi.Num("Body", md.Table); var miD = mi.Num("DeclDef", md.Table); var miR = mi.Num("DeclRef", mr.Table);
        var gp = b.Add("GenericParam"); var gpT = gp.Num("OwnerType", td.Table); var gpM = gp.Num("OwnerMethod", md.Table); var gpI = gp.Num("Index"); var gpF = gp.Num("Attr"); var gpN = gp.Text("Name");
        var co = b.Add("Constant"); var coF = co.Num("Field", fd.Table); var coP = co.Num("Param", pa.Table); var coY = co.Num("Code"); var coV = co.Text("Value");
        var ca = b.Add("CustomAttribute"); var caA = ca.Num("Asm", asm.Table); var caK = ca.Num("ParentKind"); var caP = ca.Num("ParentRow"); var caD = ca.Num("CtorDef", md.Table); var caR = ca.Num("CtorRef", mr.Table); var caV = ca.Text("Value");
        int a = 0; static byte[] U(string s) => Encoding.UTF8.GetBytes(s); static byte[] Ver(Version v) => U(v.ToString());
        foreach (string file in Directory.GetFiles(dir, "*.dll", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            using var pe = new PEReader(new MemoryStream(File.ReadAllBytes(file))); MetadataReader m;
            try { if (!pe.HasMetadata) continue; m = pe.GetMetadataReader(); if (!m.IsAssembly) continue; } catch (BadImageFormatException) { continue; }
            int Row(EntityHandle h) => h.IsNil ? 0 : MetadataTokens.GetRowNumber(h);
            int tr0 = trA.Count - 1, ts0 = tsA.Count - 1, ss0 = ssA.Count - 1, td0 = tdA.Count - 1, fd0 = fdT.Count - 1, md0 = mdT.Count - 1, pa0 = paM.Count - 1, mr0 = mrA.Count - 1, pr0 = prT.Count - 1, ar0 = arA.Count - 1;
            int Is(EntityHandle h, HandleKind k, int from) => !h.IsNil && h.Kind == k ? from + Row(h) : -1;
            byte[] B(BlobHandle h) => m.GetBlobBytes(h); byte[] S(StringHandle h) => U(m.GetString(h));
            var ad = m.GetAssemblyDefinition(); asmName.Add(S(ad.Name)); asmVer.Add(Ver(ad.Version)); asmFlags.Add((int)ad.Flags); asmKey.Add(B(ad.PublicKey)); asmMvid.Add(m.GetGuid(m.GetModuleDefinition().Mvid).ToByteArray());
            foreach (var h in m.AssemblyReferences) { var x = m.GetAssemblyReference(h); arA.Add(a); arN.Add(S(x.Name)); arV.Add(Ver(x.Version)); arK.Add(B(x.PublicKeyOrToken)); }
            foreach (var h in m.TypeReferences) { var x = m.GetTypeReference(h); trA.Add(a); trS.Add(Is(x.ResolutionScope, HandleKind.AssemblyReference, ar0)); trT.Add(Is(x.ResolutionScope, HandleKind.TypeReference, tr0)); trNs.Add(S(x.Namespace)); trN.Add(S(x.Name)); }
            for (int i = 1; i <= m.GetTableRowCount(TableIndex.TypeSpec); i++) { tsA.Add(a); tsS.Add(B(m.GetTypeSpecification(MetadataTokens.TypeSpecificationHandle(i)).Signature)); }
            for (int i = 1; i <= m.GetTableRowCount(TableIndex.StandAloneSig); i++) { ssA.Add(a); ssS.Add(B(m.GetStandaloneSignature(MetadataTokens.StandaloneSignatureHandle(i)).Signature)); }
            foreach (var h in m.TypeDefinitions)
            {
                var x = m.GetTypeDefinition(h); int me = td0 + Row(h); tdA.Add(a); tdF.Add((int)x.Attributes); tdNs.Add(S(x.Namespace)); tdN.Add(S(x.Name)); var e = x.BaseType;
                tdBD.Add(Is(e, HandleKind.TypeDefinition, td0)); tdBR.Add(Is(e, HandleKind.TypeReference, tr0)); tdBS.Add(Is(e, HandleKind.TypeSpecification, ts0)); tdO.Add(Is(x.GetDeclaringType(), HandleKind.TypeDefinition, td0));
                var l = x.GetLayout(); tdP.Add(l.IsDefault ? -1 : l.PackingSize); tdSz.Add(l.IsDefault ? -1 : l.Size);
                foreach (var g in x.GetInterfaceImplementations()) { var k = m.GetInterfaceImplementation(g).Interface; iiT.Add(me); iiD.Add(Is(k, HandleKind.TypeDefinition, td0)); iiR.Add(Is(k, HandleKind.TypeReference, tr0)); iiS.Add(Is(k, HandleKind.TypeSpecification, ts0)); }
                foreach (var g in x.GetFields()) { var f = m.GetFieldDefinition(g); fdT.Add(me); fdF.Add((int)f.Attributes); fdN.Add(S(f.Name)); fdS.Add(B(f.Signature)); fdO.Add(f.GetOffset()); }
                foreach (var g in x.GetProperties()) { var f = m.GetPropertyDefinition(g); int p = prT.Count; prT.Add(me); prF.Add((int)f.Attributes); prN.Add(S(f.Name)); prS.Add(B(f.Signature)); var q = f.GetAccessors(); if (!q.Getter.IsNil) { pmP.Add(p); pmK.Add(0); pmM.Add(md0 + Row(q.Getter)); } if (!q.Setter.IsNil) { pmP.Add(p); pmK.Add(1); pmM.Add(md0 + Row(q.Setter)); } }
                foreach (var g in x.GetEvents()) { var f = m.GetEventDefinition(g); evT.Add(me); evN.Add(S(f.Name)); evD.Add(Is(f.Type, HandleKind.TypeDefinition, td0)); evR.Add(Is(f.Type, HandleKind.TypeReference, tr0)); evS.Add(Is(f.Type, HandleKind.TypeSpecification, ts0)); }
                foreach (var g in x.GetMethodImplementations()) { var f = m.GetMethodImplementation(g); if (f.MethodBody.Kind != HandleKind.MethodDefinition) continue; miT.Add(me); miB.Add(md0 + Row(f.MethodBody)); miD.Add(Is(f.MethodDeclaration, HandleKind.MethodDefinition, md0)); miR.Add(Is(f.MethodDeclaration, HandleKind.MemberReference, mr0)); }
                foreach (var g in x.GetGenericParameters()) { var f = m.GetGenericParameter(g); gpT.Add(me); gpM.Add(-1); gpI.Add(f.Index); gpF.Add((int)f.Attributes); gpN.Add(S(f.Name)); }
                foreach (var g in x.GetMethods())
                {
                    var f = m.GetMethodDefinition(g); int mm = md0 + Row(g); if (mm != mdT.Count) throw new Exception("メソッドの並びが違う"); mdT.Add(me); mdF.Add((int)f.Attributes); mdI.Add((int)f.ImplAttributes); mdN.Add(S(f.Name)); mdS.Add(B(f.Signature));
                    if (f.RelativeVirtualAddress == 0 || (f.ImplAttributes & MethodImplAttributes.CodeTypeMask) != 0) { mdZ.Add(-1); mdM.Add(-1); mdL.Add(-1); }
                    else { var y = pe.GetMethodBody(f.RelativeVirtualAddress); mdZ.Add(y.GetILReader().Length); mdM.Add(y.MaxStack); mdL.Add(y.LocalSignature.IsNil ? -1 : ss0 + Row(y.LocalSignature)); }
                    foreach (var p in f.GetParameters()) { var q = m.GetParameter(p); paM.Add(mm); paQ.Add(q.SequenceNumber); paF.Add((int)q.Attributes); paN.Add(S(q.Name)); }
                    foreach (var p in f.GetGenericParameters()) { var q = m.GetGenericParameter(p); gpT.Add(-1); gpM.Add(mm); gpI.Add(q.Index); gpF.Add((int)q.Attributes); gpN.Add(S(q.Name)); }
                }
            }
            foreach (var h in m.MemberReferences) { var x = m.GetMemberReference(h); mrA.Add(a); mrR.Add(Is(x.Parent, HandleKind.TypeReference, tr0)); mrP.Add(Is(x.Parent, HandleKind.TypeSpecification, ts0)); mrD.Add(Is(x.Parent, HandleKind.TypeDefinition, td0)); mrN.Add(S(x.Name)); mrS.Add(B(x.Signature)); }
            for (int i = 1; i <= m.GetTableRowCount(TableIndex.MethodSpec); i++) { var x = m.GetMethodSpecification(MetadataTokens.MethodSpecificationHandle(i)); msA.Add(a); msD.Add(Is(x.Method, HandleKind.MethodDefinition, md0)); msR.Add(Is(x.Method, HandleKind.MemberReference, mr0)); msI.Add(B(x.Signature)); }
            for (int i = 1; i <= m.GetTableRowCount(TableIndex.Constant); i++) { var x = m.GetConstant(MetadataTokens.ConstantHandle(i)); if (x.Parent.Kind == HandleKind.PropertyDefinition) continue; coF.Add(Is(x.Parent, HandleKind.FieldDefinition, fd0)); coP.Add(Is(x.Parent, HandleKind.Parameter, pa0)); coY.Add((int)x.TypeCode); coV.Add(B(x.Value)); }
            foreach (var h in m.CustomAttributes) { var x = m.GetCustomAttribute(h); caA.Add(a); caK.Add((int)x.Parent.Kind); caP.Add(Row(x.Parent)); caD.Add(Is(x.Constructor, HandleKind.MethodDefinition, md0)); caR.Add(Is(x.Constructor, HandleKind.MemberReference, mr0)); caV.Add(B(x.Value)); }
            a++;
        }
        return b.Done();
    }

    /// ファイルの一覧。フォルダーの表とファイルの表に分ける
    public static Db Files(string root, string name)
    {
        var b = new Builder(name); var o = b.Add("Folder"); var oP = o.Num("Parent", o.Table); var oN = o.Text("Name");
        var f = b.Add("File"); var fF = f.Num("Folder", o.Table); var fN = f.Text("Stem"); var fE = f.Text("Ext"); var fZ = f.Num("Size"); var fT = f.Num("Modified"); var fC = f.Num("Created");
        var opt = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 }; static int Sec(DateTime t) => (int)Math.Clamp((t - new DateTime(1980, 1, 1)).TotalSeconds, 0, int.MaxValue);
        void Walk(DirectoryInfo d, int parent)
        {
            if (fF.Count > 150000) return;
            int me = oP.Count; oP.Add(parent); oN.Add(Encoding.UTF8.GetBytes(parent < 0 ? "root" : d.Name));
            foreach (var x in d.EnumerateFiles("*", opt).OrderBy(x => x.Name, StringComparer.Ordinal)) { fF.Add(me); fN.Add(Encoding.UTF8.GetBytes(System.IO.Path.GetFileNameWithoutExtension(x.Name))); fE.Add(Encoding.UTF8.GetBytes(x.Extension)); fZ.Add((int)Math.Min(x.Length, int.MaxValue)); fT.Add(Sec(x.LastWriteTimeUtc)); fC.Add(Sec(x.CreationTimeUtc)); }
            foreach (var x in d.EnumerateDirectories("*", opt).OrderBy(x => x.Name, StringComparer.Ordinal)) if ((x.Attributes & FileAttributes.ReparsePoint) == 0) Walk(x, me);
        }
        Walk(new DirectoryInfo(root), -1); return b.Done();
    }

    /// 正規化を崩した表(検出できるはずの対照)。メソッドに、型と DLL の列を写す
    public static Db Wide(Db m)
    {
        var b = new Builder("わざと崩した表"); var w = b.Add("MethodWide"); var t = m["TypeDef"]; var s = m["Assembly"]; var x = m["Method"];
        var an = w.Text("AsmName"); var av = w.Text("AsmVersion"); var tn = w.Text("TypeNs"); var tt = w.Text("TypeName"); var tf = w.Num("TypeAttr"); var mn = w.Text("Name"); var mf = w.Num("Attr"); var ms = w.Text("Sig");
        for (int r = 0; r < x.Rows; r++)
        {
            int ty = x["Type"].V[r], a = t["Asm"].V[ty]; an.Add(s["Name"].Words![s["Name"].V[a]]); av.Add(s["Version"].Words![s["Version"].V[a]]); tn.Add(t["Namespace"].Words![t["Namespace"].V[ty]]); tt.Add(t["Name"].Words![t["Name"].V[ty]]);
            tf.Add(Raw(t["Attr"], ty)); mn.Add(x["Name"].Words![x["Name"].V[r]]); mf.Add(Raw(x["Attr"], r)); ms.Add(x["Sig"].Words![x["Sig"].V[r]]);
        }
        return b.Done(); static int Raw(Col c, int r) => c.Numbers is null ? c.V[r] : c.Numbers[c.V[r]];
    }
}
