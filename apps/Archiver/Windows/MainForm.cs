using System.Diagnostics;

namespace ContextEncDec.Archiver.Windows;

/// <summary>書庫の中を、フォルダーのようにたどる画面。</summary>
internal sealed class MainForm : Form
{
    private static readonly HashSet<string> s_programs = new(StringComparer.OrdinalIgnoreCase)
        { ".exe", ".com", ".scr", ".bat", ".cmd", ".ps1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".msi", ".msp", ".lnk", ".url", ".reg", ".hta", ".cpl", ".jar", ".appref-ms" };

    public static Icon AppIcon { get; } = Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? SystemIcons.Application;

    private readonly Button _up = MakeButton("上へ"), _open = MakeButton("開く..."), _pack = MakeButton("圧縮..."), _all = MakeButton("すべて展開"), _some = MakeButton("選んだものを取り出す..."), _register = MakeButton("");
    private readonly TextBox _place = new() { ReadOnly = true, Dock = DockStyle.Fill, TabStop = false, AccessibleName = "今のフォルダー" };
    private readonly ListView _list = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, VirtualMode = true, HideSelection = false, AccessibleName = "書庫の中身" };
    private readonly Label _hint = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Text = "書庫 (.ced) をここに落とすと中を見られます。\nほかのファイルやフォルダーを落とすと圧縮します。" };
    private readonly Label _status = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoSize = true, Padding = new Padding(8, 5, 8, 5) };
    private readonly ImageList _icons = new() { ColorDepth = ColorDepth.Depth32Bit };
    private readonly string _temporary = Path.Combine(Path.GetTempPath(), "ContextArchiver-" + Guid.NewGuid().ToString("N"));

    private string? _archive;
    private Index? _index;
    private List<Item> _items = [];
    private string _folder = "";
    private int _sort;
    private bool _descending;

    public MainForm(string? archive)
    {
        Text = "Context Archiver";
        Icon = AppIcon;
        Font = SystemFonts.MessageBoxFont!;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(820, 520);
        MinimumSize = new Size(560, 320);
        StartPosition = FormStartPosition.CenterScreen;
        AllowDrop = KeyPreview = true;

        _list.Columns.Add("名前", 420);
        _list.Columns.Add("大きさ", 130, HorizontalAlignment.Right);
        _list.Columns.Add("更新日時", 160);
        _list.SmallImageList = _icons;
        _list.RetrieveVirtualItem += (_, e) => e.Item = Row(_items[e.ItemIndex]);
        _list.SelectedIndexChanged += (_, _) => ShowState();
        _list.VirtualItemsSelectionRangeChanged += (_, _) => ShowState();
        _list.ItemActivate += (_, _) => Activate(Selected().FirstOrDefault());
        _list.ColumnClick += (_, e) => { _descending = _sort == e.Column && !_descending; _sort = e.Column; Fill(); };

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(5, 5, 5, 0) };
        buttons.Controls.AddRange([_open, _pack, _all, _some, _register]);
        var place = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Padding = new Padding(5, 0, 5, 3) };
        place.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        place.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _place.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _place.Dock = DockStyle.None;
        place.Controls.Add(_up);
        place.Controls.Add(_place);
        var body = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        body.Controls.Add(_list);
        body.Controls.Add(_hint);
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.Controls.Add(buttons);
        table.Controls.Add(place);
        table.Controls.Add(body);
        table.Controls.Add(_status);
        Controls.Add(table);

        _up.Click += (_, _) => Go(FolderView.Parent(_folder));
        _open.Click += (_, _) => Choose();
        _pack.Click += (_, _) => ChoosePack();
        _all.Click += (_, _) => { if (_archive != null && Jobs.Unpack(this, _archive) is { } made) Reveal(made); };
        _some.Click += (_, _) => TakeSelected();
        _register.Click += (_, _) => ToggleRegister();
        ShowState();
        if (archive != null) Shown += (_, _) => Open(archive);
    }

    private static Button MakeButton(string text) => new() { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(6, 2, 6, 2) };

    // ---- 書庫を開く、たどる ----

    private void Open(string archive) => Try("書庫を開けませんでした。", () =>
    {
        var index = Archive.List(archive);
        (_archive, _index) = (Path.GetFullPath(archive), index);
        Text = Path.GetFileName(archive) + " - Context Archiver";
        Go("");
        _list.Focus();
    });

    private void Go(string folder)
    {
        if (_index == null) return;
        string from = _folder;
        _folder = folder;
        _items = FolderView.Items(_index.Entries, folder);
        Fill();
        // 上へ戻ったときは、今までいたフォルダーを選んでおく。
        int at = Math.Max(0, _items.FindIndex(x => x.Path == from));
        if (_items.Count > 0) { _list.SelectedIndices.Add(at); _list.FocusedItem = _list.Items[at]; _list.EnsureVisible(at); }
        ShowState();
    }

    private void Fill()
    {
        Comparison<Item> by = _sort switch { 1 => (a, b) => a.Size.CompareTo(b.Size), 2 => (a, b) => a.Modified.CompareTo(b.Modified), _ => (a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase) };
        _items.Sort((a, b) => a.IsFolder != b.IsFolder ? (a.IsFolder ? -1 : 1) : _descending ? by(b, a) : by(a, b));
        _list.SelectedIndices.Clear();
        _list.VirtualListSize = _items.Count;
        _list.Invalidate();
        ShowState();
    }

    private ListViewItem Row(Item item)
    {
        string key = item.IsFolder ? "/" : Path.GetExtension(item.Name).ToLowerInvariant();
        if (!_icons.Images.ContainsKey(key)) _icons.Images.Add(key, ShellIcon.Get(key));
        var time = new DateTime(Math.Clamp(item.Modified, 0, 315_537_897_599) * 10_000_000, DateTimeKind.Utc).ToLocalTime();
        return new ListViewItem([item.Name, Bytes(item.Size), time.ToString("yyyy/MM/dd HH:mm")]) { ImageKey = key };
    }

    private static string Bytes(long n) => n < 1000 ? $"{n} バイト" : n < 1_024_000 ? $"{n / 1024.0:N1} KB" : n < 1_048_576_000 ? $"{n / 1048576.0:N1} MB" : $"{n / 1073741824.0:N2} GB";

    private List<Item> Selected() => [.. _list.SelectedIndices.Cast<int>().Where(i => i < _items.Count).Select(i => _items[i])];

    private void ShowState()
    {
        bool open = _index != null;
        _list.Visible = open;
        _hint.Visible = !open;
        _up.Enabled = _folder.Length > 0;
        _all.Enabled = open;
        _some.Enabled = _list.SelectedIndices.Count > 0;
        _place.Text = open ? "/" + _folder : "";
        _register.Text = Installer.IsInstalled ? "右クリックから外す" : "右クリックに登録";
        if (!open) { _status.Text = "書庫を開いていません"; return; }
        long size = _index!.Blocks.Sum(b => (long)b.Size), packed = _index.Blocks.Sum(b => (long)b.Packed);
        string ratio = size > 0 ? $"(元の {(double)packed / size:P0})" : "";
        int chosen = _list.SelectedIndices.Count;
        _status.Text = $"ファイル {_index.Entries.Count(e => !e.Path.EndsWith('/')):N0} 個、{Bytes(size)} → {Bytes(packed)}{ratio}" + (chosen > 0 ? $"    {chosen:N0} 個を選択中" : "");
    }

    // ---- 取り出す、作る ----

    private void Activate(Item? item)
    {
        if (item == null) return;
        if (item.IsFolder) { Go(item.Path); return; }
        if (s_programs.Contains(Path.GetExtension(item.Name)) && !Messages.Ask(this, $"{item.Name} を実行しますか?", "プログラムです。作った人を信頼できるときだけ実行してください。", "実行する")) return;
        string to = Path.Combine(_temporary, Guid.NewGuid().ToString("N"));
        string? file = Jobs.Run(this, "展開", (progress, cancel) =>
        {
            Archive.Unpack(_archive!, to, e => e.Path == item.Path, progress, cancel);
            return Path.Combine(to, item.Path.Replace('/', '\\'));
        });
        if (file != null) Try("ファイルを開けませんでした。", () => Process.Start(new ProcessStartInfo(file) { UseShellExecute = true })?.Dispose());
    }

    private void TakeSelected()
    {
        var chosen = Selected();
        if (chosen.Count == 0) return;
        using var dialog = new FolderBrowserDialog { Description = "取り出す先のフォルダー", UseDescriptionForTitle = true, InitialDirectory = Path.GetDirectoryName(_archive)! };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        string? made = Jobs.Run(this, "展開", (progress, cancel) =>
        {
            // 途中で失敗しても半端に残らないよう、隣の作業フォルダーにそろえてから移す。今のフォルダーより上の階層は付けない。
            string work = Path.Combine(dialog.SelectedPath, $".{Guid.NewGuid():N}.work"), last = "";
            string[] paths = [.. chosen.Select(x => x.Path)];
            try
            {
                Archive.Unpack(_archive!, work, e => FolderView.Contains(paths, e.Path), progress, cancel);
                foreach (var item in chosen)
                {
                    string from = Path.Combine(work, item.Path.TrimEnd('/').Replace('/', '\\'));
                    last = Names.Unused(Path.Combine(dialog.SelectedPath, item.Name), item.IsFolder);
                    if (item.IsFolder) Directory.Move(from, last); else File.Move(from, last);
                }
                return last;
            }
            finally { if (Directory.Exists(work)) Directory.Delete(work, true); }
        });
        if (made != null) Reveal(made);
    }

    private void Choose()
    {
        using var dialog = new OpenFileDialog { Filter = "Context Archiver 書庫 (*.ced)|*.ced|すべてのファイル|*.*" };
        if (dialog.ShowDialog(this) == DialogResult.OK) Open(dialog.FileName);
    }

    private void ChoosePack()
    {
        using var dialog = new FolderBrowserDialog { Description = "圧縮するフォルダー", UseDescriptionForTitle = true, Multiselect = true };
        if (dialog.ShowDialog(this) == DialogResult.OK) Pack(dialog.SelectedPaths);
    }

    private void Pack(string[] paths) { if (Jobs.Pack(this, paths) is { } made) Open(made); }

    private static void Reveal(string path)
    {
        try { Process.Start("explorer.exe", $"/select,\"{path}\"")?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { }         // 取り出しは終わっているので、見せられなくても困らない
    }

    private void ToggleRegister() => Try("登録を変えられませんでした。", () =>
    {
        if (Installer.IsInstalled) Installer.Uninstall();
        else { Installer.Install(); Messages.Info(this, "エクスプローラーに登録しました。", Installer.HowToFind); }
        ShowState();
    });

    private void Try(string head, Action work)
    {
        try { work(); }
        catch (Exception e) when (Messages.IsExpected(e)) { Messages.Error(this, head, e.Message); }
    }

    // ---- キー、落とす、片付け ----

    protected override bool ProcessCmdKey(ref Message msg, Keys key)
    {
        switch (key)
        {
            case Keys.Back or (Keys.Alt | Keys.Up) when _folder.Length > 0: Go(FolderView.Parent(_folder)); return true;
            case Keys.Control | Keys.O: Choose(); return true;
            case Keys.Control | Keys.A when _index != null:
                for (int i = 0; i < _items.Count; i++) _list.SelectedIndices.Add(i);
                return true;
            default: return base.ProcessCmdKey(ref msg, key);
        }
    }

    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy;
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        base.OnDragDrop(e);
        if (e.Data?.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } paths) return;
        // 落とした側のエクスプローラーを待たせないよう、いったん戻ってから始める。
        BeginInvoke(() =>
        {
            base.Activate();
            if (paths is [var one] && Path.GetExtension(one).Equals(".ced", StringComparison.OrdinalIgnoreCase)) Open(one); else Pack(paths);
        });
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);
        try { if (Directory.Exists(_temporary)) Directory.Delete(_temporary, true); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }     // まだ開いているファイルは、Windows の一時フォルダーの掃除に任せる
    }
}
