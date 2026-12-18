using Multiball.Launch;
using SDL;

namespace Multiball.App;

// The mouse on the wheel, in desktop mode only (a cabinet has no mouse to speak of, and a stray one must not start
// games): scroll moves, a click is Start (held: options), a right-click is Exit (held: the System menu).
static partial class Program
{
    static double _leftDownAt = double.NaN, _rightDownAt = double.NaN;
    static bool _leftHeld, _rightHeld;
    static float _scrolled;

    static bool MouseActive => _settings.Desktop && !_hidden && _launcher.State == LaunchState.Idle && _input.Learner == null;

    static unsafe void MouseEvent(in SDL_Event e)
    {
        if (!MouseActive) return;
        switch (e.Type)
        {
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
                    if (!_leftHeld) _input.Inject(Act.Start, Gesture.Tap, Now);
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
