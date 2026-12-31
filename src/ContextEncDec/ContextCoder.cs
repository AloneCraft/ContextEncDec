using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace ContextEncDec;

/// <summary>大きさと書き間違いを確かめるための入口。</summary>
public static class ContextCoder
{
    private const int LargeBuffer = 4 << 20;

    [ThreadStatic] private static ArrayBufferWriter<byte>? t_buffer;

    /// <summary>1 つの値を、独立した塊として書く。計画の番号は入らないので、保存には使わない。</summary>
    public static byte[] Encode<T>(T value, ContextModel<T> model)
    {
        ArgumentNullException.ThrowIfNull(model);
        // 使っている間は置き場から外す。Code の中で、もう一度呼ばれてもよい。
        var buffer = t_buffer ?? new ArrayBufferWriter<byte>(4096);
        t_buffer = null;
        try
        {
            buffer.ResetWrittenCount();
            Encode(ref buffer, value, model);
            return buffer.WrittenSpan.ToArray();
        }
        finally
        {
            if (buffer.Capacity <= LargeBuffer) t_buffer = buffer;
        }
    }

    internal static void Encode<T, TWriter>(ref TWriter output, T value, ContextModel<T> model) where TWriter : IBufferWriter<byte>
    {
        model.Reset();
        var encoder = new RangeEncoder<BufferSink<TWriter>>(new BufferSink<TWriter>(ref output), model.Limits);
        model.Code(ref encoder, value);
        encoder.Finish();
    }

    /// <summary><see cref="Encode{T}(T, ContextModel{T})"/> で書いた塊を読む。</summary>
    public static T Decode<T>(ReadOnlySpan<byte> input, ContextModel<T> model)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.Reset();
        var decoder = new RangeDecoder(input, model.Limits);
        T value = model.Code(ref decoder, Blank<T>());
        decoder.Finish();
        return value;
    }

    /// <summary>書いたときの大きさを測る。実際には、これに終わりの数バイトが加わる。</summary>
    /// <returns>大きさ(ビット)。</returns>
    public static double Measure<T>(T value, ContextModel<T> model)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.Reset();
        var cost = new CostCoder(model.Limits);
        model.Code(ref cost, value);
        return cost.Bits;
    }

    /// <summary>
    /// 見本から、小さい 1 通でもよく縮む出発点を作る。終わった後の <paramref name="model"/> は、結果を読み込んだ状態になる。
    /// 結果には見本の文字列がそのまま入るので、秘密の文字列は見本から除く。
    /// </summary>
    /// <param name="messages">見本。本番の 1 通と同じ単位に分けて渡す。</param>
    /// <param name="model">学習させるモデル。読む側も、同じ形のモデルを使う。</param>
    /// <param name="confidence">学習の始まりの回数(0〜31)。大きいほど、見本の出やすさを長く信じる。</param>
    /// <param name="minimumWordCount">この回数以上出た文字列を、初めから覚えておく(1 以上)。</param>
    /// <returns>ファイルに保存できるバイト列。<see cref="ContextModel.LoadPrior"/> で読み込む。</returns>
    public static byte[] Train<T>(IReadOnlyCollection<T> messages, ContextModel<T> model, int confidence = 3, int minimumWordCount = 5)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(model);
        if (confidence is < 0 or > 31) throw new ArgumentOutOfRangeException(nameof(confidence), confidence, "学習の始まりの回数は 0〜31 にしてください。");
        ArgumentOutOfRangeException.ThrowIfLessThan(minimumWordCount, 1);
        return Trainer.Run(messages, model, confidence, minimumWordCount);
    }

    /// <summary>
    /// 手書きのモデルの間違いを探す。間違いがあれば <see cref="InvalidOperationException"/> で知らせる。
    /// 試験で、作ったばかりのモデルと、既定値でない値を含む数十件以上のデータを渡して呼ぶ。
    /// </summary>
    /// <param name="value">書く値。</param>
    /// <param name="model">調べるモデル。</param>
    /// <param name="same">2 つの値が等しいかを調べる関数。</param>
    public static void Verify<T>(T value, ContextModel<T> model, Func<T, T, bool> same)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(same);
        Verifier.Run(value, model, same);
    }

    /// <summary>復号のときに <c>Code</c> へ渡す、中身が空の見本。配列なら長さ 0。結果には使われない。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T Blank<T>() => Sample<T>.Blank;

    /// <summary>T の 1 個が、参照とは別に使うメモリの大きさ(バイト)。<see cref="IContextCoder.Reserve"/> に使う。値型は 0。</summary>
    public static int ObjectBytes<T>() => Sample<T>.Bytes;

    private static class Sample<T>
    {
        public static readonly T Blank;
        public static readonly int Bytes;

        static Sample()
        {
            var type = typeof(T);
            Blank = default!;
            if (type.IsArray) Blank = (T)(object)Array.CreateInstanceFromArrayType(type, new int[type.GetArrayRank()]);
            else if (type == typeof(string)) Blank = (T)(object)"";
            else if (!type.IsValueType && !type.IsAbstract)
            {
                Blank = Create();
                // 1 回目は準備の分も確保する。2 回目以降にも、ランタイム内部の確保が混ざることがあるので、
                // 何回か測って一番小さい値を使う。
                long smallest = long.MaxValue;
                for (int i = 0; i < 3; i++)
                {
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    GC.KeepAlive(Create());
                    smallest = Math.Min(smallest, GC.GetAllocatedBytesForCurrentThread() - before);
                }
                Bytes = (int)smallest;
            }
        }

        [UnconditionalSuppressMessage("Trimming", "IL2087", Justification = "コンストラクターを呼ばずに、空の実体だけを作る。")]
        private static T Create() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    }
}
