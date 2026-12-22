using System.Globalization;
using System.Runtime.InteropServices;
using static AutoClickTool.Native;

namespace AutoClickTool;

internal static unsafe class MainWindow
{
    public const string ClassName = "AutoClickTool.MainWindow";

    private const uint Style = WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX;
    private const uint ExStyle = WS_EX_CONTROLPARENT;
    private const int ClientWidth = 380, ClientHeight = 372; // 96 DPI 基準
    private const uint WM_CLICKER_FINISHED = WM_APP + 1;
    private const nuint TimerStatus = 1, TimerCapture = 2;
    private const int HotkeyId = 1;

    // コントロール ID
    private const int IdInterval = 100, IdButton = 101, IdKind = 102, IdPosCursor = 103, IdPosFixed = 104, IdX = 105,
        IdY = 106, IdCapture = 107, IdUnlimited = 108, IdLimited = 109, IdCount = 110, IdCtrl = 111, IdShift = 112,
        IdAlt = 113, IdKey = 114, IdStart = 115, IdStatus = 116;

    private record struct Control(nint Hwnd, int Id, int X, int Y, int W, int H);

    private static readonly List<Control> s_controls = [];
    private static nint s_hwnd, s_instance, s_font;
    private static Settings s_settings = new();
    private static Clicker? s_clicker;
    private static int s_generation, s_captureLeft;
    private static bool s_hotkeyOk;

    public static int Run()
    {
        InitCommonControls();
        s_instance = GetModuleHandleW(0);

        fixed (char* className = ClassName)
        {
            WNDCLASSEXW wc = new()
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &WndProc,
                hInstance = s_instance,
                hIcon = LoadIconW(0, IDI_APPLICATION),
                hCursor = LoadCursorW(0, IDC_ARROW),
                hbrBackground = COLOR_BTNFACE + 1,
                lpszClassName = className,
            };
            if (RegisterClassExW(&wc) == 0) return Fatal();
        }

        s_hwnd = CreateWindowExW(ExStyle, ClassName, "AutoClickTool", Style,
            CW_USEDEFAULT, CW_USEDEFAULT, ClientWidth, ClientHeight, 0, 0, s_instance, 0);
        if (s_hwnd == 0) return Fatal();

        CreateControls();
        uint dpi = GetDpiForWindow(s_hwnd);
        RECT rect = new() { Right = Scale(ClientWidth, dpi), Bottom = Scale(ClientHeight, dpi) };
        AdjustWindowRectExForDpi(ref rect, Style, false, ExStyle, dpi);
        SetWindowPos(s_hwnd, 0, 0, 0, rect.Right - rect.Left, rect.Bottom - rect.Top, SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE);
        ApplyDpi(dpi);

        s_settings = Settings.Load();
        ShowSettings();
        UpdateHotkey();
        ShowWindow(s_hwnd, SW_SHOW);

        int got;
        while ((got = GetMessageW(out MSG msg, 0, 0, 0)) > 0)
        {
            if (IsDialogMessageW(s_hwnd, msg)) continue;
            TranslateMessage(msg);
            DispatchMessageW(msg);
        }
        return got < 0 ? 1 : 0;
    }

    private static int Fatal()
    {
        MessageBoxW(0, $"ウィンドウを作成できませんでした。(エラー {Marshal.GetLastPInvokeError()})", "AutoClickTool", MB_ICONERROR);
        return 1;
    }

    [UnmanagedCallersOnly]
    private static nint WndProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        switch (msg)
        {
            case WM_COMMAND:
                OnCommand((int)(wParam & 0xFFFF), (int)((wParam >> 16) & 0xFFFF));
                return 0;
            case WM_HOTKEY:
                Toggle();
                return 0;
            case WM_TIMER:
                if (wParam == TimerStatus) ShowProgress();
                else if (wParam == TimerCapture) OnCaptureTick();
                return 0;
            case WM_CLICKER_FINISHED:
                // 手動停止と入れ違いになった、古い実行の通知は無視する。
                if (s_clicker != null && (int)wParam == s_generation) StopClicking((ClickResult)lParam);
                return 0;
            case WM_DPICHANGED:
                RECT* r = (RECT*)lParam;
                SetWindowPos(hwnd, 0, r->Left, r->Top, r->Right - r->Left, r->Bottom - r->Top, SWP_NOZORDER | SWP_NOACTIVATE);
                ApplyDpi((uint)(wParam & 0xFFFF));
                return 0;
            case WM_ENDSESSION:
                if (wParam != 0) Shutdown();
                return 0;
            case WM_CLOSE:
                Shutdown();
                DestroyWindow(hwnd);
                return 0;
            case WM_DESTROY:
                PostQuitMessage(0);
                return 0;
        }
        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private static void Shutdown()
    {
        s_clicker?.Stop();
        s_clicker = null;
        UnregisterHotKey(s_hwnd, HotkeyId);
        ReadSettings(); // 不正な入力欄は前回の有効値のまま保存する
        s_settings.Save();
    }

    // ---- 画面の構築 ----

    private static void CreateControls()
    {
        const uint edit = WS_TABSTOP | ES_AUTOHSCROLL, number = edit | ES_NUMBER, combo = WS_TABSTOP | WS_VSCROLL | CBS_DROPDOWNLIST;
        const uint radio = BS_AUTORADIOBUTTON, first = WS_GROUP | WS_TABSTOP, check = WS_TABSTOP | BS_AUTOCHECKBOX;

        Add("STATIC", "間隔", SS_CENTERIMAGE, 0, 16, 14, 60, 24);
        Add("EDIT", "", number | WS_GROUP, IdInterval, 80, 14, 90, 24, 7);
        Add("STATIC", "ミリ秒 (10～3600000)", SS_CENTERIMAGE, 0, 178, 14, 190, 24);

        Add("STATIC", "ボタン", SS_CENTERIMAGE, 0, 16, 48, 60, 24);
        AddItems(Add("COMBOBOX", "", combo, IdButton, 80, 48, 90, 200), "左", "右", "中");
        AddItems(Add("COMBOBOX", "", combo, IdKind, 178, 48, 120, 200), "シングルクリック", "ダブルクリック");

        Add("BUTTON", "位置", BS_GROUPBOX, 0, 12, 82, 356, 80);
        Add("BUTTON", "現在のカーソル位置", radio | first, IdPosCursor, 24, 102, 200, 22);
        Add("BUTTON", "固定", radio, IdPosFixed, 24, 130, 60, 22);
        Add("STATIC", "X", SS_CENTERIMAGE | WS_GROUP, 0, 90, 129, 14, 24);
        Add("EDIT", "", edit, IdX, 106, 129, 60, 24, 6);
        Add("STATIC", "Y", SS_CENTERIMAGE, 0, 176, 129, 14, 24);
        Add("EDIT", "", edit, IdY, 192, 129, 60, 24, 6);
        Add("BUTTON", "3秒後に取得", WS_TABSTOP, IdCapture, 262, 128, 96, 26);

        Add("BUTTON", "回数", BS_GROUPBOX | WS_GROUP, 0, 12, 168, 356, 52);
        Add("BUTTON", "無制限", radio | first, IdUnlimited, 24, 188, 80, 22);
        Add("BUTTON", "指定", radio, IdLimited, 112, 188, 60, 22);
        Add("EDIT", "", number | WS_GROUP, IdCount, 176, 187, 90, 24, 9);
        Add("STATIC", "回", SS_CENTERIMAGE, 0, 272, 187, 30, 24);

        Add("BUTTON", "開始 / 停止のホットキー", BS_GROUPBOX | WS_GROUP, 0, 12, 226, 356, 52);
        Add("BUTTON", "Ctrl", check, IdCtrl, 24, 246, 56, 22);
        Add("BUTTON", "Shift", check, IdShift, 84, 246, 56, 22);
        Add("BUTTON", "Alt", check, IdAlt, 144, 246, 50, 22);
        nint key = Add("COMBOBOX", "", combo, IdKey, 200, 245, 70, 300);
        for (int i = 1; i <= Settings.MaxFunctionKey; i++) AddItems(key, $"F{i}");

        Add("BUTTON", "", WS_TABSTOP | WS_GROUP, IdStart, 12, 290, 356, 38);
        Add("STATIC", "", SS_CENTERIMAGE, IdStatus, 14, 338, 354, 24);
    }

    private static nint Add(string cls, string text, uint style, int id, int x, int y, int w, int h, int limit = 0)
    {
        nint hwnd = CreateWindowExW(cls == "EDIT" ? WS_EX_CLIENTEDGE : 0, cls, text, WS_CHILD | WS_VISIBLE | style,
            0, 0, 0, 0, s_hwnd, id, s_instance, 0);
        if (limit > 0) SendMessageW(hwnd, EM_SETLIMITTEXT, limit, 0);
        s_controls.Add(new(hwnd, id, x, y, w, h));
        return hwnd;
    }

    private static void AddItems(nint combo, params ReadOnlySpan<string> items)
    {
        foreach (string item in items) SendMessageText(combo, CB_ADDSTRING, 0, item);
    }

    private static void ApplyDpi(uint dpi)
    {
        nint old = s_font;
        s_font = CreateFontW(-Scale(12, dpi), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Yu Gothic UI");
        foreach (var c in s_controls)
        {
            SendMessageW(c.Hwnd, WM_SETFONT, s_font, 1);
            SetWindowPos(c.Hwnd, 0, Scale(c.X, dpi), Scale(c.Y, dpi), Scale(c.W, dpi), Scale(c.H, dpi), SWP_NOZORDER | SWP_NOACTIVATE);
        }
        if (old != 0) DeleteObject(old);
    }

    private static int Scale(int value, uint dpi) => (int)(value * dpi / 96);

    // ---- コントロールの読み書き ----

    private static nint Item(int id)
    {
        foreach (var c in s_controls) if (c.Id == id) return c.Hwnd;
        throw new ArgumentOutOfRangeException(nameof(id));
    }

    private static void SetText(int id, string text) => SetWindowTextW(Item(id), text);
    private static void SetCheck(int id, bool on) => SendMessageW(Item(id), BM_SETCHECK, on ? 1 : 0, 0);
    private static bool IsChecked(int id) => SendMessageW(Item(id), BM_GETCHECK, 0, 0) == 1;
    private static void Select(int id, int index) => SendMessageW(Item(id), CB_SETCURSEL, index, 0);
    private static int Selected(int id) => (int)SendMessageW(Item(id), CB_GETCURSEL, 0, 0);
    private static void Status(string text) => SetText(IdStatus, text);

    private static bool TryGetInt(int id, int min, int max, out int value)
    {
        char* buffer = stackalloc char[16];
        int length = GetWindowTextW(Item(id), buffer, 16);
        return int.TryParse(new ReadOnlySpan<char>(buffer, length), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
            && value >= min && value <= max;
    }

    private static void ShowSettings()
    {
        var s = s_settings;
        SetText(IdInterval, s.IntervalMs.ToString());
        Select(IdButton, (int)s.Button);
        Select(IdKind, s.DoubleClick ? 1 : 0);
        SetCheck(s.UseFixedPosition ? IdPosFixed : IdPosCursor, true);
        SetText(IdX, s.X.ToString());
        SetText(IdY, s.Y.ToString());
        SetCheck(s.LimitCount ? IdLimited : IdUnlimited, true);
        SetText(IdCount, s.Count.ToString());
        SetCheck(IdCtrl, s.HotkeyCtrl);
        SetCheck(IdShift, s.HotkeyShift);
        SetCheck(IdAlt, s.HotkeyAlt);
        Select(IdKey, s.HotkeyFunction - 1);
        UpdateEnabled();
    }

    /// <summary>画面の値を s_settings に取り込む。使用中の項目が不正ならその説明を返す。</summary>
    private static string? ReadSettings()
    {
        var s = s_settings;
        string? error = null;

        s.Button = (MouseButton)Selected(IdButton);
        s.DoubleClick = Selected(IdKind) == 1;
        s.UseFixedPosition = IsChecked(IdPosFixed);
        s.LimitCount = IsChecked(IdLimited);

        if (TryGetInt(IdCount, 1, Settings.MaxCount, out int count)) s.Count = count;
        else if (s.LimitCount) error = "回数は 1 以上の数値を入力してください。";

        bool xOk = TryGetInt(IdX, int.MinValue, int.MaxValue, out int x), yOk = TryGetInt(IdY, int.MinValue, int.MaxValue, out int y);
        if (xOk && yOk) (s.X, s.Y) = (x, y);
        if (s.UseFixedPosition)
        {
            if (!xOk || !yOk) error = "X と Y には整数を入力してください。";
            else if (MonitorFromPoint(new() { X = x, Y = y }, 0) == 0) error = "指定した座標は画面の外です。";
        }

        if (TryGetInt(IdInterval, Settings.MinInterval, Settings.MaxInterval, out int interval)) s.IntervalMs = interval;
        else error = $"間隔は {Settings.MinInterval}～{Settings.MaxInterval} で入力してください。";

        return error;
    }

    private static void UpdateEnabled()
    {
        bool idle = s_clicker == null, position = IsChecked(IdPosFixed), limited = IsChecked(IdLimited);
        foreach (var c in s_controls)
        {
            bool enabled = c.Id switch
            {
                0 or IdStatus => true,
                IdStart => !idle || s_hotkeyOk,
                IdX or IdY => idle && position,
                IdCount => idle && limited,
                _ => idle,
            };
            EnableWindow(c.Hwnd, enabled);
        }
        SetText(IdStart, $"{(idle ? "開始" : "停止")} ({HotkeyName()})");
    }

    // ---- 操作 ----

    private static void OnCommand(int id, int code)
    {
        switch (id)
        {
            case IdStart when code == BN_CLICKED:
                Toggle();
                break;
            case IdPosCursor or IdPosFixed or IdUnlimited or IdLimited when code == BN_CLICKED:
                UpdateEnabled();
                break;
            case IdCapture when code == BN_CLICKED:
                s_captureLeft = 3;
                SetTimer(s_hwnd, TimerCapture, 1000, 0);
                ShowCapture();
                break;
            case IdCtrl or IdShift or IdAlt when code == BN_CLICKED:
            case IdKey when code == CBN_SELCHANGE:
                UpdateHotkey();
                break;
        }
    }

    private static string HotkeyName()
    {
        var s = s_settings;
        return $"{(s.HotkeyCtrl ? "Ctrl+" : "")}{(s.HotkeyShift ? "Shift+" : "")}{(s.HotkeyAlt ? "Alt+" : "")}F{s.HotkeyFunction}";
    }

    private static void UpdateHotkey()
    {
        var s = s_settings;
        s.HotkeyCtrl = IsChecked(IdCtrl);
        s.HotkeyShift = IsChecked(IdShift);
        s.HotkeyAlt = IsChecked(IdAlt);
        s.HotkeyFunction = Selected(IdKey) + 1;

        UnregisterHotKey(s_hwnd, HotkeyId);
        uint modifiers = MOD_NOREPEAT | (s.HotkeyCtrl ? MOD_CONTROL : 0) | (s.HotkeyShift ? MOD_SHIFT : 0) | (s.HotkeyAlt ? MOD_ALT : 0);
        bool altF4 = s is { HotkeyAlt: true, HotkeyCtrl: false, HotkeyShift: false, HotkeyFunction: 4 };
        s_hotkeyOk = !altF4 && RegisterHotKey(s_hwnd, HotkeyId, modifiers, VK_F1 + (uint)s.HotkeyFunction - 1);

        // 停止手段がないまま連打が始まらないよう、登録できないうちは開始させない。
        Status(s_hotkeyOk ? "待機中" : $"{HotkeyName()} は使用できません。別のキーを選んでください。");
        UpdateEnabled();
    }

    private static void Toggle()
    {
        if (s_clicker != null)
        {
            StopClicking(ClickResult.Stopped);
            return;
        }
        if (!s_hotkeyOk) return;

        KillTimer(s_hwnd, TimerCapture);
        if (ReadSettings() is { } error)
        {
            Status(error);
            return;
        }
        s_settings.Save();

        int generation = ++s_generation;
        s_clicker = new Clicker(s_settings, result => PostMessageW(s_hwnd, WM_CLICKER_FINISHED, (nuint)generation, (nint)result));
        UpdateEnabled();
        s_clicker.Start();
        SetTimer(s_hwnd, TimerStatus, 100, 0);
        ShowProgress();
    }

    private static void StopClicking(ClickResult result)
    {
        var clicker = s_clicker!;
        clicker.Stop();
        s_clicker = null;
        KillTimer(s_hwnd, TimerStatus);
        UpdateEnabled();
        Status(result switch
        {
            ClickResult.Completed => $"完了: {clicker.Count} 回",
            ClickResult.Failed => $"クリックを送信できないため停止しました: {clicker.Count} 回",
            _ => $"停止: {clicker.Count} 回",
        });
    }

    private static void ShowProgress()
    {
        if (s_clicker is not { } c) return;
        Status(c.OverSelf ? $"一時停止中 (このウィンドウの上): {c.Count} 回" : $"実行中: {c.Count} 回");
    }

    private static void ShowCapture() => Status($"取得したい位置にカーソルを置いてください... {s_captureLeft}");

    private static void OnCaptureTick()
    {
        if (--s_captureLeft > 0)
        {
            ShowCapture();
            return;
        }
        KillTimer(s_hwnd, TimerCapture);
        if (!GetCursorPos(out POINT p))
        {
            Status("カーソル位置を取得できませんでした。");
            return;
        }
        SetText(IdX, p.X.ToString());
        SetText(IdY, p.Y.ToString());
        SetCheck(IdPosCursor, false);
        SetCheck(IdPosFixed, true);
        UpdateEnabled();
        Status($"取得しました: X={p.X}, Y={p.Y}");
    }
}
