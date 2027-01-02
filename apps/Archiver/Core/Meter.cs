using System.Runtime.ExceptionServices;

namespace ContextEncDec.Archiver;

/// <summary>進み具合。割合は 0〜1。</summary>
public readonly record struct ArchiveProgress(double Ratio, string Text);

/// <summary>いくつものスレッドから進み具合を足し、中止の合図も確かめる。</summary>
internal sealed class Meter(IProgress<ArchiveProgress>? progress, CancellationToken cancel)
{
    private long _total = 1, _done, _told;

    public CancellationToken Cancel => cancel;
    public string Text { get; set; } = "";

    public void Start(long total) { _total = Math.Max(1, total); _done = 0; _told = 0; progress?.Report(new(0, Text)); }

    private volatile bool _stopped;

    /// <summary>失敗したとき、まだ動いているほかのスレッドも止める。</summary>
    public void Stop() => _stopped = true;

    public void Add(long count)
    {
        cancel.ThrowIfCancellationRequested();
        if (_stopped) throw new OperationCanceledException();
        long done = Interlocked.Add(ref _done, count), now = Environment.TickCount64, told = Interlocked.Read(ref _told);
        if (progress == null || now - told < 50 || Interlocked.CompareExchange(ref _told, now, told) != told) return;
        progress.Report(new(Math.Min(1, (double)done / _total), Text));
    }

    /// <summary>同時に行う。例外は、包まずに最初の 1 つを投げる。</summary>
    public static void Parallel(int count, int workers, Action<int> work)
    {
        try { System.Threading.Tasks.Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = workers }, work); }
        catch (AggregateException e)
        {
            var all = e.Flatten().InnerExceptions;
            ExceptionDispatchInfo.Throw(all.FirstOrDefault(x => x is OperationCanceledException) ?? all[0]);
        }
    }
}
