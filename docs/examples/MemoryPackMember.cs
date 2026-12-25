#:property TargetFramework=net10.0
#:package MemoryPack@1.22.0
#:project ../../src/ContextEncDec.MemoryPack/ContextEncDec.MemoryPack.csproj

// MemoryPack の型の中で、一覧のメンバーだけを小さくする。
using ContextEncDec;
using MemoryPack;

List<Reading> readings = MakeReadings(1000, seed: 1);

byte[] plain = MemoryPackSerializer.Serialize(new PlainReport { Title = "温度", Readings = readings });
byte[] small = MemoryPackSerializer.Serialize(new Report { Title = "温度", Readings = readings });
Report back = MemoryPackSerializer.Deserialize<Report>(small)!;

Console.WriteLine($"印なし     : {plain.Length:N0} バイト");
Console.WriteLine($"印あり     : {small.Length:N0} バイト");
Console.WriteLine($"元に戻った : {(back.Title == "温度" && back.Readings!.SequenceEqual(readings) ? "はい" : "いいえ")}");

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

[MemoryPackable]
public partial record struct Reading(int Sensor, int Temperature);

[MemoryPackable]
public partial class PlainReport
{
    public string Title { get; set; } = "";
    public List<Reading>? Readings { get; set; }
}

[MemoryPackable]
public partial class Report
{
    public string Title { get; set; } = "";

    [ContextPack<List<Reading>, ListContext<Reading, ReadingContext>>]     // ここだけ小さくする
    public List<Reading>? Readings { get; set; }
}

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
印なし     : 8,019 バイト
印あり     : 249 バイト
元に戻った : はい
*/
