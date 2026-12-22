using AutoClickTool;

// 多重起動するとホットキーが競合するため、既存のウィンドウを前面に出して終了する。
using var mutex = new Mutex(true, @"Local\AutoClickTool.SingleInstance", out bool isFirst);
if (!isFirst)
{
    nint existing = Native.FindWindowW(MainWindow.ClassName, null);
    if (existing != 0)
    {
        Native.ShowWindow(existing, Native.SW_RESTORE);
        Native.SetForegroundWindow(existing);
    }
    return 0;
}

return MainWindow.Run();
