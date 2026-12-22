using System.Diagnostics;
using static AutoClickTool.Native;

namespace AutoClickTool;

internal enum ClickResult { Stopped, Completed, Failed }

/// <summary>専用スレッドで一定間隔のクリックを送る。1回の開始につき1インスタンス。</summary>
internal sealed unsafe class Clicker
{
    private readonly int _intervalMs, _x, _y, _limit;
    private readonly bool _fixed;
    private readonly INPUT[] _inputs;
    private readonly uint _upFlag;
    private readonly Action<ClickResult> _finished;
    private readonly ManualResetEvent _stop = new(false);
    private readonly Thread _thread;
    private int _count;
    private volatile bool _overSelf;

    public int Count => Volatile.Read(ref _count);

    /// <summary>クリック先がこのツール自身のため、送信を見送っている。</summary>
    public bool OverSelf => _overSelf;

    /// <param name="finished">ワーカースレッドから呼ばれる。</param>
    public Clicker(Settings s, Action<ClickResult> finished)
    {
        _intervalMs = s.IntervalMs;
        _fixed = s.UseFixedPosition;
        _x = s.X;
        _y = s.Y;
        _limit = s.LimitCount ? s.Count : 0;
        _finished = finished;

        // SendInput は物理ボタンを指定するので、左右入れ替え設定を打ち消す。
        var button = s.Button;
        if (GetSystemMetrics(SM_SWAPBUTTON) != 0)
        {
            button = button switch
            {
                MouseButton.Left => MouseButton.Right,
                MouseButton.Right => MouseButton.Left,
                _ => button,
            };
        }
        (uint down, _upFlag) = button switch
        {
            MouseButton.Right => (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP),
            MouseButton.Middle => (MOUSEEVENTF_MIDDLEDOWN, MOUSEEVENTF_MIDDLEUP),
            _ => (MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP),
        };

        var inputs = new List<INPUT>();
        for (int i = 0; i < (s.DoubleClick ? 2 : 1); i++)
        {
            inputs.Add(Mouse(down));
            inputs.Add(Mouse(_upFlag));
        }
        _inputs = [.. inputs];

        _thread = new Thread(Run) { IsBackground = true, Name = "Clicker", Priority = ThreadPriority.AboveNormal };
    }

    public void Start() => _thread.Start();

    public void Stop()
    {
        _stop.Set();
        _thread.Join();
    }

    private void Run()
    {
        ClickResult result;
        nint timer = CreateWaitableTimerExW(0, 0, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS);
        if (timer == 0) timer = CreateWaitableTimerExW(0, 0, 0, TIMER_ALL_ACCESS);
        try
        {
            result = timer == 0 ? ClickResult.Failed : Loop(timer);
        }
        finally
        {
            if (timer != 0) CloseHandle(timer);
        }
        _finished(result);
    }

    private ClickResult Loop(nint timer)
    {
        nint* handles = stackalloc nint[] { _stop.SafeWaitHandle.DangerousGetHandle(), timer };
        long interval = _intervalMs * Stopwatch.Frequency / 1000;
        long next = Stopwatch.GetTimestamp();

        while (!_stop.WaitOne(0))
        {
            _overSelf = IsOverSelf();
            if (!_overSelf)
            {
                if (!Click()) return ClickResult.Failed;
                if (Interlocked.Increment(ref _count) == _limit) return ClickResult.Completed;
            }

            // 予定時刻を基準にして誤差の蓄積を防ぐ。遅れた分をまとめて連打はしない。
            long now = Stopwatch.GetTimestamp();
            next += interval;
            if (next <= now) next = now + interval;

            long due = -Math.Max(1, (long)((next - now) * (10_000_000.0 / Stopwatch.Frequency)));
            if (!SetWaitableTimer(timer, &due, 0, 0, 0, false)) return ClickResult.Failed;
            uint wait = WaitForMultipleObjects(2, handles, false, INFINITE);
            if (wait == WAIT_OBJECT_0) break;
            if (wait != WAIT_OBJECT_0 + 1) return ClickResult.Failed;
        }
        return ClickResult.Stopped;
    }

    private bool IsOverSelf()
    {
        POINT p = new() { X = _x, Y = _y };
        if (!_fixed && !GetCursorPos(out p)) return false;
        nint hwnd = WindowFromPoint(p);
        if (hwnd == 0) return false;
        GetWindowThreadProcessId(hwnd, out uint pid);
        return pid == (uint)Environment.ProcessId;
    }

    private bool Click()
    {
        if (_fixed) SetPosition();

        uint sent;
        fixed (INPUT* p = _inputs) sent = SendInput((uint)_inputs.Length, p, sizeof(INPUT));
        if (sent == _inputs.Length) return true;

        // 途中までしか送れなかった場合に、ボタンが押されたままになるのを防ぐ。
        if (sent > 0)
        {
            INPUT up = Mouse(_upFlag);
            SendInput(1, &up, sizeof(INPUT));
        }
        return false;
    }

    private static INPUT Mouse(uint flags) => new() { type = INPUT_MOUSE, mi = new() { dwFlags = flags } };

    // 移動を別イベントにすると、直後に実際のマウスが動いたときクリック位置がずれる。
    // そのため押下と解放のそれぞれに座標を持たせる。画面構成の変化に備えて毎回計算する。
    private void SetPosition()
    {
        int dx = Normalize(_x - GetSystemMetrics(SM_XVIRTUALSCREEN), GetSystemMetrics(SM_CXVIRTUALSCREEN));
        int dy = Normalize(_y - GetSystemMetrics(SM_YVIRTUALSCREEN), GetSystemMetrics(SM_CYVIRTUALSCREEN));
        foreach (ref INPUT input in _inputs.AsSpan())
        {
            input.mi.dx = dx;
            input.mi.dy = dy;
            input.mi.dwFlags |= MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK;
        }
    }

    // Windows 側は切り捨てでピクセルに戻すため、切り上げて元の座標と一致させる。
    private static int Normalize(int offset, int size) =>
        size <= 0 ? 0 : (int)(((long)offset * 65536 + size - 1) / size);
}
