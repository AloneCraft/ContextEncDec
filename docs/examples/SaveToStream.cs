#:property TargetFramework=net10.0
#:project ../../src/ContextEncDec/ContextEncDec.csproj

// 何件かずつまとめて、ファイルに書く。まとめる件数で、大きさが変わる。
using ContextEncDec;

List<Reading> readings = MakeReadings(1000, seed: 1);
string path = Path.GetTempFileName();
try
{
    foreach (int size in new[] { 1000, 250, 10 })
    {
        using (var file = File.Create(path))
        using (var writer = new ContextStreamWriter<Reading>(file, new ReadingContext()))
        {
            foreach (Reading[] block in readings.Chunk(size)) writer.WriteBlock(block);
            writer.Complete();                   // 「ここで終わり」の印。忘れると、読むときに例外になる
        }

        var back = new List<Reading>();
        using (var file = File.OpenRead(path))
        {
            var reader = new ContextStreamReader<Reading>(file, new ReadingContext());
            while (reader.ReadBlock(back)) { }
        }
        Console.WriteLine($"{size:N0} 件ずつ: {new FileInfo(path).Length:N0} バイト、元に戻った: {(back.SequenceEqual(readings) ? "はい" : "いいえ")}");
    }
}
finally { File.Delete(path); }

// 10 台の温度計。1 台ごとに、前回とあまり変わらない温度を送ってくる。
static List<Reading> MakeReadings(int count, int seed)
{
    var random = new Random(seed);
    int[] now = [.. Enumerable.Range(0, 10).Select(i => 180 + 5 * i)];
    var readings = new List<Reading>();
    for (int i = 0; i < count; i++)
    {
        int sensor = i % 10;
        now[sensor] += random.Next(-1, 2);
        readings.Add(new Reading(sensor, now[sensor]));
    }
    return readings;
}

public readonly record struct Reading(int Sensor, int Temperature);

public sealed class ReadingContext : ContextModel<Reading>
{
    private readonly SymbolModel _sensor;
    private readonly IntModel _temperature;
    private readonly Kept<int> _previous;
    private readonly KeptMap<int, int> _last;

    public ReadingContext()
    {
        _sensor = Symbols(10, contexts: 11);     // 前の温度計 10 台 + 「前がない」
        _temperature = Integer(contexts: 2);     // 前回の温度を知らないか、知っているか
        _previous = Keep(10);
        _last = KeepMap<int, int>();
    }

    public override Reading Code<TCoder>(ref TCoder c, Reading v)
    {
        int sensor = _sensor.Code(ref c, v.Sensor, context: _previous.Value);
        bool known = _last.TryGet(sensor, out int last);
        int temperature = last + (int)_temperature.CodeSigned(ref c, v.Temperature - last, context: known ? 1 : 0);
        _previous.Value = sensor;
        _last.Set(sensor, temperature);
        return TCoder.IsDecoding ? new Reading(sensor, temperature) : v;
    }
}

/* 出力
1,000 件ずつ: 271 バイト、元に戻った: はい
250 件ずつ: 309 バイト、元に戻った: はい
10 件ずつ: 1,544 バイト、元に戻った: はい
*/
