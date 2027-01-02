using System.Runtime.InteropServices;

namespace ContextEncDec.Archiver.Windows;

/// <summary>拡張子から、エクスプローラーと同じ小さい絵を取る。ファイルはなくてよい。</summary>
internal static class ShellIcon
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileInfo
    {
        public nint Icon;
        public int Index;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string Type;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SHGetFileInfoW(string path, uint attributes, ref FileInfo info, int size, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);

    public static Bitmap Get(string key)
    {
        const uint Icon = 0x100, Small = 0x1, ByAttributes = 0x10, Folder = 0x10, Normal = 0x80;
        var info = new FileInfo();
        SHGetFileInfoW("x" + (key == "/" ? "" : key), key == "/" ? Folder : Normal, ref info, Marshal.SizeOf<FileInfo>(), Icon | Small | ByAttributes);
        if (info.Icon == 0) return new Bitmap(16, 16);
        try { using var icon = System.Drawing.Icon.FromHandle(info.Icon); return icon.ToBitmap(); }
        finally { DestroyIcon(info.Icon); }
    }
}
