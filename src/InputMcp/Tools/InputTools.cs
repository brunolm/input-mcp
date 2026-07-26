using System.ComponentModel;
using System.Drawing;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using InputMcp.Consent;
using InputMcp.Input;

namespace InputMcp.Tools;

[McpServerToolType]
internal static class InputTools
{
    [McpServerTool(Name = "input_enable", Title = "Enable mouse and keyboard control"), Description(
        """
        Asks the user to hand over mouse and keyboard control for a fixed number of minutes. This
        raises a dialog only they can approve. Every other input tool refuses until they do.

        Call this only when the user has asked for something that needs input control — never on your
        own initiative, and never to retry after a refusal.
        """)]
    internal static string Enable(
        [Description("What the control is for. Shown to the user verbatim — be specific and honest.")]
        string intent,
        [Description("How long control lasts, in minutes. Default 30, maximum 480.")]
        int minutes = ConsentGate.DefaultMinutes,
        [Description("Optional cap on the number of actions. 0 (default) means no cap; the timer is the limit.")]
        int maxActions = 0)
    {
        return ConsentGate.Enable(intent, minutes, maxActions);
    }

    [McpServerTool(Name = "input_disable", Title = "Disable mouse and keyboard control"), Description(
        "Turns input control off immediately. Safe to call at any time — it only ever removes access.")]
    internal static string Disable() => ConsentGate.Disable();

    [McpServerTool(Name = "input_status", Title = "Show input status"), Description(
        """
        Reports whether input control is currently enabled and for how much longer, plus the cursor
        position, the focused window, and the virtual-desktop bounds. Read-only — it never sends input.
        """)]
    internal static string Status()
    {
        Rectangle bounds = InputSynthesizer.VirtualScreen;

        return string.Join(Environment.NewLine,
            $"input      : {ConsentGate.Describe()}",
            $"cursor     : {Describe(InputSynthesizer.CursorPosition)}",
            $"focused    : {InputSynthesizer.DescribeForegroundWindow()}",
            $"desktop    : {bounds.Width}x{bounds.Height} at {bounds.X},{bounds.Y}",
            $"audit log  : {AuditLog.Path}");
    }

    [McpServerTool(Name = "input_click", Title = "Click the mouse"), Description(
        """
        Clicks the mouse, optionally moving it first. Coordinates are virtual-desktop pixels — the
        same space screenshot-mcp reports — so a point read off a screenshot can be clicked directly.
        Requires input control to be enabled first.
        """)]
    internal static CallToolResult Click(
        [Description("""Which button: "left" (default), "right", or "middle".""")] string button = "left",
        [Description("X to move to first, in virtual-desktop pixels. Omit to click where the cursor already is.")] int? x = null,
        [Description("Y to move to first, in virtual-desktop pixels. Omit to click where the cursor already is.")] int? y = null,
        [Description("Number of clicks: 1 (default), 2 for a double-click, 3 for a triple-click.")] int count = 1)
    {
        return Run(() =>
        {
            MouseButton parsed = ParseButton(button);
            string where = x is not null && y is not null
                ? $"at {x},{y}"
                : $"at the cursor ({Describe(InputSynthesizer.CursorPosition)})";

            return ($"{Name(count)} {parsed.ToString().ToLowerInvariant()}-click {where}",
                () => InputSynthesizer.Click(parsed, x, y, count));
        });
    }

    [McpServerTool(Name = "input_move_mouse", Title = "Move the mouse"), Description(
        "Moves the mouse pointer to a point in virtual-desktop pixels without clicking. Requires input control to be enabled first.")]
    internal static CallToolResult MoveMouse(
        [Description("X in virtual-desktop pixels.")] int x,
        [Description("Y in virtual-desktop pixels.")] int y)
    {
        return Run(() => ($"move the mouse to {x},{y}", () => InputSynthesizer.MoveMouse(x, y)));
    }

    [McpServerTool(Name = "input_drag", Title = "Drag the mouse"), Description(
        "Presses the mouse at one point, moves to another, and releases — for sliders, selections, and drag-and-drop. Requires input control to be enabled first.")]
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

            return ($"drag with the {parsed.ToString().ToLowerInvariant()} button from {fromX},{fromY} to {toX},{toY}",
                () => InputSynthesizer.Drag(fromX, fromY, toX, toY, parsed));
        });
    }

    [McpServerTool(Name = "input_scroll", Title = "Scroll the wheel"), Description(
        "Scrolls the mouse wheel. Positive scrolls up (or right when horizontal), negative scrolls down (or left). Requires input control to be enabled first.")]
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

            return ($"scroll {Math.Abs(clicks)} click(s) {axis}{where}",
                () => InputSynthesizer.Scroll(clicks, horizontal, x, y));
        });
    }

    [McpServerTool(Name = "input_type_text", Title = "Type text"), Description(
        """
        Types literal text into whatever window currently has focus, as if typed on the keyboard.
        Newlines are sent as Enter. For shortcuts like ctrl+s use input_press_keys instead.
        Requires input control to be enabled first.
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

            string preview = text.Length > 60 ? text[..60] + "…" : text;

            return ($"type {text.Length} character(s) into {InputSynthesizer.DescribeForegroundWindow()}: \"{preview}\"",
                () => InputSynthesizer.TypeText(text));
        });
    }

    [McpServerTool(Name = "input_press_keys", Title = "Press a key combination"), Description(
        """
        Presses a key or chord in the focused window, for example "enter", "ctrl+s", "alt+tab",
        "ctrl+shift+escape". Modifiers are ctrl, shift, alt, and win. Requires input control to be
        enabled first.
        """)]
    internal static CallToolResult PressKeys(
        [Description("""The combination, for example "ctrl+s". One non-modifier key per call.""")] string keys)
    {
        return Run(() =>
        {
            KeyChord chord = KeyChord.Parse(keys);

            return ($"press {chord.Display}", () => InputSynthesizer.PressChord(chord));
        });
    }

    /// <summary>
    /// Describes the action, runs it through the gate, and reports the outcome as text the caller
    /// can act on. Letting the exception escape would surface only "an error occurred", which hides
    /// the difference between "you are not enabled" and a genuine failure.
    /// </summary>
    private static CallToolResult Run(Func<(string Action, Action Perform)> describe)
    {
        try
        {
            (string action, Action perform) = describe();
            ConsentDecision decision = ConsentGate.Execute(action, perform);

            return decision.Approved
                ? Text($"Done: {action}. ({decision.Source})")
                : Error($"Refused: {action}. Nothing was sent. {decision.Reason}");
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            return Error(exception.Message);
        }
    }

    private static CallToolResult Text(string message) =>
        new() { Content = [new TextContentBlock { Text = message }] };

    private static CallToolResult Error(string message) =>
        new() { IsError = true, Content = [new TextContentBlock { Text = message }] };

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
