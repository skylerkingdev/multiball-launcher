using System.Windows.Forms;

// A stand-in game for launcher tests. Usage: fakegame <mode> [seconds]
//   play [s]        window; closes on a close request, or exits by itself after s seconds (default: never)
//   ignore-close    window; ignores close requests (the launcher must force it)
//   hang [s]        window; stops responding after s seconds (default 1)
//   crash [s]       exits with code 3 after s seconds (default 0.5), no window
//   no-window [s]   runs s seconds without a window (default 2), exit code 0
static class FakeGame
{
    [STAThread]
    static int Main(string[] args)
    {
        string mode = args.Length > 0 ? args[0] : "play";
        double secs = args.Length > 1 ? double.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : -1;
        switch (mode)
        {
            case "crash":
                Thread.Sleep(TimeSpan.FromSeconds(secs < 0 ? 0.5 : secs));
                return 3;
            case "no-window":
                Thread.Sleep(TimeSpan.FromSeconds(secs < 0 ? 2 : secs));
                return 0;
        }
        Application.EnableVisualStyles();
        // Visible to Windows (the launcher looks for a visible window) but off every screen, out of the taskbar and never
        // activated: tests often run on the cabinet while someone plays, and must not show up or take the focus.
        var form = new QuietForm
        {
            Text = $"fakegame {mode}", Width = 320, Height = 200, StartPosition = FormStartPosition.Manual,
            // A tool window stays out of the taskbar; ShowInTaskbar = false would give it an owner window, and the
            // launcher (rightly) ignores owned windows.
            Location = new System.Drawing.Point(-32000, -32000), FormBorderStyle = FormBorderStyle.FixedToolWindow,
        };
        if (mode == "ignore-close")
            form.FormClosing += (_, e) => e.Cancel = true; // WM_CLOSE from another process is not "UserClosing"
        if (mode == "hang")
        {
            var t = new System.Windows.Forms.Timer { Interval = (int)((secs < 0 ? 1 : secs) * 1000) };
            t.Tick += (_, _) => { t.Stop(); Thread.Sleep(Timeout.Infinite); };
            t.Start();
        }
        else if (secs > 0)
        {
            var t = new System.Windows.Forms.Timer { Interval = (int)(secs * 1000) };
            t.Tick += (_, _) => form.Close();
            t.Start();
        }
        Application.Run(form);
        return 0;
    }
}

sealed class QuietForm : Form
{
    protected override bool ShowWithoutActivation => true;
}
