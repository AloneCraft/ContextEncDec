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
                // 1 回目は準備の分も確保するので、2 回目を測る。
                long before = GC.GetAllocatedBytesForCurrentThread();
                GC.KeepAlive(Create());
                Bytes = (int)(GC.GetAllocatedBytesForCurrentThread() - before);
            }
        }

        [UnconditionalSuppressMessage("Trimming", "IL2087", Justification = "コンストラクターを呼ばずに、空の実体だけを作る。")]
        private static T Create() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    }
}
