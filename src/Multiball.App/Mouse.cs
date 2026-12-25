using System.Diagnostics;
using Multiball.Core;
using Multiball.Launch;
using SDL;
using SkiaSharp;
using static SDL.SDL3;

namespace Multiball.App;

// The mouse on the wheel, in desktop mode only (a cabinet has no mouse to speak of, and a stray one must not start
// games). It acts on what it points at, like other desktop launchers: menu rows light up under it and a click chooses
// one; a click on a list row opens it; a click on the middle wheel entry plays it (held: its options) and one on
// another entry moves the wheel there. Clicks on empty space do nothing, and the click that brings the window to the
// front only does that. The scroll wheel moves; a right-click is Exit (held: the System menu).
static partial class Program
{
    static double _leftDownAt = double.NaN, _rightDownAt = double.NaN, _focusedAt = double.NegativeInfinity;
    static bool _leftHeld, _rightHeld;
    static float _scrolled;
    static Target? _pressed;

    static bool MouseActive => _settings.Desktop && !_hidden && _launcher.State == LaunchState.Idle && _input.Learner == null;

    /// <summary>A link drawn on a screen (canvas coordinates) and when: the companion address on the "no games yet" page.</summary>
    sealed record Link(Screen Screen, SKRect Rect, double DrawnAt);
    static Link? _link;
    static bool _onLink;
    static unsafe SDL_Cursor* _hand;

    /// <summary>
    /// Something the mouse can point at, recorded as it is drawn (canvas coordinates): what a hover does (a menu row
    /// lights up), a click and a held click.
    /// </summary>
    sealed record Target(Screen Screen, SKRect Rect, Action Click, Action? Hover = null, Action? Hold = null);
    static readonly List<Target> _targets = new();

    /// <summary>A mouse position (window coordinates) in a screen's canvas coordinates; null if it is not on that screen.</summary>
    static unsafe SKPoint? ToCanvas(Screen s, SDL_WindowID window, float x, float y)
    {
        if (s.Window == null || s.Renderer == null || SDL_GetWindowID(s.Window) != window || s.Rotation != 0) return null;
        float rx, ry;
        if (!SDL_RenderCoordinatesFromWindow(s.Renderer, x, y, &rx, &ry)) return null;
        return new SKPoint(rx - (s.OutW - s.CanvasW) / 2f, ry - (s.OutH - s.CanvasH) / 2f);
    }

    /// <summary>Whether a mouse position (window coordinates) is on the link drawn a moment ago, with no menu over it.</summary>
    static bool OnLink(SDL_WindowID window, float x, float y)
    {
        if (_link is not { } l || Now - l.DrawnAt > 0.5 || _menus.Count > 0 || l.Rect.IsEmpty) return false;
        if (ToCanvas(l.Screen, window, x, y) is not { } p) return false;
        var r = l.Rect;
        r.Inflate(r.Height * 0.3f, r.Height * 0.3f);
        return r.Contains(p);
    }

    /// <summary>The target under the mouse; the last drawn wins (a menu is drawn over the wheel).</summary>
    static Target? TargetAt(SDL_WindowID window, float x, float y)
    {
        for (int i = _targets.Count - 1; i >= 0; i--)
            if (ToCanvas(_targets[i].Screen, window, x, y) is { } p && _targets[i].Rect.Contains(p)) return _targets[i];
        return null;
    }

    static unsafe void SetHand(bool on)
    {
        if (on == _onLink) return;
        _onLink = on;
        if (on && _hand == null) _hand = SDL_CreateSystemCursor(SDL_SystemCursor.SDL_SYSTEM_CURSOR_POINTER);
        SDL_SetCursor(on && _hand != null ? _hand : SDL_GetDefaultCursor());
    }

    /// <summary>
    /// The companion in this PC's browser (localhost, the address the Start menu's companion link uses), with a pairing
    /// code in the address as the QR code has: a browser not paired yet pairs at once, a paired one ignores it.
    /// </summary>
    static void OpenCompanionHere()
    {
        var code = _companion?.Pairing is { } p ? p.CurrentCode?.Code ?? p.NewCode() : null;
        var url = $"http://localhost:{(_companionPort > 0 ? _companionPort : Fixed.CompanionPort)}/";
        try
        {
            Process.Start(new ProcessStartInfo(code != null ? $"{url}#pair={code}" : url) { UseShellExecute = true })?.Dispose();
            Log.Info($"opened the companion: {url}");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { Log.Warn($"could not open {url}: {ex.Message}"); }
    }

    /// <summary>The window came to the front: the click that did it is not a choice.</summary>
    static void WindowFocused() => _focusedAt = Now;

    static void MouseEvent(in SDL_Event e)
    {
        if (!MouseActive) { SetHand(false); return; }
        switch (e.Type)
        {
            case SDL_EventType.SDL_EVENT_MOUSE_MOTION:
            {
                bool link = OnLink(e.motion.windowID, e.motion.x, e.motion.y);
                var t = link ? null : TargetAt(e.motion.windowID, e.motion.x, e.motion.y);
                t?.Hover?.Invoke();
                SetHand(link || t != null);
                if (_view != View.Attract) _input.Touch(Now); // a faded wheel comes back for the pointer
                break;
            }
            case SDL_EventType.SDL_EVENT_MOUSE_WHEEL:
                // Whole notches (a touchpad sends fractions); down or right is "next".
                _scrolled += e.wheel.y != 0 ? -e.wheel.y : e.wheel.x;
                while (Math.Abs(_scrolled) >= 1)
                {
                    _input.Inject(_scrolled > 0 ? Act.Right : Act.Left, Gesture.Press, Now);
                    _scrolled -= Math.Sign(_scrolled);
                }
                break;
            case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN:
                _leftDownAt = _rightDownAt = double.NaN;
                _pressed = null;
                if (Now - _focusedAt < 0.3) break; // the click that brought the window forward
                // Attract mode: a click only wakes the wheel (as any button's press does), it never starts a game.
                if (_view == View.Attract) { _input.Inject(Act.Start, Gesture.Press, Now); break; }
                if (e.button.button == 1)
                {
                    // A faded wheel: the click brings it back first, so nothing is chosen unseen.
                    if (_menus.Count == 0 && WheelShown() < 1) { _input.Touch(Now); break; }
                    _pressed = OnLink(e.button.windowID, e.button.x, e.button.y) ? null : TargetAt(e.button.windowID, e.button.x, e.button.y);
                    _leftDownAt = Now; _leftHeld = false;
                }
                else if (e.button.button == 3) { _rightDownAt = Now; _rightHeld = false; }
                break;
            case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP:
                if (e.button.button == 1 && !double.IsNaN(_leftDownAt))
                {
                    if (!_leftHeld)
                    {
                        if (OnLink(e.button.windowID, e.button.x, e.button.y)) OpenCompanionHere();
                        else if (_pressed != null && TargetAt(e.button.windowID, e.button.x, e.button.y)?.Rect == _pressed.Rect) _pressed.Click();
                    }
                    _leftDownAt = double.NaN;
                    _pressed = null;
                }
                else if (e.button.button == 3 && !double.IsNaN(_rightDownAt))
                {
                    if (!_rightHeld) _input.Inject(Act.Exit, Gesture.Tap, Now);
                    _rightDownAt = double.NaN;
                }
                break;
        }
    }

    /// <summary>Held clicks: a target's own hold (the middle wheel entry: options) and the System menu (right).</summary>
    static void TickMouse()
    {
        if (!MouseActive) { _leftDownAt = _rightDownAt = double.NaN; _pressed = null; return; }
        if (!double.IsNaN(_leftDownAt) && !_leftHeld && Now - _leftDownAt >= Fixed.HoldSeconds)
        {
            _leftHeld = true;
            _pressed?.Hold?.Invoke();
        }
        if (!double.IsNaN(_rightDownAt) && !_rightHeld && Now - _rightDownAt >= Fixed.HoldSeconds)
        {
            _rightHeld = true;
            _input.Inject(Act.Exit, Gesture.Hold, Now);
        }
    }

    // ------------------------------------------------------------------ targets, recorded while drawing

    static void MenuRowTarget(Screen s, Menu m, int i, SKRect r)
    {
        if (!_settings.Desktop) return;
        _targets.Add(new(s, r,
            Click: () => { if (!m.Items[i].Enabled) return; m.Selected = i; _input.Inject(Act.Start, Gesture.Tap, Now); },
            Hover: () => { if (m.Items[i].Enabled) m.Selected = i; }));
    }

    static void ListRowTarget(Screen s, int collection, SKRect r)
    {
        if (!_settings.Desktop) return;
        _targets.Add(new(s, r, Click: () => { _colSel = collection; _input.Inject(Act.Start, Gesture.Tap, Now); }));
    }

    /// <summary>A wheel entry: the middle one plays (held: options); another moves the wheel to it.</summary>
    static void WheelTarget(Screen s, int gameIndex, SKRect r)
    {
        if (!_settings.Desktop) return;
        int n = _games.Count;
        if (gameIndex == _sel)
            _targets.Add(new(s, r, Click: () => _input.Inject(Act.Start, Gesture.Tap, Now), Hold: () => _input.Inject(Act.Start, Gesture.Hold, Now)));
        else
            _targets.Add(new(s, r, Click: () =>
            {
                int d = gameIndex - _sel;
                if (WheelGoesRound) // the short way round; a row has only one way
                {
                    d = (d % n + n) % n;
                    if (d > n / 2) d -= n;
                }
                for (int k = 0; k < Math.Abs(d); k++) _input.Inject(d > 0 ? Act.Right : Act.Left, Gesture.Press, Now);
            }));
    }
}
