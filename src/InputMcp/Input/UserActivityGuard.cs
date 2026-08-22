using System.Drawing;
using System.Runtime.InteropServices;
using static InputMcp.Input.NativeMethods;

namespace InputMcp.Input;

/// <summary>
/// Halts synthesized input the moment the user touches the real mouse or keyboard, so a long
/// sequence can be stopped without reaching for the client that started it.
///
/// Every event this process sends carries <see cref="NativeMethods.InputSignature"/> in dwExtraInfo.
/// Low-level hooks see that value untouched, so telling our own input from a human's is an equality
/// check rather than a guess.
/// </summary>
internal static class UserActivityGuard
{
    /// <summary>
    /// How long after an injected event the user's input still counts as an interruption. Outside
    /// that window they are simply using their computer, and halting would strand the next request.
    /// </summary>
    private static readonly int ActiveWindowMs = Setting("INPUT_MCP_GUARD_ACTIVE_MS", 3000);

    /// <summary>Pointer drift below this many pixels is noise from the desk, not a deliberate grab.</summary>
    private static readonly int MoveThresholdPx = Setting("INPUT_MCP_GUARD_MOVE_PX", 8);

    private static readonly bool Enabled =
        !string.Equals(Environment.GetEnvironmentVariable("INPUT_MCP_GUARD"), "off", StringComparison.OrdinalIgnoreCase);

    // The delegates have to outlive the call that installs them. A local would be collected while
    // the hook is still live, and Windows would call into freed memory.
    private static HookProc? mouseCallback;
    private static HookProc? keyboardCallback;

    private static long lastSynthesizedAt;
    private static Point lastSynthesizedPoint;
    private static volatile string? haltReason;
    private static volatile string? installFailure;

    internal static string? HaltReason => haltReason;

    internal static void Start()
    {
        if (!Enabled)
        {
            return;
        }

        Thread thread = new(Pump)
        {
            IsBackground = true,
            Name = "input-mcp user activity guard",
        };

        thread.Start();
    }

    /// <summary>Records that we just injected input, and where the pointer ended up.</summary>
    internal static void NoteSynthesized(Point cursor)
    {
        lastSynthesizedPoint = cursor;
        Volatile.Write(ref lastSynthesizedAt, Environment.TickCount64);
    }

    internal static void EnsureClear()
    {
        string? reason = haltReason;
        if (reason is null)
        {
            return;
        }

        throw new InvalidOperationException(
            $"Input is halted because {reason}. The user interrupted deliberately — ask before calling input_resume.");
    }

    internal static string Resume()
    {
        string? reason = haltReason;
        haltReason = null;

        return reason is null
            ? "input was not halted"
            : $"cleared the halt ({reason})";
    }

    internal static string Describe()
    {
        if (!Enabled)
        {
            return "off (INPUT_MCP_GUARD=off)";
        }

        if (installFailure is not null)
        {
            return $"unavailable — {installFailure}";
        }

        string? reason = haltReason;
        return reason is null ? "armed" : $"HALTED because {reason}";
    }

    private static void Pump()
    {
        nint module = GetModuleHandle(null);

        mouseCallback = OnMouse;
        keyboardCallback = OnKeyboard;

        nint mouseHook = SetWindowsHookEx(WH_MOUSE_LL, mouseCallback, module, 0);
        nint keyboardHook = SetWindowsHookEx(WH_KEYBOARD_LL, keyboardCallback, module, 0);

        if (mouseHook == 0 || keyboardHook == 0)
        {
            installFailure = $"the input hooks would not install (Win32 error {Marshal.GetLastWin32Error()})";
            return;
        }

        // Low-level hooks are dispatched through the installing thread's message queue, so without a
        // pump here the callbacks never run.
        while (GetMessage(out MSG message, 0, 0, 0) > 0)
        {
        }
    }

    /// <summary>
    /// Runs on every mouse event in the system. Windows drops a low-level hook that takes longer than
    /// LowLevelHooksTimeout (300 ms by default), so this has to stay cheap.
    /// </summary>
    private static nint OnMouse(int code, nint wParam, nint lParam)
    {
        if (code >= 0)
        {
            MSLLHOOKSTRUCT data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);

            if (data.dwExtraInfo != InputSignature)
            {
                Halt(DescribeMouse((int)wParam, data));
            }
        }

        return CallNextHookEx(0, code, wParam, lParam);
    }

    private static nint OnKeyboard(int code, nint wParam, nint lParam)
    {
        if (code >= 0 && ((int)wParam == WM_KEYDOWN || (int)wParam == WM_SYSKEYDOWN))
        {
            KBDLLHOOKSTRUCT data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);

            if (data.dwExtraInfo != InputSignature)
            {
                Halt("a key was pressed");
            }
        }

        return CallNextHookEx(0, code, wParam, lParam);
    }

    private static string? DescribeMouse(int message, MSLLHOOKSTRUCT data)
    {
        if (message != WM_MOUSEMOVE)
        {
            return "the mouse was clicked or scrolled";
        }

        Point moved = new(data.pt.X, data.pt.Y);
        return Distance(moved, lastSynthesizedPoint) > MoveThresholdPx ? "the mouse was moved" : null;
    }

    private static void Halt(string? reason)
    {
        if (reason is null || haltReason is not null)
        {
            return;
        }

        if (Environment.TickCount64 - Volatile.Read(ref lastSynthesizedAt) > ActiveWindowMs)
        {
            return;
        }

        haltReason = reason;
    }

    private static double Distance(Point from, Point to) =>
        Math.Sqrt(Math.Pow(from.X - to.X, 2) + Math.Pow(from.Y - to.Y, 2));

    private static int Setting(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), out int value) && value >= 0 ? value : fallback;
}
