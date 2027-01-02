using System.Security;

namespace ContextEncDec.Archiver.Windows;

internal static class Messages
{
    private const string Title = "Context Archiver";

    /// <summary>ファイルや書庫の側に原因がある例外。これ以外はプログラムの間違いなので、隠さない。</summary>
    public static bool IsExpected(Exception e) => e is IOException or InvalidDataException or UnauthorizedAccessException or SecurityException or System.ComponentModel.Win32Exception or OutOfMemoryException;

    public static void Info(IWin32Window? owner, string head, string text) => Show(owner, head, text, TaskDialogIcon.Information, TaskDialogButton.OK);

    public static void Error(IWin32Window? owner, string head, string text) => Show(owner, head, text, TaskDialogIcon.Error, TaskDialogButton.Close);

    public static bool Ask(IWin32Window? owner, string head, string text, string yes)
    {
        var button = new TaskDialogButton(yes);
        return Show(owner, head, text, TaskDialogIcon.Warning, button, TaskDialogButton.Cancel) == button;
    }

    private static TaskDialogButton Show(IWin32Window? owner, string head, string text, TaskDialogIcon icon, params TaskDialogButton[] buttons)
    {
        var page = new TaskDialogPage { Caption = Title, Heading = head, Text = text, Icon = icon, AllowCancel = true, SizeToContent = true };
        foreach (var b in buttons) page.Buttons.Add(b);
        page.DefaultButton = buttons[^1];
        return owner == null ? TaskDialog.ShowDialog(page, TaskDialogStartupLocation.CenterScreen) : TaskDialog.ShowDialog(owner, page);
    }
}
