namespace InputMcp.Consent;

internal sealed record ConsentDecision(bool Approved, string Source, string? Reason = null);

/// <summary>
/// Input is off until the user turns it on. Enabling raises one approval dialog and opens a
/// time-boxed window; while that window is open, actions run with no further prompting. When it is
/// closed, actions are refused outright rather than prompting — a disabled server never interrupts.
/// </summary>
internal static class ConsentGate
{
    internal const int DefaultMinutes = 30;

    private const int ConfirmationTimeoutSeconds = 60;
    private const int MaxMinutes = 480;

    /// <summary>Set only for automated testing — bypasses the dialog and is recorded as such in the audit log.</summary>
    private static readonly bool AutoApprove =
        Environment.GetEnvironmentVariable("INPUT_MCP_UNSAFE_AUTO_APPROVE") == "1";

    /// <summary>
    /// Serializes every action. This is what stops the model from clicking its own dialog: the
    /// enable prompt is raised while holding the lock, so no input tool can run meanwhile.
    /// </summary>
    private static readonly Lock Gate = new();

    /// <summary>Deliberately in-memory: a restarted server comes back disabled rather than silently armed.</summary>
    private static Window? active;

    private sealed record Window(string Intent, DateTime ExpiresAt, int MaxActions)
    {
        internal int Used { get; set; }

        internal bool IsOpen => DateTime.UtcNow < ExpiresAt && (MaxActions == 0 || Used < MaxActions);

        internal int SecondsLeft => Math.Max(0, (int)(ExpiresAt - DateTime.UtcNow).TotalSeconds);
    }

    internal static bool IsAutoApproveEnabled => AutoApprove;

    /// <summary>Runs <paramref name="perform"/> only while input is enabled. Never prompts.</summary>
    internal static ConsentDecision Execute(string action, Action perform)
    {
        lock (Gate)
        {
            if (!IsOpen(out Window? window))
            {
                ConsentDecision refused = new(false, "disabled", DisabledMessage);
                AuditLog.Write(action, refused);
                return refused;
            }

            window!.Used++;
            ConsentDecision decision = new(true, $"enabled, {window.SecondsLeft}s left");

            try
            {
                perform();
            }
            catch (Exception exception)
            {
                AuditLog.Write(action, decision with { Reason = $"failed: {exception.Message}" });
                throw;
            }

            AuditLog.Write(action, decision);
            return decision;
        }
    }

    internal static string Enable(string intent, int minutes, int maxActions)
    {
        if (string.IsNullOrWhiteSpace(intent))
        {
            throw new ArgumentException("Describe what the control is for so the prompt can show it.", nameof(intent));
        }

        minutes = Math.Clamp(minutes, 1, MaxMinutes);
        maxActions = Math.Max(0, maxActions);

        lock (Gate)
        {
            string cap = maxActions == 0 ? "no limit" : $"{maxActions} actions";
            string detail = string.Join(Environment.NewLine,
                $"Stated purpose : {intent}",
                $"Stays on for   : {minutes} minute(s)",
                $"Action limit   : {cap}",
                "",
                "While this window is open, Claude can move the mouse, click, drag, scroll, and type",
                "WITHOUT asking again. It turns itself off when the timer runs out.",
                "",
                "Revoke early by asking Claude to disable input.");

            bool approved = AutoApprove || ConfirmationDialog.Confirm(
                "input-mcp — grant mouse and keyboard control",
                $"Let Claude control your mouse and keyboard for {minutes} minute(s)?",
                detail,
                ConfirmationTimeoutSeconds);

            ConsentDecision decision = new(approved, AutoApprove ? "auto-approve (unsafe test mode)" : "dialog");
            AuditLog.Write($"enable({minutes}m, {cap}): {intent}", decision);

            if (!approved)
            {
                active = null;
                throw new InvalidOperationException(
                    "The user declined. Input stays disabled — do not retry unless they ask for it.");
            }

            active = new Window(intent, DateTime.UtcNow.AddMinutes(minutes), maxActions);
            return $"Input enabled for {minutes} minute(s) ({cap}). Actions will not prompt again until it expires.";
        }
    }

    internal static string Disable()
    {
        lock (Gate)
        {
            bool wasOpen = IsOpen(out _);
            active = null;
            AuditLog.Write("disable", new ConsentDecision(true, "tool"));
            return wasOpen ? "Input disabled." : "Input was already disabled.";
        }
    }

    internal static string Describe()
    {
        lock (Gate)
        {
            if (!IsOpen(out Window? window))
            {
                return "DISABLED — input tools will refuse until the user enables them";
            }

            string cap = window!.MaxActions == 0
                ? $"{window.Used} used"
                : $"{window.MaxActions - window.Used} of {window.MaxActions} left";

            return $"ENABLED — {window.SecondsLeft}s remaining, {cap} (purpose: {window.Intent})";
        }
    }

    internal static string DisabledMessage =>
        "Input is disabled. Ask the user whether to enable it, then call input_enable — that raises "
        + "a dialog only they can approve. Do not call it on your own initiative.";

    private static bool IsOpen(out Window? window)
    {
        if (active is not null && !active.IsOpen)
        {
            active = null;
        }

        window = active;
        return active is not null;
    }
}
