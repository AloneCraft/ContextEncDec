using ContextEncDec.Probe;

namespace ContextEncDec.Tests;

/// <summary>手書きのモデルの間違いを、<c>Verify</c> が見つけること。</summary>
public class VerifyTests
{
    public enum Mistake
    {
        None,
        文脈に渡した値を使う, 覚える文脈に渡した値を使う, 差の基準に渡した値を使う, 覚える値に渡した値を使う,
        項目を書き忘れる, 組立てで項目を忘れる,
        文脈を戻し忘れる, 差の基準を戻し忘れる, 表の外の辞書を戻し忘れる, 復号だけで使う値を戻し忘れる,
        復号で中へ触る, ビット数に渡した値を使う, 件数に渡した値を使う,
    }

    public static TheoryData<Mistake> Mistakes => [.. Enum.GetValues<Mistake>().Skip(1)];

    /// <summary>1 か所だけ間違えたモデル。間違いがなければ、正しく動く。</summary>
    private sealed class SloppySale(Mistake mistake) : SloppySaleBase(mistake);

    private abstract class SloppySaleBase : ContextModel<Sale>
    {
        private readonly Mistake _mistake;
        private readonly IntModel _id, _price;
        private readonly SymbolModel _country, _currency;
        private readonly TextModel _item;
        private readonly NumberModel _digit;
        private readonly Kept<int> _prevId, _prevCountry;
        private readonly KeptMap<string, int> _lastPrice;
        private int _plainCountry = 3, _plainId, _reads;
        private readonly Dictionary<string, int> _plainPrice = [];

        protected SloppySaleBase(Mistake mistake)
        {
            _mistake = mistake;
            _id = Integer(); _price = Integer(2); _country = Symbols(3, 4); _currency = Symbols(3, 3); _item = Text(); _digit = Number(NumberStyle.Even);
            _prevId = Keep(0); _prevCountry = Keep(3); _lastPrice = KeepMap<string, int>();
        }

        public override Sale Code<TC>(ref TC c, Sale v)
        {
            bool Is(Mistake m) => _mistake == m;
            if (Is(Mistake.復号で中へ触る) && v.Item.Length > 1000) return v;

            int baseId = Is(Mistake.差の基準を戻し忘れる) ? _plainId : _prevId.Value;
            int id = baseId + (int)_id.CodeSigned(ref c, v.Id - baseId);
            var country = (Country)_country.Code(ref c, (int)v.Country, Is(Mistake.文脈を戻し忘れる) ? _plainCountry : _prevCountry.Value);
            var currency = (Currency)_currency.Code(ref c, (int)v.Currency, (int)(Is(Mistake.文脈に渡した値を使う) ? v.Country : country));
            string item = _item.Code(ref c, v.Item);
            bool known = Is(Mistake.表の外の辞書を戻し忘れる) ? _plainPrice.TryGetValue(item, out int last) : _lastPrice.TryGet(item, out last);
            int price = Is(Mistake.項目を書き忘れる) ? v.Price : last + (int)_price.CodeSigned(ref c, v.Price - last, known ? 1 : 0);
            if (Is(Mistake.ビット数に渡した値を使う)) c.Raw(0, 1 + (int)v.Country);
            if (Is(Mistake.件数に渡した値を使う)) _digit.Code(ref c, 0, 2 + (int)v.Country);
            if (Is(Mistake.復号だけで使う値を戻し忘れる) && TC.IsDecoding && ++_reads > 150) price++;

            _prevId.Value = Is(Mistake.差の基準に渡した値を使う) ? v.Id : id;
            _prevCountry.Value = (int)(Is(Mistake.覚える文脈に渡した値を使う) ? v.Country : country);
            _lastPrice.Set(item, Is(Mistake.覚える値に渡した値を使う) ? v.Price : price);
            _plainCountry = (int)country; _plainId = id; _plainPrice[item] = price;
            return TC.IsDecoding ? new Sale { Id = id, Country = country, Currency = Is(Mistake.組立てで項目を忘れる) ? default : currency, Item = item, Price = price } : v;
        }
    }

    [Theory]
    [MemberData(nameof(Mistakes))]
    public void 間違えたモデルを必ず見つける(Mistake mistake)
    {
        for (ulong seed = 1; seed <= 100; seed++)
        {
            var sales = Samples.Sales(100, seed);
            Assert.Throws<InvalidOperationException>(() => ContextCoder.Verify(sales, new ListContext<Sale>(new SloppySale(mistake)), Same));

            // 同じ値で先に使ってあっても見つける。戻し忘れた値が、1 回目から同じになるためである。
            var used = new ListContext<Sale>(new SloppySale(mistake));
            ContextCoder.Encode(sales, used);
            Assert.Throws<InvalidOperationException>(() => ContextCoder.Verify(sales, used, Same));
        }
    }

    [Fact]
    public void 正しいモデルは合格する()
    {
        for (ulong seed = 1; seed <= 100; seed++)
        {
            var model = new ListContext<Sale>(new SloppySale(Mistake.None));
            ContextCoder.Verify(Samples.Sales(100, seed), model, Same);
            ContextCoder.Verify(Samples.Sales((int)seed % 4, seed), model, Same);
        }
    }

    [Theory]
    [InlineData(Mistake.文脈に渡した値を使う, "回目に使う表が違います")]
    [InlineData(Mistake.差の基準を戻し忘れる, "続けて 2 回書くと、結果が変わります")]
    [InlineData(Mistake.項目を書き忘れる, "読み戻した値が元と違います")]
    [InlineData(Mistake.復号で中へ触る, "v のメンバーの中へ触っています")]
    [InlineData(Mistake.ビット数に渡した値を使う, "番目の書き方")]
    [InlineData(Mistake.件数に渡した値を使う, "番目の書き方")]
    public void 間違いの種類を知らせる(Mistake mistake, string message)
    {
        var model = new ListContext<Sale>(new SloppySale(mistake));
        var error = Assert.Throws<InvalidOperationException>(() => ContextCoder.Verify(Samples.Sales(100), model, Same));
        Assert.Contains(message, error.Message);
    }

    [Fact]
    public void 使う表の回数は1から数える()
    {
        // 1 件目の、件数(1 回)、番号(けた数 1 回と上位 1 回)、国(1 回)の次が通貨。
        List<Sale> sales = [new Sale { Id = 5, Country = Country.DE, Currency = Currency.EUR, Item = "a", Price = 3 }];
        var error = Assert.Throws<InvalidOperationException>(() => ContextCoder.Verify(sales, new ListContext<Sale>(new SloppySale(Mistake.文脈に渡した値を使う)), Same));
        Assert.StartsWith("符号化と復号で、5 回目に使う表が違います。文脈は Code が返した値だけで決めてください。", error.Message);
    }

    [Fact]
    public void 検査の後もモデルは普通に使える()
    {
        var sales = Samples.Sales(50);
        byte[] expected = ContextCoder.Encode(sales, new ListContext<Sale, SaleContext>());
        var model = new ListContext<Sale, SaleContext>();
        ContextCoder.Verify(sales, model, Same);
        Assert.Equal(expected, ContextCoder.Encode(sales, model));
        Assert.Throws<InvalidOperationException>(() => ContextCoder.Verify(sales, model, (_, _) => false));
        Assert.Equal(expected, ContextCoder.Encode(sales, model));
        // 値がモデルの範囲外なら、書くときの例外がそのまま出る。
        Assert.Throws<ArgumentOutOfRangeException>(() => ContextCoder.Verify([new Sale { Country = (Country)9 }], model, Same));
        Assert.Equal(expected, ContextCoder.Encode(sales, model));
    }

    private static bool Same(List<Sale> a, List<Sale> b) => a.SequenceEqual(b);
}
