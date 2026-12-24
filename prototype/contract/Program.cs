using ContextEncDec; using Demo.Tables; using Seamless.Collections.Persisted; using Seamless.Execution; using MemoryPack; using Store = Seamless.Execution.Store;
var r = new Random(3); var cs = Enumerable.Range(0, 2000).Select(i => new Customer(Demo.Keys.Customer.Create("C" + (i * 7919L % 1000003).ToString("D7")), "客" + r.Next(500))).ToArray(); r.Shuffle(cs);
var os = Enumerable.Range(0, 20000).Select(i => new Order(Demo.Keys.Order.Create(i * 3), cs[(int)(2000 * Math.Pow(r.NextDouble(), 2))].code, r.Next(5000))).ToArray(); r.Shuffle(os);
try { _ = Comparer<Demo.Keys.Customer>.Default.Compare(cs[0].Key, cs[1].Key); Console.WriteLine("既定の比較: 動く"); } catch (Exception e) { Console.WriteLine("既定の比較: " + e.GetType().Name); }
using var store = Store.CreateTemporary(temporaryDirectory: @"D:\CodexTemp\ContextEncDec\contract\tmp");
using var sc = Sort<Customer, Demo.Keys.Customer>(store, "c", cs); using var so = Sort<Order, Demo.Keys.Order>(store, "o", os);
if (!sc.SequenceEqual(cs.OrderBy(x => x.code, StringComparer.Ordinal)) || !so.SequenceEqual(os.OrderBy(x => x.id))) throw new Exception("並び");
byte[] bc = Write(sc, new Sources()), bo = Write(so, new Sources().With(new SortedKeys<Customer, Demo.Keys.Customer>(sc)));     // 親の番号は、並べた SortedList からそのまま引く
var rc = Read<Customer>(bc, new Sources()); using var parents = Sort<Customer, Demo.Keys.Customer>(store, "p", rc); var ro = Read<Order>(bo, new Sources().With(new SortedKeys<Customer, Demo.Keys.Customer>(parents)));
if (!rc.SequenceEqual(sc) || !ro.SequenceEqual(so)) throw new Exception("往復"); Console.WriteLine("合格: SortedList で並べ、親の番号を引き、書いて元に戻した");
long Single<T>(IEnumerable<T> rows, ContextModel<T> m) => rows.Sum(x => (long)ContextCoder.Encode(x, m).Length); long Pack<T>(IEnumerable<T> rows) => rows.Sum(x => (long)MemoryPackSerializer.Serialize(x).Length);
Console.WriteLine($"注文 2 万行  MemoryPack {Pack(so):N0}  1行ずつ別々に圧縮 {Single(so, Make<Order>(new Sources().With(new SortedKeys<Customer, Demo.Keys.Customer>(sc)))):N0}  続けて圧縮 {bo.Length:N0}");
Console.WriteLine($"顧客 2 千行  MemoryPack {Pack(sc):N0}  1行ずつ別々に圧縮 {Single(sc, Make<Customer>(new Sources())):N0}  続けて圧縮 {bc.Length:N0}");
static ContextModel<T> Make<T>(IContextKeys k) where T : IContextEncDec<T> => T.CreateContextModel(k);
static SortedList<T> Sort<T, TKey>(Store s, string n, IEnumerable<T> rows) where T : struct, IKeyOrder<T, TKey> { var l = s.CreatePersistedSortedList(n, new ByKey<T, TKey>(), "key-v1", 1 << 20); foreach (var x in rows) l.Add(x); l.CompleteAdding(); return l; }
static byte[] Write<T>(IEnumerable<T> rows, IContextKeys k) where T : IContextEncDec<T> { var ms = new MemoryStream(); using var w = new ContextStreamWriter<T>(ms, Make<T>(k)); foreach (var b in rows.Chunk(4096)) w.WriteBlock(b); w.Complete(); return ms.ToArray(); }
static List<T> Read<T>(byte[] b, IContextKeys k) where T : IContextEncDec<T> { var l = new List<T>(); var rd = new ContextStreamReader<T>(new MemoryStream(b), Make<T>(k)); while (rd.ReadBlock(l)) { } return l; }
// 部品の側に置く契約
public interface IContextKeys { IKeyNumbers<TKey> Of<TKey>(); }                                    // 親の番号表を、キーの型で引く
public interface IContextEncDec<TSelf> where TSelf : IContextEncDec<TSelf> { static abstract ContextModel<TSelf> CreateContextModel(IContextKeys parents); }
// SeamlessDB の側に置く契約
public interface IKeyOrder<TSelf, TKey> : Seamless.Collections.IRecord<TKey> where TSelf : struct, IKeyOrder<TSelf, TKey> { static abstract int Compare(TKey a, TKey b); static abstract TSelf Probe(TKey key); }
public sealed class ByKey<T, TKey> : IComparer<T> where T : struct, IKeyOrder<T, TKey> { public int Compare(T a, T b) => T.Compare(a.Key, b.Key); }
public sealed class SortedKeys<T, TKey>(SortedList<T> rows) : IKeyNumbers<TKey> where T : struct, IKeyOrder<T, TKey> { public int Count => rows.Count; public TKey this[int i] => rows[i].Key; public int IndexOf(TKey k) => (int)rows.IndexOf(T.Probe(k)); }
public sealed class Sources : IContextKeys { readonly Dictionary<Type, object> _d = []; public Sources With<TKey>(IKeyNumbers<TKey> k) { _d.Add(typeof(TKey), k); return this; } public IKeyNumbers<TKey> Of<TKey>() => (IKeyNumbers<TKey>)_d[typeof(TKey)]; }
