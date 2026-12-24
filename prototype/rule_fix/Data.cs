using System.Globalization; using System.Reflection.Metadata; using System.Reflection.Metadata.Ecma335; using System.Reflection.PortableExecutable;
namespace ContextEncDec;
public sealed record Column(string Name, bool Real, long[] V, bool Unique = false);
public static partial class Data
{
    const string Fw = @"C:\Program Files\dotnet\shared\Microsoft.NETCore.App";
    public static List<Column> Load()
    {
        var l = new List<Column>(); Real(l); Made(l); foreach (var c in l) if (c.Unique && c.V.Distinct().Count() != c.V.Length) throw new Exception("重なりがある: " + c.Name); return l;
    }
    /// 確かめ用。見積りを直した後に、初めて使うデータ
    public static List<Column> Held()
    {
        var l = new List<Column>(); void Add(string n, IEnumerable<long> v) { var a = v.ToArray(); if (a.Length >= 1000) l.Add(new(n, true, a)); }
        string dir = Directory.GetDirectories(Fw, "10.*").First(); string sdk = Directory.GetDirectories(@"C:\Program Files\dotnet\sdk").SelectMany(d => Directory.GetFiles(d, "Microsoft.CodeAnalysis.dll", SearchOption.AllDirectories)).First();
        foreach (string file in new[] { Path.Combine(dir, "System.Private.Xml.dll"), Path.Combine(dir, "System.Linq.Expressions.dll"), sdk })
        {
            using var pe = new PEReader(File.OpenRead(file)); var m = pe.GetMetadataReader(); string a = Path.GetFileNameWithoutExtension(file).Split('.')[^1] + "."; long T(EntityHandle h) => MetadataTokens.GetToken(h); long S(StringHandle h) => MetadataTokens.GetHeapOffset(h); long B(BlobHandle h) => MetadataTokens.GetHeapOffset(h);
            var md = m.MethodDefinitions.Select(m.GetMethodDefinition).ToArray(); Add(a + "Method.Attributes", md.Select(x => (long)x.Attributes)); Add(a + "Method.RVA", md.Select(x => (long)x.RelativeVirtualAddress)); Add(a + "Method.Name", md.Select(x => S(x.Name))); Add(a + "Method.Signature", md.Select(x => B(x.Signature))); Add(a + "Method.型", md.Select(x => (long)MetadataTokens.GetRowNumber(x.GetDeclaringType())));
            var ps = Enumerable.Range(1, m.GetTableRowCount(TableIndex.Param)).Select(i => m.GetParameter(MetadataTokens.ParameterHandle(i))).ToArray(); Add(a + "Param.Sequence", ps.Select(x => (long)x.SequenceNumber)); Add(a + "Param.Name", ps.Select(x => S(x.Name)));
            var mr = m.MemberReferences.Select(m.GetMemberReference).ToArray(); Add(a + "MemberRef.Parent", mr.Select(x => T(x.Parent))); Add(a + "MemberRef.Name", mr.Select(x => S(x.Name)));
            var ca = m.CustomAttributes.Select(m.GetCustomAttribute).ToArray(); Add(a + "CustomAttribute.Parent", ca.Select(x => T(x.Parent))); Add(a + "CustomAttribute.Constructor", ca.Select(x => T(x.Constructor)));
            var fd = m.FieldDefinitions.Select(m.GetFieldDefinition).ToArray(); Add(a + "Field.Attributes", fd.Select(x => (long)x.Attributes)); Add(a + "Field.Signature", fd.Select(x => B(x.Signature)));
        }
        var files = new DirectoryInfo(@"C:\Program Files\Git").EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Concat(new DirectoryInfo(@"C:\Python314").EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })).OrderBy(f => f.DirectoryName, StringComparer.Ordinal).ThenBy(f => f.Name, StringComparer.Ordinal).Take(40000).ToArray();
        var dirs = files.Select(f => f.DirectoryName!).Distinct().Order(StringComparer.Ordinal).Select((d, i) => (d, i)).ToDictionary(p => p.d, p => p.i); var ext = files.Select(f => f.Extension).Distinct().Order(StringComparer.Ordinal).Select((d, i) => (d, i)).ToDictionary(p => p.d, p => p.i);
        Add("File2.大きさ", files.Select(f => f.Length)); Add("File2.更新日時", files.Select(f => f.LastWriteTimeUtc.Ticks)); Add("File2.更新日", files.Select(f => f.LastWriteTimeUtc.Date.Ticks)); Add("File2.フォルダー", files.Select(f => (long)dirs[f.DirectoryName!])); Add("File2.拡張子", files.Select(f => (long)ext[f.Extension])); Add("File2.名前の長さ", files.Select(f => (long)f.Name.Length));
        var sh = files.ToArray(); new Random(8).Shuffle(sh); Add("File2.大きさ 順不同", sh.Select(f => f.Length)); Add("File2.更新日 順不同", sh.Select(f => f.LastWriteTimeUtc.Date.Ticks)); Add("File2.名前の長さ 順不同", sh.Select(f => (long)f.Name.Length)); Add("File2.フォルダー 順不同", sh.Select(f => (long)dirs[f.DirectoryName!]));
        return l;
    }
    /// 確かめ用 2。.NET の全 DLL のメタデータ表を、(DLL、行番号) の順につないだ大きい表
    public static List<Column> Big()
    {
        var d = new SortedDictionary<string, List<long>>(StringComparer.Ordinal); void A(string n, long v) { if (!d.TryGetValue(n, out var l)) d[n] = l = []; l.Add(v); } int no = 0;
        foreach (string file in Directory.GetFiles(Directory.GetDirectories(Fw, "10.*").First(), "*.dll").Order(StringComparer.Ordinal))
        {
            using var pe = new PEReader(File.OpenRead(file)); if (!pe.HasMetadata) continue; var m = pe.GetMetadataReader(); no++;
            foreach (var h in m.MethodDefinitions) { var x = m.GetMethodDefinition(h); A("Method.DLL(FK)", no); A("Method.行番号", MetadataTokens.GetRowNumber(h)); A("Method.Attributes", (long)x.Attributes); A("Method.ImplAttributes", (long)x.ImplAttributes); A("Method.RVA", x.RelativeVirtualAddress); A("Method.Name", MetadataTokens.GetHeapOffset(x.Name)); A("Method.Signature", MetadataTokens.GetHeapOffset(x.Signature)); A("Method.型(FK)", MetadataTokens.GetRowNumber(x.GetDeclaringType())); A("Method.引数の数", x.GetParameters().Count); }
            foreach (var h in m.TypeDefinitions) { var x = m.GetTypeDefinition(h); A("Type.Attributes", (long)x.Attributes); A("Type.BaseType(FK)", x.BaseType.IsNil ? 0 : MetadataTokens.GetToken(x.BaseType)); A("Type.Namespace", MetadataTokens.GetHeapOffset(x.Namespace)); A("Type.メソッドの数", x.GetMethods().Count); }
            foreach (var h in m.CustomAttributes) { var x = m.GetCustomAttribute(h); A("CustomAttribute.Parent(FK)", MetadataTokens.GetToken(x.Parent)); A("CustomAttribute.Constructor(FK)", MetadataTokens.GetToken(x.Constructor)); A("CustomAttribute.Value", MetadataTokens.GetHeapOffset(x.Value)); }
            foreach (var h in m.MemberReferences) { var x = m.GetMemberReference(h); A("MemberRef.Parent(FK)", MetadataTokens.GetToken(x.Parent)); A("MemberRef.Name", MetadataTokens.GetHeapOffset(x.Name)); A("MemberRef.Signature", MetadataTokens.GetHeapOffset(x.Signature)); }
            foreach (var h in m.FieldDefinitions) { var x = m.GetFieldDefinition(h); A("Field.Attributes", (long)x.Attributes); A("Field.Signature", MetadataTokens.GetHeapOffset(x.Signature)); }
            for (int i = 1; i <= m.GetTableRowCount(TableIndex.Param); i++) { var x = m.GetParameter(MetadataTokens.ParameterHandle(i)); A("Param.Sequence", x.SequenceNumber); A("Param.Attributes", (long)x.Attributes); A("Param.Name", MetadataTokens.GetHeapOffset(x.Name)); }
        }
        var l = d.Select(p => new Column("全DLL " + p.Key, true, [.. p.Value])).ToList();
        foreach (string n in new[] { "Method.Attributes", "Method.Signature", "Method.引数の数", "Type.Attributes" }) { var v = d[n].ToArray(); new Random(21).Shuffle(v); l.Add(new("全DLL " + n + " 順不同", true, v)); }
        return l;
    }
    static void Real(List<Column> l)
    {
        void Add(string n, IEnumerable<long> v, bool u = false) { var a = v.ToArray(); if (a.Length > 0) l.Add(new(n, true, a, u)); }
        string dir = Directory.GetDirectories(Fw, "10.*").Concat(Directory.GetDirectories(Fw)).First(d => File.Exists(Path.Combine(d, "System.Private.CoreLib.dll")));
        string core = Path.Combine(dir, "System.Private.CoreLib.dll"); Console.WriteLine("メタデータ: " + core);
        using (var pe = new PEReader(File.OpenRead(core)))
        {
            var m = pe.GetMetadataReader(); long T(EntityHandle h) => MetadataTokens.GetToken(h); long S(StringHandle h) => MetadataTokens.GetHeapOffset(h); long B(BlobHandle h) => MetadataTokens.GetHeapOffset(h);
            var md = m.MethodDefinitions.Select(m.GetMethodDefinition).ToArray(); var td = m.TypeDefinitions.Select(m.GetTypeDefinition).ToArray(); var fd = m.FieldDefinitions.Select(m.GetFieldDefinition).ToArray();
            Add("Method.Attributes", md.Select(x => (long)x.Attributes)); Add("Method.ImplAttributes", md.Select(x => (long)x.ImplAttributes)); Add("Method.RVA", md.Select(x => (long)x.RelativeVirtualAddress));
            Add("Method.Name位置", md.Select(x => S(x.Name))); Add("Method.Signature位置", md.Select(x => B(x.Signature))); Add("Method.型の番号(FK)", md.Select(x => (long)MetadataTokens.GetRowNumber(x.GetDeclaringType())));
            Add("Type.Attributes", td.Select(x => (long)x.Attributes)); Add("Type.BaseType(FK)", td.Select(x => x.BaseType.IsNil ? 0 : T(x.BaseType))); Add("Type.Name位置", td.Select(x => S(x.Name))); Add("Type.Namespace位置", td.Select(x => S(x.Namespace)));
            Add("Field.Attributes", fd.Select(x => (long)x.Attributes)); Add("Field.Signature位置", fd.Select(x => B(x.Signature)));
            var ps = Enumerable.Range(1, m.GetTableRowCount(TableIndex.Param)).Select(i => m.GetParameter(MetadataTokens.ParameterHandle(i))).ToArray();
            Add("Param.Sequence", ps.Select(x => (long)x.SequenceNumber)); Add("Param.Attributes", ps.Select(x => (long)x.Attributes)); Add("Param.Name位置", ps.Select(x => S(x.Name)));
            var ca = m.CustomAttributes.Select(m.GetCustomAttribute).ToArray(); Add("CustomAttribute.Parent(FK)", ca.Select(x => T(x.Parent))); Add("CustomAttribute.Constructor(FK)", ca.Select(x => T(x.Constructor))); Add("CustomAttribute.Value位置", ca.Select(x => B(x.Value)));
        }
        string sdk = Directory.GetDirectories(@"C:\Program Files\dotnet\sdk").SelectMany(d => Directory.GetFiles(d, "Microsoft.CodeAnalysis.CSharp.dll", SearchOption.AllDirectories)).First();
        using (var pe = new PEReader(File.OpenRead(sdk)))
        {
            var m = pe.GetMetadataReader(); var mr = m.MemberReferences.Select(m.GetMemberReference).ToArray();
            Add("MemberRef.Parent(FK)", mr.Select(x => (long)MetadataTokens.GetToken(x.Parent))); Add("MemberRef.Name位置", mr.Select(x => (long)MetadataTokens.GetHeapOffset(x.Name))); Add("MemberRef.Signature位置", mr.Select(x => (long)MetadataTokens.GetHeapOffset(x.Signature)));
        }
        var files = new DirectoryInfo(@"C:\Program Files\dotnet").EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).OrderBy(f => f.DirectoryName, StringComparer.Ordinal).ThenBy(f => f.Name, StringComparer.Ordinal).Take(60000).ToArray();
        var dirs = files.Select(f => f.DirectoryName!).Distinct().Order(StringComparer.Ordinal).Select((d, i) => (d, i)).ToDictionary(p => p.d, p => p.i); var ext = files.Select(f => f.Extension).Distinct().Order(StringComparer.Ordinal).Select((d, i) => (d, i)).ToDictionary(p => p.d, p => p.i);
        Add("File.大きさ", files.Select(f => f.Length)); Add("File.更新日時", files.Select(f => f.LastWriteTimeUtc.Ticks)); Add("File.更新日", files.Select(f => f.LastWriteTimeUtc.Date.Ticks));
        Add("File.フォルダー(FK)", files.Select(f => (long)dirs[f.DirectoryName!])); Add("File.拡張子(FK)", files.Select(f => (long)ext[f.Extension])); Add("File.名前の長さ", files.Select(f => (long)f.Name.Length));
        var sh = files.ToArray(); new Random(3).Shuffle(sh); Add("File.拡張子 順不同", sh.Select(f => (long)ext[f.Extension])); Add("File.大きさ 順不同", sh.Select(f => f.Length));
        Add("Unicode.分類(enum)", Enumerable.Range(0, 0x20000).Select(i => (long)CharUnicodeInfo.GetUnicodeCategory(i))); Add("Unicode.数の値×20", Enumerable.Range(0, 0x20000).Select(i => (long)Math.Round(CharUnicodeInfo.GetNumericValue(char.ConvertFromUtf32(i is >= 0xD800 and < 0xE000 ? 0x20 : i), 0) * 20)));
        Add("Unicode.大文字への差", Enumerable.Range(0, 0x10000).Select(i => (long)char.ToUpperInvariant((char)i) - i)); Add("Unicode.小文字への対応", Enumerable.Range(0, 0x10000).Select(i => (long)char.ToLowerInvariant((char)i)));
    }
    public static void Made(List<Column> l, int seed = 11)
    {
        var g = new Random(seed); const long Day = TimeSpan.TicksPerDay; double Exp() => -Math.Log(1 - g.NextDouble()); long t0 = new DateTime(2024, 1, 1).Ticks;
        void Add(string n, int count, Func<int, long> f, bool u = false) => l.Add(new(n, false, [.. Enumerable.Range(0, count).Select(f)], u));
        void Set(string n, long[] v, bool u) => l.Add(new(n, false, v, u));
        Add("定数", 100000, _ => 7); Add("等差 10ずつ", 100000, i => 1000 + 10L * i, true); long s = 0; Add("連番 1割が欠番", 100000, _ => s += g.Next(10) == 0 ? g.Next(2, 6) : 1, true);
        Add("公平 1000種", 100000, _ => g.Next(1000)); Add("公平 100万の範囲", 100000, _ => g.Next(1000000)); Add("公平 7万の範囲", 100000, _ => g.Next(70000)); Add("乱数 64ビット", 20000, _ => g.NextInt64(long.MinValue, long.MaxValue));
        Add("価格 50の倍数", 100000, _ => 50L * (1 + (long)(400 * Math.Pow(g.NextDouble(), 3)))); Add("日付 3年の中で順不同", 100000, _ => t0 + g.Next(1096) * Day); long tm = t0; Add("注文時刻 ミリ秒 増える", 100000, _ => tm += TimeSpan.TicksPerMillisecond * (1 + (long)(20000 * Exp())));
        Add("真偽 3%が偽", 100000, _ => g.Next(100) < 3 ? 0 : 1); Add("真偽 半々", 100000, _ => g.Next(2)); Add("状態 古い行は完了", 100000, i => i < 95000 ? (g.Next(100) < 4 ? 4 : 3) : g.Next(100) < (i - 95000) / 50 ? g.Next(3) : 3);
        Add("時期で変わる 200種", 100000, i => (i / 5000 * 7 + (int)(20 * Math.Pow(g.NextDouble(), 2))) % 200); Add("常連の多いFK 1万種", 100000, _ => (long)(10000 * Math.Pow(g.NextDouble(), 3)));
        var p = Enumerable.Range(0, 50000).Select(i => (long)i).ToArray(); g.Shuffle(p); Set("並べ替え 5万", p, true); var p2 = Enumerable.Range(0, 200).Select(i => (long)i).ToArray(); g.Shuffle(p2); Set("並べ替え 200", p2, true);
        var h = new HashSet<long>(); while (h.Count < 50000) h.Add(g.NextInt64(1000000000)); var ua = h.ToArray(); Set("固有 10億の範囲 順不同", ua, true); Set("固有 10億の範囲 小さい順", [.. ua.Order()], true); h.Clear(); while (h.Count < 50000) h.Add(g.NextInt64(60000)); ua = [.. h]; g.Shuffle(ua); Set("固有 6万の範囲 順不同", ua, true);
        double w = 20000; Add("ゆれる値(在庫など)", 100000, _ => (long)(w += (g.NextDouble() - 0.5) * 40)); Add("外れ値 1%", 100000, _ => g.Next(100) == 0 ? g.NextInt64(1000000000) : 1000 + g.Next(100)); Add("9割が0 残りは乱数", 100000, _ => g.Next(10) == 0 ? g.Next(1, 1000000) : 0);
        var codes = Enumerable.Range(0, 300).Select(_ => g.NextInt64(1L << 40)).ToArray(); Add("まばらな符号 300種 公平", 100000, _ => codes[g.Next(300)]); var pat = Enumerable.Range(0, 400).Select(_ => (long)g.Next(3000)).ToArray(); Add("400個の並びの繰返し 1割が乱れる", 100000, i => g.Next(10) == 0 ? g.Next(3000) : pat[i % 400]);
        long mx = 0; Add("前半は連番 後半は乱数", 100000, i => i < 50000 ? mx += 3 : g.Next(200000)); long ts = t0; Add("60秒ごと ときどき抜ける", 100000, _ => ts += TimeSpan.TicksPerSecond * (g.Next(50) == 0 ? 60 * g.Next(2, 30) + 7 : 60)); long tq = t0; Add("間隔が3通りの時刻", 100000, _ => tq += (g.Next(3) switch { 0 => 864001237L, 1 => 36007171L, _ => 1200000011L }));
        Add("曜日 7の繰返し", 100000, i => i % 7); int r = 0, q = 0; Add("明細の行番号", 100000, _ => { if (r >= q) { r = 0; q = g.Next(1, 6); } return ++r; }); Add("数量 小さい数が多い", 100000, _ => 1 + (long)(1.2 * Exp()));
        Add("小さい表 enum 200行", 200, _ => g.Next(100) < 70 ? 0 : g.Next(1, 5)); Add("小さい表 日付 200行", 200, _ => t0 + g.Next(365) * Day); Add("小さい表 金額 1000行", 1000, _ => 10L * g.Next(1, 5000)); Add("公平 47種 200行", 200, _ => g.Next(47));
    }
}
