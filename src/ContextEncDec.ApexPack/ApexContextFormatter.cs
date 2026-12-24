using System.Runtime.InteropServices;
using ApexPack;
using ApexPack.Buffers;

namespace ContextEncDec;

/// <summary>
/// 値を <c>[計画番号 1 バイト][塊]</c> の形で書く、ApexPack の整形器(仕様書 8.2 節)。null は番号 0 で書く。
/// メンバーに <c>[Formatter(typeof(ApexContextFormatter&lt;T, TModel&gt;))]</c> と付ける。
/// </summary>
/// <typeparam name="T">縮める型。</typeparam>
/// <typeparam name="TModel">文脈の書き方。スレッドごとに 1 個を作って使い回す。</typeparam>
public readonly struct ApexContextFormatter<T, TModel> : IFormatter<T> where TModel : ContextModel<T>, new()
{
    /// <inheritdoc/>
    public static void Write<TWriter, TTracker>(ref TWriter writer, scoped in T value, ref TTracker tracker)
        where TWriter : struct, IPackBufferWriter, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
    {
        if (value is null) { writer.GetSpanRef(1) = 0; return; }
        var cache = ModelCache<T, TModel>.Rent();
        try
        {
            var model = cache.Model;
            model.Reset();                                               // 使えないモデルなら、1 バイトも書かずに例外にする
            writer.GetSpanRef(1) = model.Plan;
            // 書込み器は、借りた配列を持つ構造体。返してもらわないと、同じ配列が 2 回返却され、無関係な 2 か所が共有してしまう。
            var encoder = new RangeEncoder<ApexSink<TWriter>>(new(writer), model.Limits);
            try
            {
                model.Code(ref encoder, value);
                encoder.Finish();
            }
            finally { writer = encoder.Sink.Writer; }
        }
        finally { cache.Return(); }
    }

    /// <inheritdoc/>
    public static T Read<TReader, TTracker, TGuard>(ref TReader reader, ref TTracker tracker, ref TGuard guard)
        where TReader : struct, IPackBufferReader, allows ref struct
        where TTracker : IReferenceTracker, allows ref struct
        where TGuard : ISecurityGuard, allows ref struct
    {
        byte plan = reader.GetSpanRef(1);
        if (plan == 0) return ModelCache<T, TModel>.Null()!;
        var cache = ModelCache<T, TModel>.Rent();
        try
        {
            var model = cache.Select(plan);
            model.Reset();
            // 塊には長さがない。写しで残りの全部をのぞき、使った分だけ本物を進める。
            var ahead = reader;
            int left = ahead.Remaining;
            var source = MemoryMarshal.CreateReadOnlySpan(in ahead.GetSpanRef(left), left);
            var decoder = new GuardedDecoder<TGuard>(new RangeDecoder(source, model.Limits), guard);
            T value;
            try { value = model.Code(ref decoder, ContextCoder.Blank<T>()); }
            finally { guard = decoder.Guard; }
            reader.GetSpanRef((int)decoder.Inner.Finish());
            return value;
        }
        finally { cache.Return(); }
    }
}
