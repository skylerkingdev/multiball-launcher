using System.Diagnostics;

namespace Multiball.Watch;

enum SafeChoice { TryAgain, RestartPc, Desktop, Stopped }

/// <summary>
/// Shown instead of restarting forever: a plain full-screen window on the backglass with four choices, usable with
/// the cabinet buttons (flippers move, Start chooses) as well as mouse and keyboard.
/// </summary>
sealed class SafeScreen : Form
{
    SafeChoice _choice = SafeChoice.Desktop;
    readonly List<Button> _buttons = new();
    readonly Label _status;

    SafeScreen(string reason)
    {
        AutoScaleMode = AutoScaleMode.None; // sizes below are in pixels, worked out from the bounds
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = Program.SafeScreenBounds();
        BackColor = Color.FromArgb(16, 16, 22);
        ForeColor = Color.White;
        TopMost = true;
        KeyPreview = true;
        float scale = Bounds.Height / 1080f;
        Font F(float size, FontStyle style = FontStyle.Regular) => new("Segoe UI", size * scale, style, GraphicsUnit.Pixel);

        var title = new Label { Text = "Multiball Launcher needs a hand", Font = F(64, FontStyle.Bold), AutoSize = true };
        var text = new Label
        {
            Text = $"It stopped 3 times in 10 minutes (last: {reason}), so it is not restarting by itself.\n" +
                   "Try again, restart the cabinet, or go to the Windows desktop. A report helps find the cause.",
            Font = F(30), ForeColor = Color.FromArgb(200, 200, 210), AutoSize = true, MaximumSize = new Size((int)(Bounds.Width * 0.85), 0),
        };
        _status = new Label { Font = F(26), ForeColor = Color.FromArgb(235, 110, 40), AutoSize = true };
        var panel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, BackColor = BackColor, WrapContents = false };
        panel.Controls.Add(title);
        panel.Controls.Add(text);
        foreach (var (label, choice) in new[] { ("Try again", SafeChoice.TryAgain), ("Restart the cabinet", SafeChoice.RestartPc), ("Windows desktop", SafeChoice.Desktop) })
            AddButton(panel, label, F(36, FontStyle.Bold), () => { _choice = choice; Close(); });
        AddButton(panel, "Save a report", F(36, FontStyle.Bold), SaveReport);
        panel.Controls.Add(_status);
        Controls.Add(panel);
        Load += (_, _) =>
        {
            panel.Location = new Point((ClientSize.Width - panel.Width) / 2, (ClientSize.Height - panel.Height) / 2);
            _buttons[0].Focus();
            Activate();
        };
    }

    void AddButton(Control parent, string text, Font font, Action click)
    {
        var b = new Button
        {
            Text = text, Font = font, AutoSize = true, FlatStyle = FlatStyle.Flat, ForeColor = Color.White,
            BackColor = Color.FromArgb(40, 40, 52), Margin = new Padding(0, (int)(font.Size * 0.4f), 0, 0), MinimumSize = new Size((int)(font.Size * 14), 0),
        };
        b.FlatAppearance.BorderColor = Color.FromArgb(235, 110, 40);
        b.GotFocus += (_, _) => b.BackColor = Color.FromArgb(235, 110, 40);
        b.LostFocus += (_, _) => b.BackColor = Color.FromArgb(40, 40, 52);
        b.Click += (_, _) => click();
        _buttons.Add(b);
        parent.Controls.Add(b);
    }

    void SaveReport()
    {
        try
        {
            var app = Path.Combine(AppContext.BaseDirectory, "multiball.exe");
            using var p = Process.Start(new ProcessStartInfo(app, "report") { UseShellExecute = false, CreateNoWindow = true })!;
            p.WaitForExit(60000);
            _status.Text = p.ExitCode == 0 ? "Report saved on the desktop. Attach it to an issue at github.com/skylerkingdev/multiball-launcher/issues" : "The report could not be written (see the log).";
        }
        catch (Exception e) { _status.Text = $"The report could not be written: {e.Message}"; }
    }

    // Cabinet buttons: flippers (Shift) and magna saves (Ctrl) move, Start (1) or Enter chooses.
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        int i = _buttons.FindIndex(b => b.Focused);
        switch (keyData & Keys.KeyCode)
        {
            case Keys.ShiftKey or Keys.LShiftKey or Keys.Up or Keys.Left when (keyData & Keys.KeyCode) != Keys.ShiftKey || IsLeft(msg):
                _buttons[(i - 1 + _buttons.Count) % _buttons.Count].Focus(); return true;
            case Keys.ShiftKey or Keys.RShiftKey or Keys.Down or Keys.Right or Keys.Tab:
                _buttons[(i + 1) % _buttons.Count].Focus(); return true;
            case Keys.D1 or Keys.Enter or Keys.Space:
                if (i >= 0) _buttons[i].PerformClick(); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // WM_KEYDOWN for Shift carries the scan code in bits 16-23: 0x2A is the left Shift, 0x36 the right one.
    static bool IsLeft(Message msg) => (((long)msg.LParam >> 16) & 0xFF) == 0x2A;

    public static SafeChoice Show(string reason, WaitHandle stop)
    {
        // Real pixels on every screen: the bounds come from the app's settings (physical pixels) and the fonts and
        // layout are sized from them, so Windows must not scale the window again at 150% or 200%. Before any window
        // exists (a second showing keeps the mode the first one set).
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        using var form = new SafeScreen(reason);
        using var timer = new System.Windows.Forms.Timer { Interval = 500 };
        timer.Tick += (_, _) => { if (stop.WaitOne(0)) { form._choice = SafeChoice.Stopped; form.Close(); } };
        timer.Start();
        Application.Run(form);
        return form._choice;
    }
}
