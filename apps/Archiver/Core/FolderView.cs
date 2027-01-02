namespace ContextEncDec.Archiver;

/// <summary>一覧画面の 1 行。フォルダーなら、大きさは中の合計。</summary>
public sealed record Item(string Name, string Path, bool IsFolder, long Size, long Modified);

/// <summary>平らな一覧を、フォルダーごとに見せる。</summary>
public static class FolderView
{
    /// <summary><paramref name="folder"/> は「a/b/」の形。一番上は空文字。</summary>
    public static List<Item> Items(IEnumerable<Entry> entries, string folder)
    {
        var folders = new Dictionary<string, (long Size, long Modified)>(StringComparer.Ordinal);
        var files = new List<Item>();
        foreach (var e in entries)
        {
            if (!e.Path.StartsWith(folder, StringComparison.Ordinal) || e.Path.Length == folder.Length) continue;
            int slash = e.Path.IndexOf('/', folder.Length);
            if (slash < 0) { files.Add(new(e.Path[folder.Length..], e.Path, false, e.Size, e.Modified)); continue; }
            string name = e.Path[folder.Length..slash];
            folders.TryGetValue(name, out var sum);
            folders[name] = (sum.Size + e.Size, Math.Max(sum.Modified, e.Modified));
        }
        return [.. folders.Select(f => new Item(f.Key, folder + f.Key + "/", true, f.Value.Size, f.Value.Modified)).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase),
            .. files.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>選んだ行に含まれるファイルか。</summary>
    public static bool Contains(IEnumerable<string> selected, string path) =>
        selected.Any(s => s.EndsWith('/') ? path.StartsWith(s, StringComparison.Ordinal) : path == s);

    public static string Parent(string folder) => folder.Length == 0 ? "" : folder[..(folder.TrimEnd('/').LastIndexOf('/') + 1)];
}
