namespace ContextEncDec.Archiver.Windows;

/// <summary>時間のかかる仕事。進み具合の窓を出し、結果か失敗を知らせる。</summary>
internal static class Jobs
{
    /// <returns>できた書庫。中止か失敗なら null。</returns>
    public static string? Pack(IWin32Window? owner, IReadOnlyList<string> sources)
    {
        List<string> links = [];
        string? made = Run(owner, "圧縮", (progress, cancel) =>
        {
            string target = Names.ForArchive(sources);
            links = Archive.Pack(target, sources, progress, cancel);
            return target;
        });
        if (made != null && links.Count > 0)
            Messages.Info(owner, $"リンク {links.Count:N0} 個は入れませんでした。", string.Join('\n', links.Take(10)) + (links.Count > 10 ? "\n…" : ""));
        return made;
    }

    /// <returns>できたファイルかフォルダー。中止か失敗なら null。</returns>
    public static string? Unpack(IWin32Window? owner, string archive) =>
        Run(owner, "展開", (progress, cancel) => Archive.UnpackInto(archive, Path.GetDirectoryName(Path.GetFullPath(archive))!, progress, cancel));

    public static string? Run(IWin32Window? owner, string title, Func<IProgress<ArchiveProgress>, CancellationToken, string> work)
    {
        using var form = new ProgressForm(title, work);
        if (owner == null) { form.ShowInTaskbar = true; form.StartPosition = FormStartPosition.CenterScreen; }
        form.ShowDialog(owner);
        if (form.Failure is { } e)
        {
            if (!Messages.IsExpected(e)) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(e);
            Messages.Error(owner, $"{title}できませんでした。", e.Message);
        }
        return form.Result;
    }
}

internal sealed class ProgressForm : Form
{
    private readonly Label _text = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
    private readonly ProgressBar _bar = new() { Dock = DockStyle.Fill, Maximum = 1000 };
    private readonly Button _stop = new() { Text = "中止", AutoSize = true, Anchor = AnchorStyles.Right };
    private readonly CancellationTokenSource _cancel = new();
    private readonly Func<IProgress<ArchiveProgress>, CancellationToken, string> _work;
    private bool _finished;

    public string? Result { get; private set; }
    public Exception? Failure { get; private set; }

    public ProgressForm(string title, Func<IProgress<ArchiveProgress>, CancellationToken, string> work)
    {
        _work = work;
        Text = title + " - Context Archiver";
        Font = SystemFonts.MessageBoxFont!;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        (MaximizeBox, MinimizeBox) = (false, true);
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        Icon = MainForm.AppIcon;
        ClientSize = new Size(420, 130);
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 1, RowCount = 3 };
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.Controls.Add(_text);
        table.Controls.Add(_bar);
        table.Controls.Add(_stop);
        Controls.Add(table);
        CancelButton = _stop;
        _stop.Click += (_, _) => Stop();
    }

    private void Stop()
    {
        _cancel.Cancel();
        _stop.Enabled = false;
        _text.Text = "中止しています";
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        var progress = new Progress<ArchiveProgress>(p =>
        {
            if (_cancel.IsCancellationRequested) return;
            _text.Text = $"{p.Text}({p.Ratio:P0})";
            _bar.Value = (int)(p.Ratio * 1000);
        });
        try { Result = await Task.Run(() => _work(progress, _cancel.Token)); }
        catch (OperationCanceledException) { }
        catch (Exception x) { Failure = x; }
        _finished = true;
        Close();
    }

    /// <summary>閉じるボタンは中止と同じ。片付けが終わってから閉じる。</summary>
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (_finished) return;
        e.Cancel = true;
        if (_stop.Enabled) Stop();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _cancel.Dispose();
        base.Dispose(disposing);
    }
}
