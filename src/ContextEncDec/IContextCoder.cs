namespace ContextEncDec;

/// <summary>
/// 符号化器と復号器に共通の約束。
/// 符号化のときは、渡した値を書いてそのまま返す。復号のときは、渡した値を無視して、読んだ値を返す。
/// </summary>
/// <remarks>
/// 範囲外の値や表は、書くときは引数の例外、読むときは <see cref="InvalidDataException"/> にする。
/// </remarks>
public interface IContextCoder
{
    /// <summary>復号なら true。型ごとの定数なので、使わない側の処理は機械語に残らない。</summary>
    static abstract bool IsDecoding { get; }

    /// <summary>0 か 1 を書き、表に学習させる。</summary>
    int Bit(int bit, ref BitModel m);

    /// <summary>0〜15 の記号を書き、表に学習させる。</summary>
    int Symbol(int symbol, ref Cdf16 m);

    /// <summary>下位 <paramref name="bits"/> ビットをそのまま書く。0〜32 ビット。</summary>
    uint Raw(uint value, int bits);

    /// <summary>0〜<paramref name="n"/>−1 の値を、どれも同じ出やすさで書く。n は 1〜2^31−1。1 なら何も書かない。</summary>
    uint Uniform(uint value, uint n);

    /// <summary>回数に比例した幅で書く。表は更新しない。</summary>
    int Counted(int value, CountTable table);

    /// <summary>確保の前に、要素の数と 1 件の大きさを申告する。復号のときだけ数え、合計が上限を超えたら例外にする。</summary>
    void Reserve(long count, int bytesPerItem);

    /// <summary>確保の前に、大きさだけを申告する(文字列など)。</summary>
    void ReserveBytes(long bytes);

    /// <summary>入れ子に入る。深すぎれば例外にする。</summary>
    void Enter();

    /// <summary>入れ子から出る。</summary>
    void Exit();
}
