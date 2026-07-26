using System.ComponentModel;
using System.Drawing;
using ModelContextProtocol.Server;
using InputMcp.Consent;
using InputMcp.Input;

namespace InputMcp.Tools;

[McpServerToolType]
internal static class InputTools
{
    [McpServerTool(Name = "input_click", Title = "Click the mouse"), Description(
        """
        Clicks the mouse, optionally moving it first. Coordinates are virtual-desktop pixels — the
        same space screenshot-mcp reports — so a point read off a screenshot can be clicked directly.
        The user must approve this on a dialog before anything happens.
        """)]
    internal static string Click(
        [Description("""Which button: "left" (default), "right", or "middle".""")] string button = "left",
        [Description("X to move to first, in virtual-desktop pixels. Omit to click where the cursor already is.")] int? x = null,
        [Description("Y to move to first, in virtual-desktop pixels. Omit to click where the cursor already is.")] int? y = null,
        [Description("Number of clicks: 1 (default), 2 for a double-click, 3 for a triple-click.")] int count = 1)
    {
        MouseButton parsed = ParseButton(button);
        string where = x is not null && y is not null ? $"at {x},{y}" : $"at the cursor ({Describe(InputSynthesizer.CursorPosition)})";
        string action = $"{Name(count)} {parsed.ToString().ToLowerInvariant()}-click {where}";

        return Run(action, Context(), () => InputSynthesizer.Click(parsed, x, y, count));
    }

    [McpServerTool(Name = "input_move_mouse", Title = "Move the mouse"), Description(
        "Moves the mouse pointer to a point in virtual-desktop pixels without clicking. The user must approve this first.")]
    internal static string MoveMouse(
        [Description("X in virtual-desktop pixels.")] int x,
        [Description("Y in virtual-desktop pixels.")] int y)
    {
        return Run($"move the mouse to {x},{y}", Context(), () => InputSynthesizer.MoveMouse(x, y));
    }

    [McpServerTool(Name = "input_drag", Title = "Drag the mouse"), Description(
        "Presses the mouse at one point, moves to another, and releases — for sliders, selections, and drag-and-drop. The user must approve this first.")]
    internal static string Drag(
        [Description("Start X in virtual-desktop pixels.")] int fromX,
        [Description("Start Y in virtual-desktop pixels.")] int fromY,
        [Description("End X in virtual-desktop pixels.")] int toX,
        [Description("End Y in virtual-desktop pixels.")] int toY,
        [Description("""Which button to hold: "left" (default), "right", or "middle".""")] string button = "left")
    {
        MouseButton parsed = ParseButton(button);
        string action = $"drag with the {parsed.ToString().ToLowerInvariant()} button from {fromX},{fromY} to {toX},{toY}";

        return Run(action, Context(), () => InputSynthesizer.Drag(fromX, fromY, toX, toY, parsed));
    }

    [McpServerTool(Name = "input_scroll", Title = "Scroll the wheel"), Description(
        "Scrolls the mouse wheel. Positive scrolls up (or right when horizontal), negative scrolls down (or left). The user must approve this first.")]
    internal static string Scroll(
        [Description("Number of wheel clicks. Positive is up/right, negative is down/left.")] int clicks,
        [Description("Scroll horizontally instead of vertically.")] bool horizontal = false,
        [Description("X to move to first, in virtual-desktop pixels. Omit to scroll wherever the cursor is.")] int? x = null,
        [Description("Y to move to first, in virtual-desktop pixels. Omit to scroll wherever the cursor is.")] int? y = null)
    {
        if (clicks == 0)
        {
            throw new ArgumentException("A non-zero number of wheel clicks is required.", nameof(clicks));
        }

        string axis = horizontal ? (clicks > 0 ? "right" : "left") : (clicks > 0 ? "up" : "down");
        string where = x is not null && y is not null ? $" at {x},{y}" : string.Empty;

        return Run($"scroll {Math.Abs(clicks)} click(s) {axis}{where}", Context(),
            () => InputSynthesizer.Scroll(clicks, horizontal, x, y));
    }

    [McpServerTool(Name = "input_type_text", Title = "Type text"), Description(
        """
        Types literal text into whatever window currently has focus, as if typed on the keyboard.
        The full text is shown to the user for approval before a single character is sent. Newlines
        are sent as Enter. For shortcuts like ctrl+s use input_press_keys instead.
        """)]
    internal static string TypeText(
        [Description("The exact text to type. Shown verbatim on the approval dialog.")] string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            throw new ArgumentException("There is no text to type.", nameof(text));
        }

        string preview = text.Length > 500 ? text[..500] + "…" : text;
        string detail = string.Join(Environment.NewLine, Context(), string.Empty, "Text to type:", preview);

        return Run($"type {text.Length} character(s) into the focused window", detail,
            () => InputSynthesizer.TypeText(text));
    }

    [McpServerTool(Name = "input_press_keys", Title = "Press a key combination"), Description(
        """
        Presses a key or chord in the focused window, for example "enter", "ctrl+s", "alt+tab",
        "ctrl+shift+escape". Modifiers are ctrl, shift, alt, and win. The user must approve this first.
        """)]
    internal static string PressKeys(
        [Description("""The combination, for example "ctrl+s". One non-modifier key per call.""")] string keys)
    {
        KeyChord chord = KeyChord.Parse(keys);

        return Run($"press {chord.Display}", Context(), () => InputSynthesizer.PressChord(chord));
    }

    [McpServerTool(Name = "input_arm", Title = "Approve a batch of actions"), Description(
        """
        Asks the user to approve unprompted input for a bounded window, so a multi-step task does not
        raise a dialog per action. The user sees the stated purpose, the duration, and the action cap
        on one dialog and must approve it. Only use this when the user has asked for a run of actions;
        prefer the default per-action prompting otherwise.
        """)]
    internal static string Arm(
        [Description("What the batch is for. Shown to the user verbatim — be specific and honest.")] string intent,
        [Description("How long the approval lasts, in seconds. Default 120, maximum 900.")] int seconds = 120,
        [Description("Maximum number of input actions the approval covers. Default 25, maximum 200.")] int maxActions = 25)
    {
        return ConsentGate.Arm(intent, seconds, maxActions);
    }

    [McpServerTool(Name = "input_disarm", Title = "Revoke batch approval"), Description(
        "Revokes any active batch approval immediately, so every later action prompts again.")]
    internal static string Disarm() => ConsentGate.Disarm();

    [McpServerTool(Name = "input_status", Title = "Show input status"), Description(
        """
        Reports the cursor position, the focused window, the virtual-desktop bounds, and whether a
        batch approval is currently active. Read-only — it never prompts and never sends input.
        """)]
    internal static string Status()
    {
        Rectangle bounds = InputSynthesizer.VirtualScreen;

        return string.Join(Environment.NewLine,
            $"consent    : {ConsentGate.Describe()}",
            $"cursor     : {Describe(InputSynthesizer.CursorPosition)}",
            $"focused    : {InputSynthesizer.DescribeForegroundWindow()}",
            $"desktop    : {bounds.Width}x{bounds.Height} at {bounds.X},{bounds.Y}",
            $"audit log  : {AuditLog.Path}");
    }

    private static string Run(string action, string detail, Action perform)
    {
        ConsentDecision decision = ConsentGate.Execute(action, detail, perform);

        if (!decision.Approved)
        {
            throw new InvalidOperationException(
                $"Denied by the user: {action}. Nothing was sent. Do not retry unless the user asks again.");
        }

        return $"Done ({decision.Source}): {action}.";
    }

    /// <summary>Shown on the dialog so the user can see where the input would land before approving.</summary>
    private static string Context() => string.Join(Environment.NewLine,
        $"Focused window : {InputSynthesizer.DescribeForegroundWindow()}",
        $"Cursor now     : {Describe(InputSynthesizer.CursorPosition)}");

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
