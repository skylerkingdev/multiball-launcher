using System.Diagnostics;

namespace Multiball.Watch;

enum SafeChoice { TryAgain, RestartPc, Desktop, Stopped }

/// <summary>The keys of the wheel's buttons, from its settings: the ones it starts with when they cannot be read.</summary>
sealed record WheelKeys(HashSet<string> Previous, HashSet<string> Next, HashSet<string> Choose)
{
    public static WheelKeys Load() => Read(Path.Combine(Multiball.Core.DataFolder.DefaultRoot(), "settings.json"));

    internal static WheelKeys Read(string settingsFile)
    {
        var keys = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Left"] = new() { "Left Shift" }, ["Right"] = new() { "Right Shift" }, ["PrevPage"] = new() { "Left Ctrl" },
            ["NextPage"] = new() { "Right Ctrl" }, ["Start"] = new() { "1" },
        };
        try
        {
            if (File.Exists(settingsFile))
            {
                using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(settingsFile));
                if (doc.RootElement.TryGetProperty("keys", out var k) && k.ValueKind == System.Text.Json.JsonValueKind.Object)
                    foreach (var button in k.EnumerateObject())
                        keys[button.Name] = button.Value.EnumerateArray().Select(v => v.GetString() ?? "").ToList();
            }
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or IOException or UnauthorizedAccessException or InvalidOperationException) { }
        HashSet<string> Of(params string[] buttons) =>
            new(buttons.SelectMany(b => keys.TryGetValue(b, out var v) ? v : new()), StringComparer.OrdinalIgnoreCase);
        return new(Of("Left", "Up", "PrevPage"), Of("Right", "Down", "NextPage"), Of("Start"));
    }
}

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

    // The keyboard's arrows, Tab, Enter and Space always work; so do the keys the owner gave the wheel's buttons
    // (the cabinet's flippers and Start, whatever they are wired to).
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        int i = _buttons.FindIndex(b => b.Focused);
        var key = keyData & Keys.KeyCode;
        var name = NameOf(key, (long)msg.LParam);
        if (key is Keys.Up or Keys.Left || _keys.Previous.Contains(name))
            _buttons[(i - 1 + _buttons.Count) % _buttons.Count].Focus();
        else if (key is Keys.Down or Keys.Right or Keys.Tab || _keys.Next.Contains(name))
            _buttons[(i + 1) % _buttons.Count].Focus();
        else if (key is Keys.Enter or Keys.Space || _keys.Choose.Contains(name))
        {
            if (i >= 0) _buttons[i].PerformClick();
        }
        else return base.ProcessCmdKey(ref msg, keyData);
        return true;
    }

    readonly WheelKeys _keys = WheelKeys.Load();

    /// <summary>
    /// A pressed key by the name the wheel's settings use for it ("Left Shift", "1", "Return", "Keypad 4"). The key
    /// message tells left from right: the scan code (bits 16-23) for Shift, the extended bit (24) for Ctrl and Alt.
    /// </summary>
    internal static string NameOf(Keys key, long lParam)
    {
        bool extended = ((lParam >> 24) & 1) == 1;
        return key switch
        {
            Keys.ShiftKey => ((lParam >> 16) & 0xFF) == 0x36 ? "Right Shift" : "Left Shift",
            Keys.LShiftKey => "Left Shift",
            Keys.RShiftKey => "Right Shift",
            Keys.ControlKey => extended ? "Right Ctrl" : "Left Ctrl",
            Keys.Menu => extended ? "Right Alt" : "Left Alt",
            Keys.Enter => "Return",
            Keys.Back => "Backspace",
            Keys.Prior => "PageUp",
            Keys.Next => "PageDown",
            >= Keys.D0 and <= Keys.D9 => ((char)('0' + (key - Keys.D0))).ToString(),
            >= Keys.NumPad0 and <= Keys.NumPad9 => "Keypad " + (key - Keys.NumPad0),
            _ => key.ToString(), // letters, F keys, Space, Escape, Tab, Home, End, Insert, Delete and the arrows have the same name
        };
    }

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
