using System.Runtime.CompilerServices;
using ApexPack;

namespace ContextEncDec;

/// <summary>復号器と ApexPack の守りを一緒に持ち、確保の前と入れ子の前に、両方の上限を確かめる。</summary>
internal ref struct GuardedDecoder<TGuard>(RangeDecoder inner, TGuard guard) : IContextCoder where TGuard : ISecurityGuard, allows ref struct
{
    public RangeDecoder Inner = inner;
    public TGuard Guard = guard;

    public static bool IsDecoding => true;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Bit(int bit, ref BitModel m) => Inner.Bit(bit, ref m);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Symbol(int symbol, ref Cdf16 m) => Inner.Symbol(symbol, ref m);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint Raw(uint value, int bits) => Inner.Raw(value, bits);

    public uint Uniform(uint value, uint n) => Inner.Uniform(value, n);

    public int Counted(int value, CountTable table) => Inner.Counted(value, table);

    public void Reserve(long count, int bytesPerItem)
    {
        Inner.Reserve(count, bytesPerItem);
        Guard.AddElements((int)Math.Min(count, int.MaxValue));
    }

    public void ReserveBytes(long bytes) => Inner.ReserveBytes(bytes);        // 文字列のバイト数は、要素の数に数えない

    public void Enter()
    {
        Inner.Enter();
        Guard.EnterDepth();
    }

    public void Exit()
    {
        Inner.Exit();
        Guard.ExitDepth();
    }
}
