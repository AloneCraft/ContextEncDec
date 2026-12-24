namespace ContextEncDec;

/// <summary>符号化器の書込み先。前から順に足すだけで、書き終えたバイトには戻らない。</summary>
public interface IWordSink
{
    /// <summary>32 ビットを、上位のバイトから順に書く。</summary>
    /// <param name="word">書く数値。</param>
    void WriteWord(uint word);

    /// <summary>塊の最後のバイトを書く。1 つの塊で 1 回だけ、最後に呼ばれる。</summary>
    /// <param name="topBytes">書くバイトを上位に詰めた数値。</param>
    /// <param name="count">上位から書くバイト数(1〜5)。</param>
    void WriteTail(ulong topBytes, int count);
}
