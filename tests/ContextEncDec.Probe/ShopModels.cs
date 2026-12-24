using System.Text;
using ContextEncDec;

namespace ContextEncDec.Probe;

// 店のデータ。親と子を、キーの番号で結び付ける手書きのモデル。

public sealed record Customer { public string Id { get; set; } = ""; public string? Name { get; set; } }
public sealed record ShipTo { public string CustomerId { get; set; } = ""; public int No { get; set; } public string City { get; set; } = ""; }
public sealed record ShopOrder
{
    public int Id { get; set; }
    public string CustomerId { get; set; } = "";
    /// <summary>届け先の番号。同じ顧客の <see cref="ShipTo"/> を指す。</summary>
    public int ShipToNo { get; set; }
    /// <summary>紹介した顧客。いなければ null。</summary>
    public string? IntroducedBy { get; set; }
    /// <summary>交換の元になった注文。別の区切りで先に書いた注文を指す。</summary>
    public int? ReplacedId { get; set; }
}
public sealed record OrderLine { public int OrderId { get; set; } public int No { get; set; } public string Item { get; set; } = ""; public int Quantity { get; set; } public int Price { get; set; } }

/// <summary>顧客。キーの順に並んでいるので、前と共通する先頭を省く。</summary>
public sealed class CustomerContext : ContextModel<Customer>
{
    private readonly SortedTextModel _id;
    private readonly TextModel _name;
    public KeyNumbers<string> Ids { get; }
    public CustomerContext() { _id = SortedText(); _name = Text(); Ids = Keys<string>(); }
    public override Customer Code<TC>(ref TC c, Customer v)
    {
        string id = _id.Code(ref c, v.Id);
        Ids.Add(ref c, id);
        string? name = _name.CodeOrNull(ref c, v.Name);
        return TC.IsDecoding ? new Customer { Id = id, Name = name } : v;
    }
}

/// <summary>届け先。顧客と番号の組がキーになる。</summary>
public sealed class ShipToContext : ContextModel<ShipTo>
{
    private readonly ReferenceModel<string> _customer;
    private readonly IntModel _no;
    private readonly TextModel _city;
    private readonly Kept<string> _previous;
    private readonly Kept<int> _previousNo;
    public KeyNumbers<(string Customer, int No)> Ids { get; }
    public ShipToContext(IKeyNumbers<string> customers)
    {
        _customer = Reference(customers); _no = Integer(2); _city = Text();
        _previous = Keep(""); _previousNo = Keep(0);
        Ids = Keys<(string, int)>();
    }
    public override ShipTo Code<TC>(ref TC c, ShipTo v)
    {
        string customer = _customer.Code(ref c, v.CustomerId);
        bool same = customer == _previous.Value;
        int from = same ? _previousNo.Value + 1 : 1, no = from + (int)_no.CodeSigned(ref c, v.No - from, same ? 1 : 0);
        string city = _city.Code(ref c, v.City);
        _previous.Value = customer; _previousNo.Value = no;
        Ids.Add(ref c, (customer, no));
        return TC.IsDecoding ? new ShipTo { CustomerId = customer, No = no, City = city } : v;
    }
}

public sealed class ShopOrderContext : ContextModel<ShopOrder>
{
    private readonly IntModel _id;
    private readonly ReferenceModel<string> _customer, _introducer;
    private readonly ReferenceModel<(string Customer, int No)> _shipTo;
    private readonly ReferenceModel<int> _replaced;
    private readonly IKeyNumbers<(string Customer, int No)> _places;
    private readonly Kept<int> _previousId;
    public ShopOrderContext(IKeyNumbers<string> customers, IKeyNumbers<(string Customer, int No)> places, IKeyNumbers<int> orders)
    {
        _places = places;
        _id = Integer(); _previousId = Keep(0);
        _customer = Reference(customers, NumberStyle.Frequent);
        _introducer = Reference(customers, NumberStyle.Even, contexts: 2);
        _shipTo = Reference(places, NumberStyle.Frequent, learnedBits: 4);
        _replaced = Reference(orders);
    }
    public override ShopOrder Code<TC>(ref TC c, ShopOrder v)
    {
        int id = _previousId.Value + (int)_id.CodeSigned(ref c, v.Id - _previousId.Value);
        _previousId.Value = id;
        string customer = _customer.Code(ref c, v.CustomerId);
        // 顧客がわかれば、届け先の候補はその顧客のものだけになる。
        var candidates = _places.FindRange(k => string.CompareOrdinal(k.Customer, customer));
        var shipTo = _shipTo.Code(ref c, (customer, v.ShipToNo), candidates);
        string? introducer = _introducer.CodeOrNull(ref c, v.IntroducedBy, candidates.Count > 1 ? 1 : 0);
        int? replaced = _replaced.CodeOrNull(ref c, v.ReplacedId);
        return TC.IsDecoding ? new ShopOrder { Id = id, CustomerId = customer, ShipToNo = shipTo.No, IntroducedBy = introducer, ReplacedId = replaced } : v;
    }
}

/// <summary>注文のキーだけの区切り。注文どうしが指し合うので、中身より先に、全部のキーを書く。</summary>
public sealed class OrderKeyContext : ContextModel<int>
{
    private readonly IntModel _id;
    private readonly Kept<int> _previous;
    public KeyNumbers<int> Ids { get; }
    public OrderKeyContext() { _id = Integer(); _previous = Keep(0); Ids = Keys<int>(); }
    public override int Code<TC>(ref TC c, int v)
    {
        int id = _previous.Value + (int)_id.CodeSigned(ref c, v - _previous.Value);
        _previous.Value = id;
        Ids.Add(ref c, id);
        return id;
    }
}

public sealed class OrderLineContext : ContextModel<OrderLine>
{
    private readonly ReferenceModel<int> _order;
    private readonly IntModel _no, _quantity, _price;
    private readonly TextModel _item;
    private readonly KeptMap<string, int> _lastPrice;
    private readonly Kept<int> _previousOrder, _previousNo;
    public OrderLineContext(IKeyNumbers<int> orders)
    {
        _order = Reference(orders, NumberStyle.Ascending); _no = Integer(2); _quantity = Integer(); _price = Integer(2); _item = Text();
        _lastPrice = KeepMap<string, int>(); _previousOrder = Keep(-1); _previousNo = Keep(0);
    }
    public override OrderLine Code<TC>(ref TC c, OrderLine v)
    {
        int order = _order.Code(ref c, v.OrderId);
        bool same = order == _previousOrder.Value;
        int from = same ? _previousNo.Value + 1 : 1, no = from + (int)_no.CodeSigned(ref c, v.No - from, same ? 1 : 0);
        string item = _item.Code(ref c, v.Item);
        int quantity = (int)_quantity.CodeSigned(ref c, v.Quantity);
        bool known = _lastPrice.TryGet(item, out int last);
        int price = last + (int)_price.CodeSigned(ref c, v.Price - last, known ? 1 : 0);
        _previousOrder.Value = order; _previousNo.Value = no; _lastPrice.Set(item, price);
        return TC.IsDecoding ? new OrderLine { OrderId = order, No = no, Item = item, Quantity = quantity, Price = price } : v;
    }
}

public sealed record Shop(List<Customer> Customers, List<ShipTo> Places, List<ShopOrder> Orders, List<OrderLine> Lines)
{
    public bool Same(Shop other) => Customers.SequenceEqual(other.Customers) && Places.SequenceEqual(other.Places) && Orders.SequenceEqual(other.Orders) && Lines.SequenceEqual(other.Lines);

    public static Shop Make(int customers, int orders, ulong seed = 11)
    {
        var dice = new Samples.Dice(seed);
        const string Letters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var ids = new SortedSet<string>(StringComparer.Ordinal);
        while (ids.Count < customers) ids.Add((dice.Chance(20) ? "店-" : "CUST-") + string.Concat(Enumerable.Range(0, 5).Select(_ => Letters[dice.Next(32)])));
        string[] cities = ["東京", "大阪", "New York", "", "札幌🍺"];
        var shop = new Shop([], [], [], []);
        foreach (string id in ids)
        {
            shop.Customers.Add(new Customer { Id = id, Name = dice.Next(5) switch { 0 => null, 1 => "", int k => $"客{dice.Next(k * 200)}" } });
            for (int no = 1, n = 1 + dice.Next(4); n > 0; n--, no += dice.Chance(90) ? 1 : 2) shop.Places.Add(new ShipTo { CustomerId = id, No = no, City = cities[dice.Next(cities.Length)] });
        }
        for (int i = 0, id = 5000; i < orders; i++)
        {
            id += dice.Chance(90) ? 1 : 1 + dice.Next(9);
            string customer = shop.Customers[dice.Next(1 + dice.Next(customers))].Id;
            var places = shop.Places.Where(p => p.CustomerId == customer).ToList();
            shop.Orders.Add(new ShopOrder { Id = id, CustomerId = customer, ShipToNo = places[dice.Chance(70) ? 0 : dice.Next(places.Count)].No, IntroducedBy = dice.Chance(80) ? null : shop.Customers[dice.Next(customers)].Id });
            for (int no = 1, n = dice.Next(4); n > 0; n--, no++) { int item = dice.Next(30); shop.Lines.Add(new OrderLine { OrderId = id, No = no, Item = $"商品-{item:D3}", Quantity = 1 + dice.Next(1 + dice.Next(9)), Price = dice.Chance(95) ? 100 * item + 98 : dice.Next(5000) }); }
        }
        // 自分自身や、後ろの注文も指す。
        for (int i = 0; i < orders; i += 7) shop.Orders[i].ReplacedId = shop.Orders[dice.Next(orders)].Id;
        return shop;
    }

    /// <summary>表ごとの区切りに分けて、1 本の Stream へ続けて書く。</summary>
    public void Write(Stream stream, int blockSize = 100)
    {
        var customers = new CustomerContext();
        Segment(stream, customers, Customers, blockSize);
        var places = new ShipToContext(customers.Ids);
        Segment(stream, places, Places, blockSize);
        var orders = new OrderKeyContext();
        Segment(stream, orders, [.. Orders.Select(o => o.Id)], blockSize);
        Segment(stream, new ShopOrderContext(customers.Ids, places.Ids, orders.Ids), Orders, blockSize);
        Segment(stream, new OrderLineContext(orders.Ids), Lines, blockSize);
    }

    private static void Segment<T>(Stream stream, ContextModel<T> model, List<T> rows, int blockSize)
    {
        using var writer = new ContextStreamWriter<T>(stream, model);
        foreach (var block in rows.Chunk(blockSize)) writer.WriteBlock(block);
        writer.Complete();
    }

    public static Shop Read(Stream stream)
    {
        var customers = new CustomerContext();
        var customerRows = Segment(stream, customers);
        var places = new ShipToContext(customers.Ids);
        var placeRows = Segment(stream, places);
        var orders = new OrderKeyContext();
        Segment(stream, orders);
        return new Shop(customerRows, placeRows, Segment(stream, new ShopOrderContext(customers.Ids, places.Ids, orders.Ids)), Segment(stream, new OrderLineContext(orders.Ids)));
    }

    private static List<T> Segment<T>(Stream stream, ContextModel<T> model)
    {
        var rows = new List<T>();
        var reader = new ContextStreamReader<T>(stream, model);
        while (reader.ReadBlock(rows)) { }
        return rows;
    }
}

/// <summary>文字列の列を、値の一覧と残り回数で書く(仕様書 5.5 節)。</summary>
public sealed class ColumnContext : ContextModel<string[]>
{
    private readonly IntModel _rows, _kinds;
    private readonly SortedTextModel _list;
    private readonly CountModel _numbers;

    public ColumnContext(bool repeats) { _rows = Integer(); _kinds = Integer(); _list = SortedText(repeats); _numbers = Counts(); }

    public override string[] Code<TC>(ref TC c, string[] v)
    {
        string[] list = [];
        int[] counts = [];
        if (!TC.IsDecoding)
        {
            var groups = v.CountBy(x => x).ToList();
            groups.Sort((a, b) => CompareUtf8(a.Key, b.Key));
            list = [.. groups.Select(g => g.Key)];
            counts = [.. groups.Select(g => g.Value)];
        }
        int rows = (int)_rows.Code(ref c, (ulong)v.Length);
        if (rows == 0) return v;
        c.Reserve(rows, 8);
        int kinds = (int)_kinds.Code(ref c, (ulong)list.Length);
        if (kinds < 1 || kinds > rows) throw new InvalidDataException("種類の数が、値の数と合いません。");
        var known = new List<string>();
        for (int i = 0; i < kinds; i++)
        {
            string x = _list.Code(ref c, TC.IsDecoding ? "" : list[i]);
            if (i > 0 && CompareUtf8(known[^1], x) >= 0) throw new InvalidDataException("一覧が、小さい順ではありません。");
            known.Add(x);
        }
        _numbers.Begin(ref c, counts, kinds);
        var read = new List<string>();
        for (int i = 0; i < rows; i++) read.Add(known[_numbers.Code(ref c, TC.IsDecoding ? 0 : known.BinarySearch(v[i], Comparer<string>.Create(CompareUtf8)))]);
        return TC.IsDecoding ? [.. read] : v;
    }

    private static int CompareUtf8(string a, string b) => Encoding.UTF8.GetBytes(a).AsSpan().SequenceCompareTo(Encoding.UTF8.GetBytes(b));

    public static string[] Sample(int rows, ulong seed = 12)
    {
        var dice = new Samples.Dice(seed);
        string[] names = ["", "System.Collections", "System.Collections.Concurrent", "System.Collections.Generic", "System.Text", "System.Text.Json", "東京都", "東京都千代田区", "\uFF5E", "🍺", "Zoo"];
        return [.. Enumerable.Range(0, rows).Select(_ => names[Math.Min(dice.Next(names.Length), dice.Next(names.Length))])];
    }
}

/// <summary>0〜最大の値を、同じ出やすさで書く。最大は、けた数の書き方が変わる所を選ぶ。</summary>
public sealed class WithinContext : ContextModel<ulong[]>
{
    public static readonly ulong[] Maximums = [0, 1, 2, (1UL << 30) - 1, 1UL << 30, (1UL << 30) + 1, (1UL << 31) - 1, 1UL << 31, (1UL << 46) - 1, 1UL << 46, (1UL << 60) + 1, ulong.MaxValue - 1, ulong.MaxValue];

    public override ulong[] Code<TC>(ref TC c, ulong[] v)
    {
        var read = TC.IsDecoding ? new ulong[Maximums.Length * 6] : v;
        for (int i = 0; i < read.Length; i++) read[i] = Within(ref c, read[i], Maximums[i / 6]);
        return read;
    }

    public static ulong[] Sample(ulong seed = 13)
    {
        var dice = new Samples.Dice(seed);
        return [.. Maximums.SelectMany(max => new ulong[] { 0, max, max / 2, max - Math.Min(max, 1), max - Math.Min(max, dice.Next64() >> 40), max == ulong.MaxValue ? dice.Next64() : dice.Next64() % (max + 1) })];
    }
}
