namespace ContextEncDec.Archiver.Windows;

internal static class Program
{
    /// <summary>
    /// 引数なし: 空の画面。書庫: 一覧画面。--pack と --unpack: エクスプローラーの右クリックから。
    /// --register と --unregister: 右クリックへの登録と解除(--quiet で、結果を画面に出さない)。
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.SetColorMode(SystemColorMode.System);
        bool quiet = args.Contains("--quiet");
        args = [.. args.Where(a => a != "--quiet")];
        try
        {
            switch (args)
            {
                case []:
                    Application.Run(new MainForm(null));
                    return 0;
                case ["--pack", .. { Length: > 0 } paths]:
                    return Gather.All(paths) is { } all ? Jobs.Pack(null, all) != null ? 0 : 1 : 0;
                case ["--unpack", var archive]:
                    return Jobs.Unpack(null, archive) != null ? 0 : 1;
                case ["--register"]:
                    Installer.Install();
                    if (!quiet) Messages.Info(null, "エクスプローラーに登録しました。", Installer.HowToFind);
                    return 0;
                case ["--unregister"]:
                    if (!quiet && !Messages.Ask(null, "Context Archiver を取り除きますか?", "右クリックの項目と、.ced の関連付けを消します。作った書庫は消えません。", "取り除く")) return 1;
                    Installer.Uninstall();
                    if (!quiet) Messages.Info(null, "取り除きました。", $"プログラムの入ったフォルダーは、手で消してください。\n{Installer.Folder}");
                    return 0;
                case [var file] when !file.StartsWith("--"):
                    Application.Run(new MainForm(file));
                    return 0;
                default:
                    if (!quiet) Messages.Error(null, "起動のしかたが正しくありません。", string.Join(' ', args));
                    return 2;
            }
        }
        catch (Exception e) when (Messages.IsExpected(e))
        {
            if (!quiet) Messages.Error(null, "できませんでした。", e.Message);
            return 1;
        }
    }
}
