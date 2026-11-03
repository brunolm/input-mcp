using System.Drawing;
using System.Runtime.InteropServices;
using static InputMcp.Input.NativeMethods;

namespace InputMcp.Input;

internal enum MouseButton
{
    Left,
    Right,
    Middle,
}

/// <summary>
/// Synthesizes mouse and keyboard input with SendInput. Coordinates are virtual-desktop pixels —
/// the same space screenshot-mcp reports — so a point read off a screenshot can be clicked directly.
/// </summary>
internal static class InputSynthesizer
{
    /// <summary>
    /// Pause after each injection. Windows coalesces input that arrives faster than the target
    /// window can process it. Raise it via INPUT_MCP_STEP_DELAY_MS for an app that still drops or
    /// mangles keystrokes.
    /// </summary>
    private static readonly int StepDelayMs =
        int.TryParse(Environment.GetEnvironmentVariable("INPUT_MCP_STEP_DELAY_MS"), out int step) && step >= 0
            ? step
            : 12;

    internal static Rectangle VirtualScreen => new(
        GetSystemMetrics(SM_XVIRTUALSCREEN),
        GetSystemMetrics(SM_YVIRTUALSCREEN),
        GetSystemMetrics(SM_CXVIRTUALSCREEN),
        GetSystemMetrics(SM_CYVIRTUALSCREEN));

    internal static Point CursorPosition =>
        GetCursorPos(out POINT point) ? new Point(point.X, point.Y) : Point.Empty;

    internal static void MoveMouse(int x, int y)
    {
        Point target = Clamp(x, y);
        Send([MouseMove(target)]);
    }

    /// <summary>
    /// With <paramref name="holdMs"/> at 0 the whole click goes out as one batch. Above 0, press and
    /// release are sent separately with the hold between them — apps that poll button state once per
    /// frame (games especially) never see a press and release that land inside the same frame.
    /// </summary>
    internal static void Click(MouseButton button, int? x, int? y, int count, int holdMs)
    {
        if (count is < 1 or > 3)
        {
            throw new ArgumentOutOfRangeException(nameof(count), count, "Click count must be 1, 2, or 3.");
        }

        (uint down, uint up) = ButtonFlags(button);

        if (holdMs > 0)
        {
            MoveIfGiven(x, y);
            for (int i = 0; i < count; i++)
            {
                Send([MouseButtonEvent(down)]);
                Thread.Sleep(holdMs);
                Send([MouseButtonEvent(up)]);
            }

            return;
        }

        List<INPUT> inputs = [];

        if (x is not null && y is not null)
        {
            inputs.Add(MouseMove(Clamp(x.Value, y.Value)));
        }

        for (int i = 0; i < count; i++)
        {
            inputs.Add(MouseButtonEvent(down));
            inputs.Add(MouseButtonEvent(up));
        }

        Send([.. inputs]);
    }

    internal static void PressButton(MouseButton button, int? x, int? y)
    {
        MoveIfGiven(x, y);
        Send([MouseButtonEvent(ButtonFlags(button).Down)]);
    }

    internal static void ReleaseButton(MouseButton button, int? x, int? y)
    {
        MoveIfGiven(x, y);
        Send([MouseButtonEvent(ButtonFlags(button).Up)]);
    }

    internal static void Drag(int fromX, int fromY, int toX, int toY, MouseButton button)
    {
        Point from = Clamp(fromX, fromY);
        Point to = Clamp(toX, toY);
        (uint down, uint up) = ButtonFlags(button);

        // Sent as separate batches with pauses: a press and release in one batch is often read as a
        // click at the destination rather than a drag.
        Send([MouseMove(from)]);
        Send([MouseButtonEvent(down)]);
        Send([MouseMove(Midpoint(from, to))]);
        Send([MouseMove(to)]);
        Send([MouseButtonEvent(up)]);
    }

    internal static void Scroll(int clicks, bool horizontal, int? x, int? y)
    {
        List<INPUT> inputs = [];

        if (x is not null && y is not null)
        {
            inputs.Add(MouseMove(Clamp(x.Value, y.Value)));
        }

        inputs.Add(new INPUT
        {
            type = INPUT_MOUSE,
            u = new INPUTUNION
            {
                mi = new MOUSEINPUT
                {
                    mouseData = unchecked((uint)(clicks * WHEEL_DELTA)),
                    dwFlags = horizontal ? MOUSEEVENTF_HWHEEL : MOUSEEVENTF_WHEEL,
                    dwExtraInfo = InputSignature,
                },
            },
        });

        Send([.. inputs]);
    }

    /// <summary>
    /// Types one character per SendInput call. Batching the whole string into a single call looks
    /// tempting — the events would be contiguous in the input stream — but the receiving app
    /// resolves the scan code asynchronously, so a batched run arrives as the final character
    /// repeated. One call per character, with a pause between, is what actually lands intact.
    /// </summary>
    internal static void TypeText(string text)
    {
        foreach (char character in text)
        {
            if (character == '\r')
            {
                continue;
            }

            // Enter and Tab have no unicode path through the layout; they need the virtual key.
            ushort? virtualKey = character switch
            {
                '\n' => 0x0D,
                '\t' => 0x09,
                _ => null,
            };

            if (virtualKey is not null)
            {
                Send([VirtualKey(virtualKey.Value, false)]);
                Send([VirtualKey(virtualKey.Value, true)]);
                continue;
            }

            Send([UnicodeKey(character, false)]);
            Send([UnicodeKey(character, true)]);
        }
    }

    internal static void PressChord(KeyChord chord)
    {
        List<INPUT> inputs = [];

        foreach (ushort modifier in chord.Modifiers)
        {
            inputs.Add(VirtualKey(modifier, false));
        }

        inputs.Add(VirtualKey(chord.Key, false));
        inputs.Add(VirtualKey(chord.Key, true));

        for (int i = chord.Modifiers.Count - 1; i >= 0; i--)
        {
            inputs.Add(VirtualKey(chord.Modifiers[i], true));
        }

        Send([.. inputs]);
    }

    internal static string DescribeForegroundWindow()
    {
        nint handle = GetForegroundWindow();
        if (handle == 0)
        {
            return "(none)";
        }

        char[] buffer = new char[256];
        int written = GetWindowText(handle, buffer, buffer.Length);
        return written > 0 ? new string(buffer, 0, written) : "(untitled)";
    }

    private static void Send(INPUT[] inputs)
    {
        uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        if (sent != inputs.Length)
        {
            throw new InvalidOperationException(
                $"SendInput delivered {sent} of {inputs.Length} events (Win32 error {Marshal.GetLastWin32Error()}). "
                + "An elevated window may be blocking input from this process.");
        }

        UserActivityGuard.NoteSynthesized(CursorPosition);
        Thread.Sleep(StepDelayMs);
    }

    private static void MoveIfGiven(int? x, int? y)
    {
        if (x is not null && y is not null)
        {
            Send([MouseMove(Clamp(x.Value, y.Value))]);
        }
    }

    private static INPUT MouseMove(Point target) => new()
    {
        type = INPUT_MOUSE,
        u = new INPUTUNION
        {
            mi = new MOUSEINPUT
            {
                dx = Normalize(target.X, VirtualScreen.X, VirtualScreen.Width),
                dy = Normalize(target.Y, VirtualScreen.Y, VirtualScreen.Height),
                dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK,
                dwExtraInfo = InputSignature,
            },
        },
    };

    private static INPUT MouseButtonEvent(uint flags) => new()
    {
        type = INPUT_MOUSE,
        u = new INPUTUNION { mi = new MOUSEINPUT { dwFlags = flags, dwExtraInfo = InputSignature } },
    };

    private static INPUT VirtualKey(ushort key, bool up) => new()
    {
        type = INPUT_KEYBOARD,
        u = new INPUTUNION
        {
            ki = new KEYBDINPUT
            {
                wVk = key,
                dwFlags = up ? KEYEVENTF_KEYUP : 0,
                dwExtraInfo = InputSignature,
            },
        },
    };

    private static INPUT UnicodeKey(char character, bool up) => new()
    {
        type = INPUT_KEYBOARD,
        u = new INPUTUNION
        {
            ki = new KEYBDINPUT
            {
                wScan = character,
                dwFlags = KEYEVENTF_UNICODE | (up ? KEYEVENTF_KEYUP : 0),
                dwExtraInfo = InputSignature,
            },
        },
    };

    /// <summary>
    /// SendInput takes absolute coordinates as 0..65535 across the virtual desktop, not pixels.
    /// The -1 matters: without it the rightmost and bottom pixel columns are unreachable.
    /// </summary>
    private static int Normalize(int value, int origin, int size) =>
        size <= 1 ? 0 : (int)Math.Round((value - origin) * 65535.0 / (size - 1));

    private static Point Clamp(int x, int y)
    {
        Rectangle bounds = VirtualScreen;
        return new Point(
            Math.Clamp(x, bounds.Left, bounds.Right - 1),
            Math.Clamp(y, bounds.Top, bounds.Bottom - 1));
    }

    private static Point Midpoint(Point from, Point to) =>
        new((from.X + to.X) / 2, (from.Y + to.Y) / 2);

    private static (uint Down, uint Up) ButtonFlags(MouseButton button) => button switch
    {
        MouseButton.Left => (MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP),
        MouseButton.Right => (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP),
        MouseButton.Middle => (MOUSEEVENTF_MIDDLEDOWN, MOUSEEVENTF_MIDDLEUP),
        _ => throw new ArgumentOutOfRangeException(nameof(button), button, "Unknown mouse button."),
    };
}
