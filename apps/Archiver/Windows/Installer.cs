using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace ContextEncDec.Archiver.Windows;

/// <summary>今のユーザーだけに登録する。管理者の権限は要らない。</summary>
internal static partial class Installer
{
    private const string Classes = @"Software\Classes", Type = "ContextArchiver.Archive", Verb = "ContextArchiver.Pack";
    private const string Programs = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ContextArchiver";

    public const string HowToFind = "ファイルやフォルダーを右クリックすると「圧縮 (.ced)」が、書庫では「ここに展開」が使えます。\nWindows 11 では「その他のオプションを確認」の中にあります(Shift を押しながら右クリックすると、すぐ出ます)。";

    public static string Folder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ContextArchiver");

    private static string Installed => Path.Combine(Folder, "ContextArchiver.exe");

    public static bool IsInstalled
    {
        get { using var key = Registry.CurrentUser.OpenSubKey($@"{Classes}\{Type}\shell\open\command"); return key != null; }
    }

    private static string Version => Application.ProductVersion.Split('+')[0];

    /// <summary>右クリックから使う側が、今動いているものと違う版か。新しい exe を開いたときに、更新を勧める。</summary>
    public static bool IsOtherVersion
    {
        get { using var key = Registry.CurrentUser.OpenSubKey(Programs); return key?.GetValue("DisplayVersion") as string != Version; }
    }

    /// <summary>配った 1 個の exe なら、決まった場所へ写してから登録する。元の exe を消したり動かしたりしても使える。</summary>
    public static void Install()
    {
        string now = Environment.ProcessPath!, exe = now;
        bool single = !File.Exists(Path.Combine(Path.GetDirectoryName(now)!, "ContextArchiver.dll"));
        if (single && !string.Equals(now, Installed, StringComparison.OrdinalIgnoreCase))
        {
            Directory.CreateDirectory(Folder);
            string old = Installed + ".old";
            File.Delete(old);
            if (File.Exists(Installed)) File.Move(Installed, old);      // 使っている最中の exe でも、名前は変えられる
            File.Copy(now, Installed);
            try { File.Delete(old); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            exe = Installed;
        }

        Set($@"{Classes}\{Type}", null, "Context Archiver 書庫");
        Set($@"{Classes}\{Type}\DefaultIcon", null, $"\"{exe}\",0");
        Set($@"{Classes}\{Type}\shell", null, "open");
        Set($@"{Classes}\{Type}\shell\open", null, "開く");
        Set($@"{Classes}\{Type}\shell\open\command", null, $"\"{exe}\" \"%1\"");
        Set($@"{Classes}\{Type}\shell\unpack", null, "ここに展開");
        Set($@"{Classes}\{Type}\shell\unpack", "Icon", $"\"{exe}\",0");
        Set($@"{Classes}\{Type}\shell\unpack\command", null, $"\"{exe}\" --unpack \"%1\"");
        using (var key = Registry.CurrentUser.CreateSubKey($@"{Classes}\.ced"))
        {
            if (key.GetValue(null) is null or "") key.SetValue(null, Type);      // ほかのソフトの関連付けは奪わない
            using var with = key.CreateSubKey("OpenWithProgids");
            with.SetValue(Type, "");
        }
        foreach (string target in (string[])["*", "Directory"])
        {
            Set($@"{Classes}\{target}\shell\{Verb}", null, "圧縮 (.ced)");
            Set($@"{Classes}\{target}\shell\{Verb}", "Icon", $"\"{exe}\",0");
            Set($@"{Classes}\{target}\shell\{Verb}", "MultiSelectModel", "Player");      // 16 個以上選んでも出す
            Set($@"{Classes}\{target}\shell\{Verb}\command", null, $"\"{exe}\" --pack \"%1\"");
        }
        Set(Programs, "DisplayName", "Context Archiver");
        Set(Programs, "DisplayVersion", Version);
        Set(Programs, "Publisher", "AloneCraft");
        Set(Programs, "DisplayIcon", exe);
        Set(Programs, "UninstallString", $"\"{exe}\" --unregister");
        Set(Programs, "QuietUninstallString", $"\"{exe}\" --unregister --quiet");
        using (var key = Registry.CurrentUser.CreateSubKey(Programs)) { key.SetValue("NoModify", 1); key.SetValue("NoRepair", 1); }
        Notify();
    }

    public static void Uninstall()
    {
        var user = Registry.CurrentUser;
        user.DeleteSubKeyTree($@"{Classes}\{Type}", false);
        foreach (string target in (string[])["*", "Directory"]) user.DeleteSubKeyTree($@"{Classes}\{target}\shell\{Verb}", false);
        using (var key = user.OpenSubKey($@"{Classes}\.ced", true))
        {
            if (key?.GetValue(null) as string == Type) key.DeleteValue("", false);
            using var with = key?.OpenSubKey("OpenWithProgids", true);
            with?.DeleteValue(Type, false);
        }
        user.DeleteSubKeyTree(Programs, false);
        Notify();
    }

    private static void Set(string path, string? name, string value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(path);
        key.SetValue(name, value);
    }

    /// <summary>関連付けが変わったことを、エクスプローラーに知らせる。</summary>
    private static void Notify() => SHChangeNotify(0x08000000, 0, 0, 0);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int id, uint flags, nint a, nint b);
}
