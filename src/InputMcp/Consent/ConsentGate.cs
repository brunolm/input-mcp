using InputMcp.Input;

namespace InputMcp.Consent;

internal sealed record ConsentDecision(bool Approved, string Source, string? Reason = null);

/// <summary>
/// Every input action passes through here. By default each one raises its own approval dialog;
/// the user can instead approve a bounded batch up front (a "session"), which is itself confirmed
/// through the same dialog with the scope spelled out.
/// </summary>
internal static class ConsentGate
{
    internal const int ConfirmationTimeoutSeconds = 45;
    private const int MaxSessionSeconds = 900;
    private const int MaxSessionActions = 200;

    /// <summary>Set only for automated testing — bypasses the dialog and is recorded as such in the audit log.</summary>
    private static readonly bool AutoApprove =
        Environment.GetEnvironmentVariable("INPUT_MCP_UNSAFE_AUTO_APPROVE") == "1";

    /// <summary>
    /// Serializes every action. This is what stops the model from clicking its own dialog: a
    /// confirmation is raised while holding the lock, so no other input tool can run meanwhile.
    /// </summary>
    private static readonly Lock Gate = new();

    private static Session? active;

    private sealed record Session(string Intent, DateTime ExpiresAt, int MaxActions)
    {
        internal int Used { get; set; }

        internal bool IsLive => DateTime.UtcNow < ExpiresAt && Used < MaxActions;

        internal int SecondsLeft => Math.Max(0, (int)(ExpiresAt - DateTime.UtcNow).TotalSeconds);
    }

    internal static bool IsAutoApproveEnabled => AutoApprove;

    /// <summary>Runs <paramref name="perform"/> only if this action is approved. Returns how it was approved.</summary>
    internal static ConsentDecision Execute(string action, string detail, Action perform)
    {
        lock (Gate)
        {
            ConsentDecision decision = Authorize(action, detail);

            if (!decision.Approved)
            {
                AuditLog.Write(action, decision);
                return decision;
            }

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

    internal static string Arm(string intent, int seconds, int maxActions)
    {
        if (string.IsNullOrWhiteSpace(intent))
        {
            throw new ArgumentException("Describe what the batch is for so the prompt can show it.", nameof(intent));
        }

        seconds = Math.Clamp(seconds, 10, MaxSessionSeconds);
        maxActions = Math.Clamp(maxActions, 1, MaxSessionActions);

        lock (Gate)
        {
            string detail = string.Join(Environment.NewLine,
                $"Stated purpose : {intent}",
                $"Valid for      : {seconds} seconds",
                $"Action limit   : {maxActions} input actions",
                "",
                "Approving skips the per-action prompt for that window only.",
                "Revoke at any time by asking Claude to disarm, or just wait for it to expire.");

            bool approved = AutoApprove || ConfirmationDialog.Confirm(
                "input-mcp — approve a batch of actions",
                "Approve UNPROMPTED mouse and keyboard control for a limited window?",
                detail,
                ConfirmationTimeoutSeconds);

            ConsentDecision decision = new(approved, AutoApprove ? "auto-approve (unsafe test mode)" : "dialog");
            AuditLog.Write($"arm({seconds}s, {maxActions} actions): {intent}", decision);

            if (!approved)
            {
                active = null;
                throw new InvalidOperationException(
                    "The user denied the batch approval. Individual actions will still prompt one at a time.");
            }

            active = new Session(intent, DateTime.UtcNow.AddSeconds(seconds), maxActions);
            return $"Armed for {seconds}s or {maxActions} actions, whichever comes first.";
        }
    }

    internal static string Disarm()
    {
        lock (Gate)
        {
            bool wasArmed = active is not null;
            active = null;
            AuditLog.Write("disarm", new ConsentDecision(true, "tool"));
            return wasArmed
                ? "Batch approval revoked. Every action will prompt again."
                : "Nothing was armed; every action already prompts.";
        }
    }

    internal static string Describe()
    {
        lock (Gate)
        {
            if (active is null || !active.IsLive)
            {
                active = null;
                return "not armed — every input action raises its own approval dialog";
            }

            return $"armed for {active.SecondsLeft}s / {active.MaxActions - active.Used} more actions "
                + $"(purpose: {active.Intent})";
        }
    }

    private static ConsentDecision Authorize(string action, string detail)
    {
        if (AutoApprove)
        {
            return new ConsentDecision(true, "auto-approve (unsafe test mode)");
        }

        if (active is not null)
        {
            if (active.IsLive)
            {
                active.Used++;
                return new ConsentDecision(true, $"armed batch ({active.MaxActions - active.Used} left)");
            }

            active = null;
        }

        bool approved = ConfirmationDialog.Confirm(
            "input-mcp — approve this action",
            action,
            detail,
            ConfirmationTimeoutSeconds);

        return approved
            ? new ConsentDecision(true, "dialog")
            : new ConsentDecision(false, "dialog", "The user denied this action.");
    }
}
