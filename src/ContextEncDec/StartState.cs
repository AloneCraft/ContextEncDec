namespace ContextEncDec;

/// <summary>
/// 1 通の始まりの状態。モデル 1 つ分の確率表と固定の文字列で、<c>Child</c> で登録したモデルの分も同じ順に持つ。
/// 事前学習のファイルの中身にあたる。モデルへ渡した後は書き換えない。
/// </summary>
internal sealed class StartState(Cdf16[] symbols, BitModel[] bits, string[][] words, StartState[] children)
{
    public Cdf16[] Symbols { get; } = symbols;
    public BitModel[] Bits { get; } = bits;

    /// <summary>文字列の項目ごとの、固定の文字列。</summary>
    public string[][] Words { get; } = words;

    public StartState[] Children { get; } = children;

    /// <summary>この状態から書き始めてよい。false なら、使う前に <c>Prior</c> の読込みから始める。</summary>
    public bool Ready { get; init; } = true;
}
