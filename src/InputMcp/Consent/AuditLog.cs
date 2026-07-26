namespace InputMcp.Consent;

/// <summary>
/// Append-only record of every action this server was asked to take and how it was resolved.
/// Best-effort: a logging failure must never block or mask the consent decision itself.
/// </summary>
internal static class AuditLog
{
    private static readonly Lock Sync = new();

    internal static string Path { get; } = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "input-mcp",
        "audit.log");

    internal static void Write(string action, ConsentDecision decision)
    {
        string verdict = decision.Approved ? "ALLOW" : "DENY ";
        string reason = decision.Reason is null ? string.Empty : $" — {decision.Reason}";
        string line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {verdict} [{decision.Source}] {action}{reason}";

        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
                File.AppendAllLines(Path, [line]);
            }
        }
        catch (IOException)
        {
            // Auditing is best-effort; never let it break the action path.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
