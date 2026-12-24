using System.Reflection.Metadata; using System.Reflection.Metadata.Ecma335; using System.Reflection.PortableExecutable; using ContextEncDec;
public static class Mine
{
    public static (string, List<Column>) Get(string what)
    {
        if (what.StartsWith("seed")) { int s = int.Parse(what[4..]); var l = new List<Column>(); Data.Made(l, s); return ("seed" + s, l); }
        return what switch { "real" => ("real", Real()), "trap" => ("trap", Trap()), "enc" => Enc(), _ => throw new Exception(what) };
    }
    // 代表の列を、選んだ書き方で書いたバイト列と、元の値をファイルに出す(別の実装で読むため)
    static (string, List<Column>) Enc()
    {
        Directory.CreateDirectory("enc"); var l = Data.Load().Concat(Data.Big()).Concat(Real()).ToList(); int id = 0; using var o = new StreamWriter("enc/index.tsv");
        foreach (var (n, ws) in new (string, int[])[] { ("File.大きさ", [12, 23]), ("File.大きさ 順不同", [12, 13]), ("Param.Name位置", [14, 23]), ("Method.Attributes", [13, 14, 15]), ("全DLL Method.Attributes", [15]), ("CustomAttribute.Parent(FK)", [14, 17]), ("全DLL CustomAttribute.Parent(FK)", [17]), ("60秒ごと ときどき抜ける", [5, 17]), ("間隔が3通りの時刻", [17]), ("並べ替え 5万", [9, 12]), ("固有 6万の範囲 順不同", [9, 12]), ("固有 10億の範囲 順不同", [9, 12]), ("まばらな符号 300種 公平", [10, 12]), ("Unicode.大文字への差", [0, 3, 7]), ("Unicode.分類(enum)", [15]), ("Win.Param.Name", [23]), ("Sys.大きさ", [12, 23]), ("全DLL Param.Name", [14, 23]) })
        {
            var c = l.First(x => x.Name == n); var f = Facts.Scan(c.V, c.Unique); var x = new ulong[c.V.Length]; for (int j = 0; j < x.Length; j++) x[j] = f.Norm(c.V[j]); var e = Est.Extras(f, x, Est.Chunks(x.Length));
            using (var w = new BinaryWriter(File.Create($"enc/{id}.i64"))) foreach (long v in c.V) w.Write(v);
            foreach (int k in ws) { var b = Make.Encode(k, c.V, f, e, true).Bytes; File.WriteAllBytes($"enc/{id}_{k}.bin", b); o.WriteLine($"{id}\t{n}\t{c.V.Length}\t{k}\t{Make.Names[k]}\t{b.Length}"); }
            id++;
        }
        return ("none", []);
    }
    static List<Column> Real()
    {
        var d = new SortedDictionary<string, List<long>>(StringComparer.Ordinal); void A(string n, long v) { if (!d.TryGetValue(n, out var l)) d[n] = l = []; l.Add(v); } int no = 0;
        foreach (string root in new[] { "Microsoft.WindowsDesktop.App", "Microsoft.AspNetCore.App" })
        {
            string rd = Path.Combine(@"C:\Program Files\dotnet\shared", root); if (!Directory.Exists(rd)) { Console.WriteLine("なし " + root); continue; }
            foreach (string file in Directory.GetFiles(Directory.GetDirectories(rd).Order(StringComparer.Ordinal).Last(), "*.dll").Order(StringComparer.Ordinal))
            {
                using var pe = new PEReader(File.OpenRead(file)); if (!pe.HasMetadata) continue; var m = pe.GetMetadataReader(); no++; string t = root.Split('.')[1][..3] + ".";
                foreach (var h in m.MethodDefinitions) { var x = m.GetMethodDefinition(h); A(t + "Method.Attributes", (long)x.Attributes); A(t + "Method.RVA", x.RelativeVirtualAddress); A(t + "Method.Name", MetadataTokens.GetHeapOffset(x.Name)); A(t + "Method.Signature", MetadataTokens.GetHeapOffset(x.Signature)); A(t + "Method.型(FK)", MetadataTokens.GetRowNumber(x.GetDeclaringType())); A(t + "Method.引数の数", x.GetParameters().Count); }
                foreach (var h in m.TypeDefinitions) { var x = m.GetTypeDefinition(h); A(t + "Type.Attributes", (long)x.Attributes); A(t + "Type.BaseType(FK)", x.BaseType.IsNil ? 0 : MetadataTokens.GetToken(x.BaseType)); A(t + "Type.Name", MetadataTokens.GetHeapOffset(x.Name)); A(t + "Type.メソッドの数", x.GetMethods().Count); }
                foreach (var h in m.CustomAttributes) { var x = m.GetCustomAttribute(h); A(t + "CustomAttribute.Parent(FK)", MetadataTokens.GetToken(x.Parent)); A(t + "CustomAttribute.Constructor(FK)", MetadataTokens.GetToken(x.Constructor)); A(t + "CustomAttribute.Value", MetadataTokens.GetHeapOffset(x.Value)); }
                foreach (var h in m.MemberReferences) { var x = m.GetMemberReference(h); A(t + "MemberRef.Parent(FK)", MetadataTokens.GetToken(x.Parent)); A(t + "MemberRef.Name", MetadataTokens.GetHeapOffset(x.Name)); A(t + "MemberRef.Signature", MetadataTokens.GetHeapOffset(x.Signature)); }
                foreach (var h in m.FieldDefinitions) { var x = m.GetFieldDefinition(h); A(t + "Field.Attributes", (long)x.Attributes); A(t + "Field.Signature", MetadataTokens.GetHeapOffset(x.Signature)); }
                for (int i = 1; i <= m.GetTableRowCount(TableIndex.Param); i++) { var x = m.GetParameter(MetadataTokens.ParameterHandle(i)); A(t + "Param.Sequence", x.SequenceNumber); A(t + "Param.Name", MetadataTokens.GetHeapOffset(x.Name)); }
            }
        }
        var opt = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var (tag, root) in new[] { ("Sys.", @"C:\Windows\System32"), ("Prog.", @"C:\Program Files (x86)") })
        {
            var fs = new List<(string D, string N, long L, DateTime M, DateTime C)>(); foreach (var f in new DirectoryInfo(root).EnumerateFiles("*", opt).Take(60000)) try { fs.Add((f.DirectoryName!, f.Name, f.Length, f.LastWriteTimeUtc, f.CreationTimeUtc)); } catch (IOException) { }
            fs = [.. fs.OrderBy(f => f.D, StringComparer.Ordinal).ThenBy(f => f.N, StringComparer.Ordinal)]; var dirs = fs.Select(f => f.D).Distinct().Order(StringComparer.Ordinal).Select((x, i) => (x, i)).ToDictionary(p => p.x, p => p.i); var ext = fs.Select(f => Path.GetExtension(f.N).ToLowerInvariant()).Distinct().Order(StringComparer.Ordinal).Select((x, i) => (x, i)).ToDictionary(p => p.x, p => p.i);
            foreach (var f in fs) { A(tag + "大きさ", f.L); A(tag + "更新日時", f.M.Ticks); A(tag + "更新日", f.M.Date.Ticks); A(tag + "作成日時", f.C.Ticks); A(tag + "フォルダー", dirs[f.D]); A(tag + "拡張子", ext[Path.GetExtension(f.N).ToLowerInvariant()]); A(tag + "名前の長さ", f.N.Length); }
        }
        var l = d.Where(p => p.Value.Count >= 1000).Select(p => new Column(p.Key, true, [.. p.Value])).ToList();
        foreach (string n in d.Keys.Where(k => k.EndsWith("Method.Signature") || k.EndsWith("拡張子") || k.EndsWith("大きさ")).ToArray()) { var v = d[n].ToArray(); new Random(77).Shuffle(v); l.Add(new(n + " 順不同", true, v)); }
        return l;
    }
    // 選び方が外れそうなデータ
    static List<Column> Trap()
    {
        var l = new List<Column>(); var g = new Random(123); void Add(string n, int c, Func<int, long> f, bool u = false) => l.Add(new(n, false, [.. Enumerable.Range(0, c).Select(f)], u)); const int N = 200000;
        foreach (int per in new[] { 2000, 5000, 20000, 50000 }) { var p = Enumerable.Range(0, per).Select(_ => (long)g.Next(1000)).ToArray(); Add($"長い周期 {per} の繰返し", N, i => p[i % per]); }
        { var p = Enumerable.Range(0, 20000).Select(_ => (long)g.Next(1000)).ToArray(); Add("長い周期 20000 2%が乱れる", N, i => g.Next(50) == 0 ? g.Next(1000) : p[i % 20000]); }
        Add("0,1,1 の繰返し", N, i => i % 3 == 0 ? 0 : 1); Add("0,1,1 の繰返し 2%が乱れる", N, i => g.Next(50) == 0 ? g.Next(2) : i % 3 == 0 ? 0 : 1);
        long a = 0, b = 1; Add("2 つ前との排他的論理和 5%が乱れる", N, _ => { long x = a ^ b; if (g.Next(20) == 0) x ^= 1; a = b; b = x; return x; });
        // 15 等分の区切りの先頭 2% だけが違う(試し書きの場所が、区切りの先頭にそろう)
        int seg = N / 15; long w = 0; Add("15等分 先頭2%だけ乱数 残りは増える", N, i => { int o = i % seg; if (o < seg / 50 || o > seg - 1200) return g.Next(1000000); return w = (w + g.Next(1, 4)) % 1000000; });
        w = 0; Add("15等分 先頭だけ増える 残りは乱数", N, i => { int o = i % seg; if (o < 1300 || o > seg - 1200) return w = (w + 3) % 5000; return g.Next(5000); });
        // 続いた 5% だけに中身がある列
        w = 0; Add("4%の続いた区間だけ増える番号 残りは0", N, i => i >= 69000 && i < 77000 ? w += g.Next(1, 100000) : 0); Add("4%の続いた区間だけ乱数 残りは0", N, i => i >= 69000 && i < 77000 ? g.Next(1, 1000000000) : 0);
        long y = 500000; Add("4%の続いた区間だけゆれる 残りは0", N, i => { if (i < 69000 || i >= 77000) return 0; y += g.Next(-50, 51); return y; });
        // 親ごとに同じ並び(倉庫×商品の数量に近い): 親 40 件が同じ 5000 商品を持ち、値の並びが似る
        var baseq = Enumerable.Range(0, 5000).Select(_ => (long)g.Next(10, 500)).ToArray(); Add("40親が同じ5000件の値を持つ 1割が違う", N, i => g.Next(10) == 0 ? g.Next(10, 500) : baseq[i % 5000]);
        Add("公平 65,537 種の範囲", N, _ => g.Next(65537)); Add("負の値が多い差 -5〜5", N, _ => g.Next(100) < 90 ? 0 : g.Next(-5, 6)); Add("偏る 3 割が最大値", N, _ => g.Next(10) < 3 ? 999999 : g.Next(1000000));
        return l;
    }
    public static void Dump(List<Column> l) { Directory.CreateDirectory("dump"); foreach (var c in l) { using var w = new BinaryWriter(File.Create($"dump/{Run.Tag}_{string.Concat(c.Name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch))}.i64")); foreach (long v in c.V) w.Write(v); } }
}
