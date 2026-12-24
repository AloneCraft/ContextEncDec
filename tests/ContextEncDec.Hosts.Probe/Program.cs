using System.Buffers;
using System.Security.Cryptography;
using ContextEncDec.Hosts.Probe;
using ContextEncDec.Probe;
using MemoryPack;

// 引数なし: 見本を書いて読み戻し、結果のハッシュを表示する。環境を変えて起動し、同じ結果になるかを確かめるために使う。
// allocations: 2 回目からの書込みで確保した量を表示する。
// write-golden <フォルダー>、write-priors <フォルダー>: 固定した見本を作り直す。
switch (args)
{
    case ["allocations"]: foreach (string line in HostAllocations.Lines()) Console.WriteLine(line); break;
    case ["write-golden", var folder]: foreach (var (name, bytes) in HostSamples.All()) File.WriteAllBytes(Path.Combine(folder, name), bytes); break;
    case ["write-priors", var folder]: Priors.Write(folder); break;
    default: foreach (var (name, bytes) in HostSamples.All()) Console.WriteLine($"{name} {bytes.Length} {Convert.ToHexString(SHA256.HashData(bytes))}"); break;
}

public static class HostSamples
{
    public static List<Sale> Sales => Samples.Sales(60, seed: 7);

    /// <summary>3 つの計画で書いた見本。拡張子は、mp が MemoryPack、ap が ApexPack。</summary>
    public static IEnumerable<(string Name, byte[] Bytes)> All()
    {
        var one = new Report { Title = "一", Sales = Sales, Checksum = 11 };
        var two = new Report2 { Title = "二", Sales = Sales, Checksum = 22 };
        var three = new Report3 { Title = "三", Sales = Sales, Checksum = 33 };
        yield return ("plan1.mp", Check(MemoryPackSerializer.Serialize(one), b => MemoryPackSerializer.Deserialize<Report>(b)!.Sales));
        yield return ("plan2.mp", Check(MemoryPackSerializer.Serialize(two), b => MemoryPackSerializer.Deserialize<Report2>(b)!.Sales));
        yield return ("plan3.mp", Check(MemoryPackSerializer.Serialize(three), b => MemoryPackSerializer.Deserialize<Report3>(b)!.Sales));
        yield return ("plan1.ap", Check(ApexPack.Serializer.Serialize(one), b => ApexPack.Serializer.Deserialize<Report>(b).Sales));
        yield return ("plan2.ap", Check(ApexPack.Serializer.Serialize(two), b => ApexPack.Serializer.Deserialize<Report2>(b).Sales));
        yield return ("plan3.ap", Check(ApexPack.Serializer.Serialize(three), b => ApexPack.Serializer.Deserialize<Report3>(b).Sales));
    }

    private static byte[] Check(byte[] bytes, Func<byte[], List<Sale>?> read) => read(bytes)!.SequenceEqual(Sales) ? bytes : throw new InvalidOperationException("読み戻した値が違います。");
}

public static class HostAllocations
{
    public static IEnumerable<string> Lines()
    {
        var meter = new AllocationMeter();
        var buffer = new ArrayBufferWriter<byte>(1 << 20);
        var array = new byte[1 << 20];
        void MemoryPack<T>(string name, T value) => meter.Measure("memorypack-" + name, () => { buffer.ResetWrittenCount(); MemoryPackSerializer.Serialize(buffer, value); });
        void ApexPackTo<T>(string name, T value) where T : ApexPack.ISerializePackable<T>
        {
            meter.Measure("apexpack-" + name, () => { buffer.ResetWrittenCount(); ApexPack.Serializer.Serialize(buffer, value); });
            meter.Measure("apexpack-span-" + name, () => ApexPack.Serializer.Serialize(array, in value));
        }
        foreach (int count in new[] { 3, 500 })
        {
            var sales = Samples.Sales(count);
            MemoryPack($"plan1-{count}", new Report { Sales = sales });
            MemoryPack($"plan3-{count}", new Report3 { Sales = sales });
            ApexPackTo($"plan1-{count}", new Report { Sales = sales });
            ApexPackTo($"plan3-{count}", new Report3 { Sales = sales });
        }
        MemoryPack("null", new Report());
        ApexPackTo("null", new Report());
        return meter.Lines;
    }
}
