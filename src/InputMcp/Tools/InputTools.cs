using System.ComponentModel;
using System.Drawing;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using InputMcp.Input;

namespace InputMcp.Tools;

[McpServerToolType]
internal static class InputTools
{
    private const int MaxRepeat = 1000;
    private const int MaxSteps = 500;
    private const int MaxHoldMs = 10000;

    [McpServerTool(Name = "input_click", Title = "Click the mouse"), Description(
        """
        Clicks the mouse, optionally moving it first. Coordinates are virtual-desktop pixels — the
        same space screenshot-mcp reports — so a point read off a screenshot can be clicked directly.
        """)]
    internal static CallToolResult Click(
        [Description("""Which button: "left" (default), "right", or "middle".""")] string button = "left",
        [Description("X to move to first, in virtual-desktop pixels. Omit to click where the cursor already is.")] int? x = null,
        [Description("Y to move to first, in virtual-desktop pixels. Omit to click where the cursor already is.")] int? y = null,
        [Description("Number of clicks: 1 (default), 2 for a double-click, 3 for a triple-click.")] int count = 1,
        [Description("Repeat the whole click this many times, 1 by default. The user can still stop it partway.")] int repeat = 1,
        [Description("Milliseconds to wait between repeats. Default 30.")] int intervalMs = 30,
        [Description("Milliseconds to hold the button down before releasing. Default 0 sends press and release together; raise it (50–150) for games and apps that ignore instant clicks.")] int holdMs = 0)
    {
        return Run(() =>
        {
            if (repeat is < 1 or > MaxRepeat)
            {
                throw new ArgumentException($"Repeat has to be between 1 and {MaxRepeat}.", nameof(repeat));
            }

            if (intervalMs < 0)
            {
                throw new ArgumentException("The interval between repeats cannot be negative.", nameof(intervalMs));
            }

            if (holdMs is < 0 or > MaxHoldMs)
            {
                throw new ArgumentException($"The hold has to be between 0 and {MaxHoldMs}ms.", nameof(holdMs));
            }

            MouseButton parsed = ParseButton(button);
            string name = parsed.ToString().ToLowerInvariant();
            string where = x is not null && y is not null
                ? $"at {x},{y}"
                : $"at the cursor ({Describe(InputSynthesizer.CursorPosition)})";

            Repeat(repeat, intervalMs, "clicks", _ => InputSynthesizer.Click(parsed, x, y, count, holdMs));

            string held = holdMs > 0 ? $", held {holdMs}ms" : string.Empty;
            return repeat == 1
                ? $"{Name(count)} {name}-click {where}{held}"
                : $"{repeat} {name}-clicks {where}, {intervalMs}ms apart{held}";
        });
    }

    [McpServerTool(Name = "input_mouse_down", Title = "Press a mouse button"), Description(
        """
        Presses a mouse button and leaves it held, optionally moving first. Pair with input_mouse_up —
        the button stays down until released, so always release it, even after an error in between.
        """)]
    internal static CallToolResult MouseDown(
        [Description("""Which button: "left" (default), "right", or "middle".""")] string button = "left",
        [Description("X to move to first, in virtual-desktop pixels. Omit to press where the cursor already is.")] int? x = null,
        [Description("Y to move to first, in virtual-desktop pixels. Omit to press where the cursor already is.")] int? y = null)
    {
        return Run(() =>
        {
            MouseButton parsed = ParseButton(button);
            InputSynthesizer.PressButton(parsed, x, y);
            return $"pressed the {parsed.ToString().ToLowerInvariant()} button at {Describe(InputSynthesizer.CursorPosition)}";
        });
    }

    [McpServerTool(Name = "input_mouse_up", Title = "Release a mouse button"), Description(
        "Releases a mouse button pressed with input_mouse_down, optionally moving first so the release lands elsewhere.")]
    internal static CallToolResult MouseUp(
        [Description("""Which button: "left" (default), "right", or "middle".""")] string button = "left",
        [Description("X to move to first, in virtual-desktop pixels. Omit to release where the cursor already is.")] int? x = null,
        [Description("Y to move to first, in virtual-desktop pixels. Omit to release where the cursor already is.")] int? y = null)
    {
        return Run(() =>
        {
            MouseButton parsed = ParseButton(button);
            InputSynthesizer.ReleaseButton(parsed, x, y);
            return $"released the {parsed.ToString().ToLowerInvariant()} button at {Describe(InputSynthesizer.CursorPosition)}";
        });
    }

    [McpServerTool(Name = "input_move_mouse", Title = "Move the mouse"), Description(
        """
        Moves the mouse pointer to a point in virtual-desktop pixels without clicking. Raise steps to
        travel there gradually instead of jumping, for hover effects and anything that ignores a
        pointer that teleports.
        """)]
    internal static CallToolResult MoveMouse(
        [Description("X in virtual-desktop pixels.")] int x,
        [Description("Y in virtual-desktop pixels.")] int y,
        [Description("How many steps to divide the journey into. 1 (default) jumps straight there.")] int steps = 1,
        [Description("Milliseconds to wait between steps. Default 10.")] int intervalMs = 10)
    {
        return Run(() =>
        {
            if (steps is < 1 or > MaxSteps)
            {
                throw new ArgumentException($"Steps has to be between 1 and {MaxSteps}.", nameof(steps));
            }

            if (intervalMs < 0)
            {
                throw new ArgumentException("The interval between steps cannot be negative.", nameof(intervalMs));
            }

            Point from = InputSynthesizer.CursorPosition;
            Point to = new(x, y);

            Repeat(steps, intervalMs, "steps", step =>
            {
                Point next = Interpolate(from, to, step + 1, steps);
                InputSynthesizer.MoveMouse(next.X, next.Y);
            });

            return steps == 1
                ? $"moved the mouse to {x},{y}"
                : $"moved the mouse to {x},{y} over {steps} steps, {intervalMs}ms apart";
        });
    }

    [McpServerTool(Name = "input_drag", Title = "Drag the mouse"), Description(
        "Presses the mouse at one point, moves to another, and releases — for sliders, selections, and drag-and-drop.")]
    internal static CallToolResult Drag(
        [Description("Start X in virtual-desktop pixels.")] int fromX,
        [Description("Start Y in virtual-desktop pixels.")] int fromY,
        [Description("End X in virtual-desktop pixels.")] int toX,
        [Description("End Y in virtual-desktop pixels.")] int toY,
        [Description("""Which button to hold: "left" (default), "right", or "middle".""")] string button = "left")
    {
        return Run(() =>
        {
            MouseButton parsed = ParseButton(button);
            InputSynthesizer.Drag(fromX, fromY, toX, toY, parsed);
            return $"dragged with the {parsed.ToString().ToLowerInvariant()} button from {fromX},{fromY} to {toX},{toY}";
        });
    }

    [McpServerTool(Name = "input_scroll", Title = "Scroll the wheel"), Description(
        "Scrolls the mouse wheel. Positive scrolls up (or right when horizontal), negative scrolls down (or left).")]
    internal static CallToolResult Scroll(
        [Description("Number of wheel clicks. Positive is up/right, negative is down/left.")] int clicks,
        [Description("Scroll horizontally instead of vertically.")] bool horizontal = false,
        [Description("X to move to first, in virtual-desktop pixels. Omit to scroll wherever the cursor is.")] int? x = null,
        [Description("Y to move to first, in virtual-desktop pixels. Omit to scroll wherever the cursor is.")] int? y = null)
    {
        return Run(() =>
        {
            if (clicks == 0)
            {
                throw new ArgumentException("A non-zero number of wheel clicks is required.", nameof(clicks));
            }

            string axis = horizontal ? (clicks > 0 ? "right" : "left") : (clicks > 0 ? "up" : "down");
            string where = x is not null && y is not null ? $" at {x},{y}" : string.Empty;

            InputSynthesizer.Scroll(clicks, horizontal, x, y);
            return $"scrolled {Math.Abs(clicks)} click(s) {axis}{where}";
        });
    }

    [McpServerTool(Name = "input_type_text", Title = "Type text"), Description(
        """
        Types literal text into whatever window currently has focus, as if typed on the keyboard.
        Newlines are sent as Enter. For shortcuts like ctrl+s use input_press_keys instead.
        """)]
    internal static CallToolResult TypeText(
        [Description("The exact text to type.")] string text)
    {
        return Run(() =>
        {
            if (string.IsNullOrEmpty(text))
            {
                throw new ArgumentException("There is no text to type.", nameof(text));
            }

            string target = InputSynthesizer.DescribeForegroundWindow();
            InputSynthesizer.TypeText(text);
            return $"typed {text.Length} character(s) into {target}";
        });
    }

    [McpServerTool(Name = "input_press_keys", Title = "Press a key combination"), Description(
        """
        Presses a key or chord in the focused window, for example "enter", "ctrl+s", "alt+tab",
        "ctrl+shift+escape". Modifiers are ctrl, shift, alt, and win.
        """)]
    internal static CallToolResult PressKeys(
        [Description("""The combination, for example "ctrl+s". One non-modifier key per call.""")] string keys)
    {
        return Run(() =>
        {
            KeyChord chord = KeyChord.Parse(keys);
            InputSynthesizer.PressChord(chord);
            return $"pressed {chord.Display}";
        });
    }

    [McpServerTool(Name = "input_status", Title = "Show pointer and screen state"), Description(
        """
        Reports the cursor position, the focused window, and the virtual-desktop bounds. Read-only —
        it never sends input. Useful for working out where a click will land.
        """)]
    internal static string Status()
    {
        Rectangle bounds = InputSynthesizer.VirtualScreen;

        return string.Join(Environment.NewLine,
            $"cursor  : {Describe(InputSynthesizer.CursorPosition)}",
            $"focused : {InputSynthesizer.DescribeForegroundWindow()}",
            $"desktop : {bounds.Width}x{bounds.Height} at {bounds.X},{bounds.Y}",
            $"guard   : {UserActivityGuard.Describe()}");
    }

    [McpServerTool(Name = "input_resume", Title = "Resume halted input"), Description(
        """
        Clears a halt raised by the user touching the mouse or keyboard, arming the input tools again.
        The halt means the user intervened on purpose, so ask them before calling this.
        """)]
    internal static string Resume() => $"Done: {UserActivityGuard.Resume()}.";

    /// <summary>
    /// Reports the outcome as text the caller can act on. Letting the exception escape would surface
    /// only "an error occurred", hiding whether the input was rejected, malformed, or genuinely failed.
    /// </summary>
    private static CallToolResult Run(Func<string> perform)
    {
        try
        {
            UserActivityGuard.EnsureClear();
            return new CallToolResult { Content = [new TextContentBlock { Text = $"Done: {perform()}." }] };
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return new CallToolResult
            {
                IsError = true,
                Content = [new TextContentBlock { Text = exception.Message }],
            };
        }
    }

    /// <summary>
    /// Performs an action a number of times, re-reading the halt between iterations. Run checks once,
    /// before the first pass, which is enough only while a call lasts a few milliseconds — anything
    /// repeated runs for as long as it is told to, and has to stay interruptible throughout.
    /// </summary>
    private static void Repeat(int times, int intervalMs, string noun, Action<int> perform)
    {
        for (int done = 0; done < times; done++)
        {
            string? halt = UserActivityGuard.HaltReason;
            if (halt is not null)
            {
                throw new InvalidOperationException(
                    $"Stopped after {done} of {times} {noun} because {halt}. "
                    + "The user interrupted deliberately — ask before calling input_resume.");
            }

            if (done > 0)
            {
                Thread.Sleep(intervalMs);
            }

            perform(done);
        }
    }

    private static Point Interpolate(Point from, Point to, int step, int steps) => new(
        from.X + (int)Math.Round((to.X - from.X) * (double)step / steps),
        from.Y + (int)Math.Round((to.Y - from.Y) * (double)step / steps));

    private static string Describe(Point point) => $"{point.X},{point.Y}";

    private static MouseButton ParseButton(string button) => button.ToLowerInvariant() switch
    {
        "left" => MouseButton.Left,
        "right" => MouseButton.Right,
        "middle" => MouseButton.Middle,
        _ => throw new ArgumentException($"""Unknown button "{button}". Use "left", "right", or "middle".""", nameof(button)),
    };

    private static string Name(int count) => count switch
    {
        1 => "single",
        2 => "double",
        3 => "triple",
        _ => $"{count}x",
    };
}
