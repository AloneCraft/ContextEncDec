using System.Buffers;
using MemoryPack;

namespace ContextEncDec;

/// <summary>値を <c>[計画番号 1 バイト][塊]</c> の形で書く、MemoryPack の整形器(仕様書 8.2 節)。null は番号 0 で書く。</summary>
/// <typeparam name="T">縮める型。</typeparam>
/// <typeparam name="TModel">文脈の書き方。スレッドごとに 1 個を作って使い回す。</typeparam>
public readonly struct MemoryPackContextFormatter<T, TModel> : IMemoryPackFormatter<T> where TModel : ContextModel<T>, new()
{
    /// <inheritdoc/>
    public void Serialize<TBufferWriter>(ref MemoryPackWriter<TBufferWriter> writer, scoped ref T? value) where TBufferWriter : IBufferWriter<byte>
    {
        if (value is null) { writer.WriteUnmanaged((byte)0); return; }
        var cache = ModelCache<T, TModel>.Rent();
        try
        {
            var model = cache.Model;
            model.Reset();                                               // 使えないモデルなら、1 バイトも書かずに例外にする
            writer.WriteUnmanaged(model.Plan);
            // 参照構造体を指す参照は持てないので、書込み器を預け、例外のときも必ず返してもらう。
            var encoder = new RangeEncoder<MemoryPackSink<TBufferWriter>>(new(writer), model.Limits);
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
    public void Deserialize(ref MemoryPackReader reader, scoped ref T? value)
    {
        byte plan = reader.ReadUnmanaged<byte>();
        if (plan == 0) { value = ModelCache<T, TModel>.Null(); return; }
        var cache = ModelCache<T, TModel>.Rent();
        try
        {
            var model = cache.Select(plan);
            model.Reset();
            // 塊には長さがない。残りの全部をのぞき、使った分だけ進める。
            reader.GetRemainingSource(out var span, out var sequence);
            var decoder = sequence.IsEmpty ? new RangeDecoder(span, model.Limits) : new RangeDecoder(sequence, model.Limits);
            T result = model.Code(ref decoder, ContextCoder.Blank<T>());
            reader.Advance(checked((int)decoder.Finish()));
            value = result;
        }
        finally { cache.Return(); }
    }
}

/// <summary>
/// 値を文脈つきで縮めるメンバーに付ける。一覧のメンバーに付けると効く。
/// 参照を含まない <c>struct</c> のメンバーでは、MemoryPack が属性を無視するので、クラスのメンバーに付ける。
/// </summary>
/// <typeparam name="T">メンバーの型。</typeparam>
/// <typeparam name="TModel">文脈の書き方。</typeparam>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
public sealed class ContextPackAttribute<T, TModel> : MemoryPackCustomFormatterAttribute<MemoryPackContextFormatter<T, TModel>, T> where TModel : ContextModel<T>, new()
{
    /// <inheritdoc/>
    public override MemoryPackContextFormatter<T, TModel> GetFormatter() => default;
}
