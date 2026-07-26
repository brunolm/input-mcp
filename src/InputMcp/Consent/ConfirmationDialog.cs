using System.Drawing;
using System.Windows.Forms;

namespace InputMcp.Consent;

/// <summary>
/// The native, always-on-top prompt shown when Claude asks to be granted input control. It runs on
/// its own STA thread and defaults to Deny — on a timeout, on Escape, and on the window being
/// closed. Nothing here can be answered by the model: input tools are serialized behind the same
/// lock that shows this dialog, so no synthetic click can reach it while it is open.
/// </summary>
internal static class ConfirmationDialog
{
    internal static bool Confirm(string title, string action, string detail, int timeoutSeconds)
    {
        bool approved = false;

        Thread thread = new(() => approved = Show(title, action, detail, timeoutSeconds));
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        return approved;
    }

    private static bool Show(string title, string action, string detail, int timeoutSeconds)
    {
        int remaining = timeoutSeconds;

        using Form form = new()
        {
            Text = title,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterScreen,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = true,
            TopMost = true,
            ClientSize = new Size(520, 250),
            Font = new Font("Segoe UI", 9F),
        };

        Label heading = new()
        {
            Text = "Claude is asking to control your mouse and keyboard.",
            Location = new Point(16, 16),
            Size = new Size(488, 24),
            AutoEllipsis = true,
            Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
        };

        TextBox body = new()
        {
            Text = $"{action}{Environment.NewLine}{Environment.NewLine}{detail}",
            Location = new Point(16, 46),
            Size = new Size(488, 120),
            Multiline = true,
            ReadOnly = true,
            BackColor = SystemColors.Control,
            BorderStyle = BorderStyle.FixedSingle,
            Font = new Font("Consolas", 9F),
            ScrollBars = ScrollBars.Vertical,
            TabStop = false,
        };

        Label countdown = new()
        {
            Location = new Point(16, 178),
            Size = new Size(300, 20),
            ForeColor = SystemColors.GrayText,
        };

        Button deny = new()
        {
            Text = "&Deny",
            DialogResult = DialogResult.Cancel,
            Location = new Point(316, 200),
            Size = new Size(90, 30),
        };

        Button allow = new()
        {
            Text = "&Allow",
            DialogResult = DialogResult.OK,
            Location = new Point(414, 200),
            Size = new Size(90, 30),
        };

        // Deny is both the default button and the Escape action, so a reflexive Enter or Esc is safe.
        form.Controls.AddRange([heading, body, countdown, deny, allow]);
        form.AcceptButton = deny;
        form.CancelButton = deny;

        using System.Windows.Forms.Timer timer = new() { Interval = 1000 };
        timer.Tick += (_, _) =>
        {
            remaining--;
            countdown.Text = $"Denying automatically in {remaining}s...";

            if (remaining <= 0)
            {
                timer.Stop();
                form.DialogResult = DialogResult.Cancel;
                form.Close();
            }
        };

        countdown.Text = $"Denying automatically in {remaining}s...";

        form.Shown += (_, _) =>
        {
            timer.Start();
            form.Activate();
            deny.Focus();
        };

        return form.ShowDialog() == DialogResult.OK;
    }
}
