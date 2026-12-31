using System.Runtime.InteropServices;
using System.Windows;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace DttPower;

public partial class App : Application
{
    Mutex? single;

    protected override void OnStartup(StartupEventArgs e)
    {
        single = new Mutex(true, @"Local\dtt-power", out bool first);
        if (first)
        {
            new MainWindow().Show();
            return;
        }
        // 已经开着：切到那个窗口。
        nint open = FindWindowW(null, DttPower.MainWindow.Caption);
        ShowWindow(open, 9); // SW_RESTORE
        SetForegroundWindow(open);
        Shutdown();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindowW(string? type, string title);
    [DllImport("user32.dll")] static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(nint window);
}
