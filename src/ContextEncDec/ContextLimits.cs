namespace ContextEncDec;

/// <summary>壊れた入力や、悪意のある入力に備える上限。</summary>
/// <param name="maxDecodedBytes">1 通で申告できる大きさの合計。0 なら既定の 256 MiB。</param>
/// <param name="maxDepth">入れ子の深さ。0 なら既定の 64。</param>
public readonly struct ContextLimits(long maxDecodedBytes, int maxDepth)
{
    private const long DefaultDecodedBytes = 256L << 20;
    private const int DefaultDepth = 64;

    private readonly long _maxDecodedBytes = maxDecodedBytes >= 0 ? maxDecodedBytes : throw new ArgumentOutOfRangeException(nameof(maxDecodedBytes));
    private readonly int _maxDepth = maxDepth >= 0 ? maxDepth : throw new ArgumentOutOfRangeException(nameof(maxDepth));

    /// <summary>1 通で申告できる大きさの合計(バイト)。</summary>
    internal long MaxDecodedBytes => _maxDecodedBytes > 0 ? _maxDecodedBytes : DefaultDecodedBytes;

    /// <summary>入れ子の深さの上限。</summary>
    internal int MaxDepth => _maxDepth > 0 ? _maxDepth : DefaultDepth;
}
