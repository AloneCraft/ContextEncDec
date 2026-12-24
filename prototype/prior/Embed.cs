using System.Buffers;
using System.Diagnostics;
using ContextEncDec;
using MemoryPack;
[MemoryPackable] public partial class OnlyList { [ContextPack<List<Order>, ListContext<Order, OrderContext>>] public List<Order>? Orders { get; set; } }
[ApexPack.Packable] public partial class OnlyListApex { [ApexPack.Formatter(typeof(ApexContextFormatter<List<Order>, ListContext<Order, OrderContext>>))] public List<Order>? Orders { get; set; } }
/// <summary>同じ符号化を、直接呼んだ場合と、MemoryPack / ApexPack のメンバーとして呼んだ場合の差。</summary>
public static class Embed
{
    public static void Run()
    {
        foreach (int n in new[] { 1, 100, 10_000 })
        {
            var l = OrderData.Make(n, 3); var a = new OnlyList { Orders = l }; var b = new OnlyListApex { Orders = l }; var w = new ArrayBufferWriter<byte>(1 << 20); var m = new ListContext<Order, OrderContext>(); int reps = Math.Max(1, 20_000 / n);
            var t = new double[6]; Array.Fill(t, 1e18); byte[] x = ContextCoder.Encode(l, m), y = MemoryPackSerializer.Serialize(a), z = ApexPack.Serializer.Serialize(b);
            for (int r = 0; r < 60; r++)
            {
                T(0, () => { w.ResetWrittenCount(); ContextCoder.Encode(ref w, l, m); }); T(1, () => { w.ResetWrittenCount(); MemoryPackSerializer.Serialize(w, a); }); T(2, () => { w.ResetWrittenCount(); ApexPack.Serializer.Serialize(w, b); });
                T(3, () => ContextCoder.Decode(x, m)); T(4, () => MemoryPackSerializer.Deserialize<OnlyList>(y)); T(5, () => ApexPack.Serializer.Deserialize<OnlyListApex>(z));
            }
            void T(int i, Action f) { long s = Stopwatch.GetTimestamp(); for (int k = 0; k < reps; k++) f(); t[i] = Math.Min(t[i], Stopwatch.GetElapsedTime(s).TotalNanoseconds / reps); }
            Console.WriteLine($"{n,6}件: 書込 直接 {t[0],10:F0} / MemoryPack 内 {t[1],10:F0} / ApexPack 内 {t[2],10:F0} ns | 読込 直接 {t[3],10:F0} / MemoryPack 内 {t[4],10:F0} / ApexPack 内 {t[5],10:F0} ns");
        }
    }
}
