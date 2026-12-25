#:property TargetFramework=net10.0
#:project ../../src/ContextEncDec/ContextEncDec.csproj

// 数件しかないデータは、先に見本で練習させておくと、もっと小さくなる。
using ContextEncDec;

// 見本。本番の 1 通と同じくらいの件数(ここでは 5 件)に分ける。
var samples = Enumerable.Range(0, 500).Select(i => MakeReadings(5, seed: 1000 + i)).ToList();

var trained = new ListContext<Reading, ReadingContext>();
byte[] learned = ContextCoder.Train(samples, trained);       // 結果はファイルに保存できる

// 読む側も、同じ練習の結果を読み込む。
var receiver = new ListContext<Reading, ReadingContext>();
receiver.LoadPrior(learned);

var untrained = new ListContext<Reading, ReadingContext>();
int before = 0, after = 0;
bool same = true;
for (int i = 0; i < 200; i++)                                // 見本に使っていない 200 通
{
    List<Reading> message = MakeReadings(5, seed: i);
    before += ContextCoder.Encode(message, untrained).Length;
    byte[] bytes = ContextCoder.Encode(message, trained);
    after += bytes.Length;
    same &= ContextCoder.Decode(bytes, receiver).SequenceEqual(message);
}
Console.WriteLine($"練習なし   : 1 通の平均 {before / 200.0:F1} バイト");
Console.WriteLine($"練習あり   : 1 通の平均 {after / 200.0:F1} バイト");
Console.WriteLine($"元に戻った : {(same ? "はい" : "いいえ")}");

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
練習なし   : 1 通の平均 9.7 バイト
練習あり   : 1 通の平均 4.7 バイト
元に戻った : はい
*/
