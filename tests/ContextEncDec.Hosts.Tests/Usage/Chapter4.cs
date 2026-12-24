// 使い方(docs/Usage.md)のコードを、そのまま写したもの。UsageTests が、文書と同じかを確かめる。
using ApexPack;
using MemoryPack;

namespace ContextEncDec.Hosts.Tests.Usage.ForMemoryPack
{
    [MemoryPackable]
    public partial class Report
    {
        public string Title { get; set; } = "";

        [ContextPack<List<Sale>, ListContext<Sale, SaleContext>>]
        public List<Sale>? Sales { get; set; }

        public int Checksum { get; set; }
    }

    public static class Example
    {
        public static (byte[], Report?) Run(Report report)
        {
            byte[] bytes = MemoryPackSerializer.Serialize(report);
            Report? back = MemoryPackSerializer.Deserialize<Report>(bytes);
            return (bytes, back);
        }
    }
}

namespace ContextEncDec.Hosts.Tests.Usage.ForApexPack
{
    [Packable]
    public partial class Report
    {
        public string Title { get; set; } = "";

        [Formatter(typeof(ApexContextFormatter<List<Sale>, ListContext<Sale, SaleContext>>))]
        public List<Sale>? Sales { get; set; }

        public int Checksum { get; set; }
    }

    public static class Example
    {
        public static (byte[], Report) Run(Report report)
        {
            byte[] bytes = Serializer.Serialize(report);
            Report back = Serializer.Deserialize<Report>(bytes);
            return (bytes, back);
        }
    }
}

namespace ContextEncDec.Hosts.Tests.Usage
{
    public static class Streams
    {
        public static List<Sale> Run(Stream stream, List<Sale> sales)
        {
            using (var writer = new ContextStreamWriter<Sale>(stream, new SaleContext()))
            {
                foreach (Sale[] block in sales.Chunk(256)) writer.WriteBlock(block);
                writer.Complete();                       // 終わりの印。忘れると、読む側で例外になる
            }

            stream.Position = 0;                         // 同じ stream を続けて読むときだけ要る

            var reader = new ContextStreamReader<Sale>(stream, new SaleContext());
            var all = new List<Sale>();
            while (reader.ReadBlock(all)) { }
            return all;
        }
    }
}
