using System.Diagnostics;
using Multiball.Core;
using Multiball.Launch;
using SDL;
using SkiaSharp;
using static SDL.SDL3;

namespace Multiball.App;

// The mouse on the wheel, in desktop mode only (a cabinet has no mouse to speak of, and a stray one must not start
// games): scroll moves, a click is Start (held: options), a right-click is Exit (held: the System menu).
static partial class Program
{
    static double _leftDownAt = double.NaN, _rightDownAt = double.NaN;
    static bool _leftHeld, _rightHeld;
    static float _scrolled;

    static bool MouseActive => _settings.Desktop && !_hidden && _launcher.State == LaunchState.Idle && _input.Learner == null;

    /// <summary>
    /// A link drawn on a screen (canvas coordinates) and when: the companion address on the "no games yet" page, or in
    /// a menu (Pair a phone or computer, Status and upkeep).
    /// </summary>
    sealed record Link(Screen Screen, SKRect Rect, double DrawnAt, bool InMenu = false);
    static Link? _link;
    static bool _onLink;
    static unsafe SDL_Cursor* _hand;

    /// <summary>Whether a mouse position (window coordinates) is on the link drawn a moment ago, with no menu over it.</summary>
    static unsafe bool OnLink(SDL_WindowID window, float x, float y)
    {
        // A page's link under an open menu is covered; a menu's own link is the one drawn last, on top.
        if (_link is not { } l || Now - l.DrawnAt > 0.5 || (_menus.Count > 0) != l.InMenu || l.Rect.IsEmpty) return false;
        var s = l.Screen;
        if (s.Window == null || SDL_GetWindowID(s.Window) != window || s.Rotation != 0) return false;
        float rx, ry;
        if (!SDL_RenderCoordinatesFromWindow(s.Renderer, x, y, &rx, &ry)) return false;
        rx -= (s.OutW - s.CanvasW) / 2f;
        ry -= (s.OutH - s.CanvasH) / 2f;
        var r = l.Rect;
        r.Inflate(r.Height * 0.3f, r.Height * 0.3f);
        return r.Contains(rx, ry);
    }

    static unsafe void SetHand(bool on)
    {
        if (on == _onLink) return;
        _onLink = on;
        if (on && _hand == null) _hand = SDL_CreateSystemCursor(SDL_SystemCursor.SDL_SYSTEM_CURSOR_POINTER);
        SDL_SetCursor(on && _hand != null ? _hand : SDL_GetDefaultCursor());
    }

    /// <summary>The companion in this PC's browser (localhost, the address the Start menu's companion link uses).</summary>
    static void OpenCompanionHere()
    {
        var url = $"http://localhost:{_settings.CompanionPort}/";
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); Log.Info($"opened the companion: {url}"); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { Log.Warn($"could not open {url}: {ex.Message}"); }
    }

    static unsafe void MouseEvent(in SDL_Event e)
    {
        if (!MouseActive) { SetHand(false); return; }
        switch (e.Type)
        {
            case SDL_EventType.SDL_EVENT_MOUSE_MOTION:
                SetHand(OnLink(e.motion.windowID, e.motion.x, e.motion.y));
                break;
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
                // Attract mode: a click only wakes the wheel (as any button's press does), it never starts a game.
                if (_view == View.Attract) { _input.Inject(Act.Start, Gesture.Press, Now); _leftDownAt = _rightDownAt = double.NaN; break; }
                if (e.button.button == 1) { _leftDownAt = Now; _leftHeld = false; }
                else if (e.button.button == 3) { _rightDownAt = Now; _rightHeld = false; }
                break;
            case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP:
                if (e.button.button == 1 && !double.IsNaN(_leftDownAt))
                {
                    if (!_leftHeld && OnLink(e.button.windowID, e.button.x, e.button.y)) OpenCompanionHere();
                    else if (!_leftHeld) _input.Inject(Act.Start, Gesture.Tap, Now);
                    _leftDownAt = double.NaN;
                }
                else if (e.button.button == 3 && !double.IsNaN(_rightDownAt))
                {
                    if (!_rightHeld) _input.Inject(Act.Exit, Gesture.Tap, Now);
                    _rightDownAt = double.NaN;
                }
                break;
        }
    }

    /// <summary>Held clicks: options (left) and the System menu (right), after the same hold time as the buttons.</summary>
    static void TickMouse()
    {
        if (!MouseActive) { _leftDownAt = _rightDownAt = double.NaN; return; }
        if (!double.IsNaN(_leftDownAt) && !_leftHeld && Now - _leftDownAt >= _settings.HoldSeconds)
        {
            _leftHeld = true;
            _input.Inject(Act.Start, Gesture.Hold, Now);
        }
        if (!double.IsNaN(_rightDownAt) && !_rightHeld && Now - _rightDownAt >= _settings.HoldSeconds)
        {
            _rightHeld = true;
            _input.Inject(Act.Exit, Gesture.Hold, Now);
        }
    }
}
