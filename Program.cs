using GameTools.Core;
using GameTools.UI;

namespace GameTools;

static class Program
{
    // WinForms needs a single-threaded apartment: the shell's file/folder pickers (OpenFileDialog,
    // FolderBrowserDialog), drag & drop and the clipboard are COM objects that hang or fail on an MTA
    // thread, which is what top-level statements give the main thread.
    [STAThread]
    static void Main(string[] args)
    {
        bool created;
        using var mutex = new Mutex(true, @"Global\GameTools_SingleInstance", out created);

        if (!created)
        {
            uint wm = Win32.RegisterWindowMessage("GameTools_ShowMe");
            Win32.PostMessage(Win32.HWND_BROADCAST, wm, IntPtr.Zero, IntPtr.Zero);
            return;
        }

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        bool startMinimized = args.Any(a =>
            a.Equals("--minimized", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("--startup", StringComparison.OrdinalIgnoreCase));

        try
        {
            Application.Run(new GameToolsForm(startMinimized));
        }
        catch (Exception ex)
        {
            try { Win32.ClipCursor(IntPtr.Zero); } catch { }
            MessageBox.Show("Fatal error: " + ex.Message, "GameTools", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
