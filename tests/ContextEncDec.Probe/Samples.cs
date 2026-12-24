using System.Text;

namespace ContextEncDec.Probe;

/// <summary>種を固定した人工データ。縮み方の目安には使えない。</summary>
public static class Samples
{
    // System.Random の並びは版で変わり得るので、自分で持つ。
    public sealed class Dice(ulong seed)
    {
        private ulong _state = seed;
        public ulong Next64()
        {
            ulong z = _state += 0x9E3779B97F4A7C15;
            z = (z ^ z >> 30) * 0xBF58476D1CE4E5B9;
            z = (z ^ z >> 27) * 0x94D049BB133111EB;
            return z ^ z >> 31;
        }
        public int Next(int n) => (int)(Next64() % (ulong)n);
        public bool Chance(int percent) => Next(100) < percent;
        /// <summary>けた数がまんべんなく散らばる数。</summary>
        public ulong AnySize() { int bits = Next(65); return bits == 0 ? 0 : Next64() >> 64 - bits; }
    }

    public static List<Sale> Sales(int count, ulong seed = 1)
    {
        var dice = new Dice(seed);
        var list = new List<Sale>(count);
        var price = new int[20];
        int id = 1000, country = 0;
        for (int i = 0; i < count; i++)
        {
            id += dice.Chance(90) ? 1 : dice.Next(30);
            if (dice.Chance(30)) country = dice.Next(3);
            int item = dice.Next(20);
            if (price[item] == 0 || dice.Chance(10)) price[item] = 100 + dice.Next(5000);
            list.Add(new Sale { Id = id, Country = (Country)country, Currency = (Currency)(dice.Chance(97) ? country : dice.Next(3)), Item = $"商品-{item:D3}", Price = price[item] });
        }
        return list;
    }

    private static readonly string[] s_cities = ["東京", "大阪", "New York", "München", "", "札幌🍺"];

    public static List<Everything> Everything(int count, ulong seed = 2)
    {
        var dice = new Dice(seed);
        Address Where() => new(s_cities[dice.Next(s_cities.Length)], dice.Chance(30) ? null : $"{dice.Next(1000):D3}-{dice.Next(50):D4}");
        var list = new List<Everything>(count);
        long ticks = new DateTime(2026, 1, 1).Ticks;
        double rate = 0.1;
        for (int i = 0; i < count; i++)
        {
            ticks += dice.Next(1_000_000_000);
            if (dice.Chance(20)) rate = dice.Next(5) switch { 0 => double.NaN, 1 => -0.0, 2 => double.MaxValue, 3 => double.Epsilon, _ => dice.Next(1000) / 7.0 };
            var map = new Dictionary<string, long>();
            for (int k = dice.Next(4); k > 0; k--) map[$"鍵{dice.Next(9)}"] = (long)dice.AnySize();
            list.Add(new Everything
            {
                Kind = dice.Next(3), Level = dice.Next(40), Amount = (uint)dice.AnySize(), Discount = dice.Chance(40) ? null : (int)dice.AnySize(),
                Note = dice.Next(4) switch { 0 => null, 1 => "", 2 => $"メモ{dice.Next(5)}", _ => "壊れた\uD800組" + dice.Next(3) },
                Path = $"/usr/share/dotnet/{dice.Next(3)}/{s_cities[dice.Next(3)]}/file{dice.Next(500)}.dll",
                Samples = [.. Enumerable.Range(0, dice.Next(6)).Select(_ => (int)dice.AnySize())],
                To = Where(), From = Where(), At = new DateTime(ticks, (DateTimeKind)dice.Next(3)), Rate = rate,
                Tax = dice.Next(4) switch { 0 => 0.10m, 1 => decimal.MinValue, 2 => 1.0m, _ => dice.Next(9999) / 100m },
                Key = new Guid((int)dice.Next64(), (short)dice.Next64(), 3, 4, 5, 6, 7, 8, 9, 10, (byte)dice.Next64()),
                Others = [.. Enumerable.Range(0, dice.Next(4)).Select(_ => Where())], Map = map,
            });
        }
        return list;
    }

    public static List<string?> Words(int count, ulong seed = 3)
    {
        var dice = new Dice(seed);
        var list = new List<string?>(count);
        var b = new StringBuilder();
        for (int i = 0; i < count; i++)
        {
            b.Clear();
            switch (dice.Next(8))
            {
                case 0: list.Add(null); continue;
                case 1: if (i > 0) { list.Add(list[dice.Next(i)]); continue; } break;
                case 2: for (int k = dice.Next(20); k > 0; k--) b.Append((char)dice.Next(65536)); break;        // 対になっていないサロゲートを含む
                case 3: for (int k = dice.Next(20); k > 0; k--) b.Append((char)('あ' + dice.Next(80))); break;
                case 4: b.Append("https://example.com/").Append(dice.Next(20)).Append("/index.html?q=").Append(dice.Next(1000)); break;
                case 5: b.Append('x', dice.Next(300)); break;
                default: for (int k = dice.Next(12); k > 0; k--) b.Append((char)('a' + dice.Next(26))); break;
            }
            list.Add(b.ToString());
        }
        return list;
    }

    /// <summary>見本に使う件数。Follow は 65,536 までしか書けない。</summary>
    public static int LargeCount(NumberStyle style) => style == NumberStyle.Follow ? 65_536 : 70_000;

    public static (int Count, int[] Values) Numbers(NumberStyle style, int count, int length, ulong seed = 4)
    {
        var dice = new Dice(seed);
        var values = new int[length];
        int at = 0;
        for (int i = 0; i < length; i++)
        {
            at = dice.Next(6) switch { 0 or 1 => at, 2 or 3 => (int)((at + 1L) % count), 4 => dice.Next(Math.Min(count, 9)), _ => dice.Next(count) };
            values[i] = at;
        }
        if (length > 2) { values[1] = count - 1; values[2] = 0; }
        if (style == NumberStyle.Ascending) Array.Sort(values);
        // 半分は、前に出た並びの繰返しにする。
        if (style == NumberStyle.Follow) for (int i = length / 2; i < length; i++) if (i % 29 != 0) values[i] = values[i % (length / 4 + 1)];
        return (count, values);
    }
}
