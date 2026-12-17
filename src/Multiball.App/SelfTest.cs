using System.Diagnostics;
using System.Runtime.InteropServices;
using Multiball.Core;
using Multiball.Launch;

namespace Multiball.App;

static partial class Program
{
    /// <summary>
    /// --test "name" [--close-after s]: selects the game, launches it, presses Exit after s seconds (the normal close
    /// path), then presses the right flipper on the returned wheel and checks that the selection moved.
    /// </summary>
    sealed class SelfTest(string name, double closeAfter)
    {
        int _phase;
        readonly Stopwatch _clock = Stopwatch.StartNew();
        string? _before;
        public bool Passed { get; private set; }

        public bool Step()
        {
            double t = _clock.Elapsed.TotalSeconds;
            switch (_phase)
            {
                case 0 when t > 2:
                    AppDomain.CurrentDomain.ProcessExit += (_, _) => Key(0x1B, 0x01, down: false);
                    for (int i = 0; i < _collections.Count; i++)
                    {
                        if (_collections[i].Kind != CollectionKind.List) continue;
                        var idx = _lib.GamesIn(_collections[i]).FindIndex(g => g.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
                        if (idx < 0) continue;
                        OpenCollection(i);
                        _sel = idx; _pos = idx;
                        Log.Info($"TEST launch {_games[_sel].Name}");
                        Launch(_games[_sel], null);
                        Next(); return false;
                    }
                    Log.Error($"TEST no game matching '{name}'");
                    return true;
                case 1 when _launcher.State == LaunchState.Idle:
                    Log.Warn("TEST the game ended before the Exit press");
                    _phase = 4; _clock.Restart(); break;
                case 1 when _launcher.State == LaunchState.Playing && t > closeAfter:
                    Log.Info($"TEST pressing Exit; foreground {_platform.Describe(_platform.ForegroundWindow())}");
                    Key(0x1B, 0x01, down: true);
                    Next(); break;
                case 2 when t > 0.25:
                    Key(0x1B, 0x01, down: false);
                    Next(); break;
                case 3 when _launcher.State == LaunchState.Idle:
                    Log.Info($"TEST back on the wheel {t:0.0} s after Exit");
                    Next(); break;
                case 3 when t > 20:
                    Log.Error("TEST game still running 20 s after Exit");
                    return true;
                case 4 when t > 1.5:
                    _before = Current?.Id;
                    Key(0xA1, 0x36, down: true); Thread.Sleep(200); Key(0xA1, 0x36, down: false);
                    Next(); break;
                case 5 when t > 1:
                    Passed = Current?.Id != _before;
                    if (Passed) Log.Info("TEST PASSED: the wheel took input after the return");
                    else Log.Error("TEST FAILED: the wheel did not react to the right flipper after the return");
                    return true;
            }
            return false;
        }

        void Next() { _phase++; _clock.Restart(); }

        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        static void Key(byte vk, byte scan, bool down) => keybd_event(vk, scan, down ? 0u : 2u, UIntPtr.Zero);
    }
}
