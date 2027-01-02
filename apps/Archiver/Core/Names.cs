namespace ContextEncDec.Archiver;

/// <summary>書庫の中の名前の決まり。どの OS で作っても、Windows で取り出せる名前だけを許す。</summary>
public static class Names
{
    private static readonly HashSet<string> s_devices = new(StringComparer.OrdinalIgnoreCase) { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$" };

    static Names()
    {
        foreach (char n in "123456789¹²³") { s_devices.Add("COM" + n); s_devices.Add("LPT" + n); }
    }

    /// <summary>区切りは「/」。空のフォルダーだけ、最後に「/」を付ける。</summary>
    public static bool IsValid(string path)
    {
        if (path.EndsWith('/')) path = path[..^1];
        return path.Length > 0 && path.Split('/').All(IsValidPart);
    }

    private static bool IsValidPart(string part)
    {
        if (part.Length == 0 || part[^1] is '.' or ' ') return false;     // 「.」「..」もここで外れる
        foreach (char c in part) if (c < 32 || "<>:\"/\\|?*".Contains(c)) return false;
        return !s_devices.Contains(part.Split('.')[0].TrimEnd(' '));
    }

    /// <summary>まだない名前を返す。あれば「名前 (2)」のように番号を付ける。</summary>
    public static string Unused(string path, bool folder = false)
    {
        if (!Path.Exists(path)) return path;
        string parent = Path.GetDirectoryName(path)!, extension = folder ? "" : Path.GetExtension(path), name = folder ? Path.GetFileName(path) : Path.GetFileNameWithoutExtension(path);
        for (int i = 2; ; i++)
        {
            string next = Path.Combine(parent, $"{name} ({i}){extension}");
            if (!Path.Exists(next)) return next;
        }
    }

    /// <summary>選んだものから、書庫の名前を決める。1 つならその名前、いくつかなら、入っているフォルダーの名前。</summary>
    public static string ForArchive(IReadOnlyList<string> sources)
    {
        string first = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sources[0]));
        string parent = Path.GetDirectoryName(first) ?? throw new IOException("ドライブ全体は圧縮できません。中のフォルダーを選んでください。");
        string name = sources.Count == 1 ? (Directory.Exists(first) ? Path.GetFileName(first) : Path.GetFileNameWithoutExtension(first)) : Path.GetFileName(parent);
        if (name.Length == 0) name = sources.Count == 1 ? Path.GetFileName(first) : "書庫";
        return Unused(Path.Combine(parent, name + ".ced"));
    }
}
