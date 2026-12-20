using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using BrimDeck.Core;

namespace BrimDeck;

internal sealed partial class FxSurface
{
    private FxMark? _pressed, _focused;
    private bool _keyPress, _pressInside;
    private double _pressStart, _pressEnd, _releaseAmount, _focusStart;

    private double PressIn => .09 * _motion.Pace;
    private double PressOut => .20 * _motion.Pace;
    private double FocusDuration => .42 * _motion.Pace;
    private bool PressHeld => _pressed is not null && double.IsPositiveInfinity(_pressEnd);

    private void AttachActionInput()
    {
        // MenuDismissal can consume the press. A consumed release must still end an earlier press.
        _input.PreviewMouseDown += ButtonDown;
        _input.AddHandler(Mouse.PreviewMouseUpEvent, new MouseButtonEventHandler(ButtonUp), true);
        _input.LostMouseCapture += CaptureLost;
        _input.PreviewKeyDown += ActionKeyDown;
        _input.PreviewKeyUp += ActionKeyUp;
        _input.AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(FocusGained), true);
        _input.AddHandler(Keyboard.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(FocusLost), true);
    }

    private void DetachActionInput()
    {
        _input.PreviewMouseDown -= ButtonDown;
        _input.RemoveHandler(Mouse.PreviewMouseUpEvent, new MouseButtonEventHandler(ButtonUp));
        _input.LostMouseCapture -= CaptureLost;
        _input.PreviewKeyDown -= ActionKeyDown;
        _input.PreviewKeyUp -= ActionKeyUp;
        _input.RemoveHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(FocusGained));
        _input.RemoveHandler(Keyboard.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(FocusLost));
    }

    private void ButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        EnsureDressed();
        if (!Active || !_motion.HasPress || TargetOf(e.OriginalSource as DependencyObject, forHover: false) is not { } target) return;
        BeginPress(target, false, Eased.Now);
    }

    private void ButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && !_keyPress && _pressed is { } mark)
        {
            _pressInside = !e.Handled && new Rect(mark.Control.RenderSize).Contains(e.GetPosition(mark.Control));
            EndPress(Eased.Now);
        }
    }

    private void CaptureLost(object sender, MouseEventArgs e)
    {
        if (!_keyPress && PressHeld && _pressed is { } mark && !mark.Control.IsMouseCaptureWithin)
            EndPress(Eased.Now, released: false);
    }

    private void ActionKeyDown(object sender, KeyEventArgs e)
    {
        if (e.IsRepeat || e.Key is not (Key.Space or Key.Enter) || Keyboard.Modifiers != ModifierKeys.None || PressHeld) return;
        EnsureDressed();
        if (!Active || !_motion.HasPress || TargetOf(Keyboard.FocusedElement as DependencyObject, forHover: false) is not ButtonBase target) return;
        double now = Eased.Now;
        BeginPress(target, true, now);
        if (e.Key == Key.Enter) EndPress(now);
    }

    internal static bool IsSpaceRelease(Key key, Key systemKey)
        => key == Key.Space || key == Key.System && systemKey == Key.Space;

    private void ActionKeyUp(object sender, KeyEventArgs e)
    {
        if (_keyPress && IsSpaceRelease(e.Key, e.SystemKey)) EndPress(Eased.Now);
    }

    private void FocusGained(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (InputManager.Current.MostRecentInputDevice is not KeyboardDevice || e.NewFocus is not FrameworkElement target) return;
        FocusOn(target, Eased.Now);
    }

    private void FocusLost(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_keyPress) EndPress(Eased.Now, released: false);
        if (_focused is { } mark && ReferenceEquals(e.OldFocus, mark.Control))
        {
            _focused = null;
            Wake();
        }
    }

    internal void BeginPress(FrameworkElement target, bool byKey, double now)
    {
        EnsureDressed();
        if (!Active || !_motion.HasPress || MakeActionMark(target) is not { } mark) return;
        _pressed = mark;
        _keyPress = byKey;
        _pressInside = true;
        _pressStart = now;
        _pressEnd = double.PositiveInfinity;
        NotifyMarks();
        Wake();
    }

    internal void EndPress(double now, bool released = true)
    {
        if (!PressHeld) return;
        // Give short clicks a visible release, but a press dragged out of the control stays cancelled.
        _releaseAmount = released && _pressInside ? Math.Max(.55, PressPresence(now)) : 0;
        _pressEnd = now;
        _keyPress = false;
        Wake();
    }

    private void UpdatePointerPress(MouseEventArgs e)
    {
        if (!PressHeld || _keyPress || _pressed is not { } mark) return;
        if (e.LeftButton == MouseButtonState.Released)
        {
            EndPress(Eased.Now);
            return;
        }
        var point = e.GetPosition(mark.Control);
        bool inside = new Rect(mark.Control.RenderSize).Contains(point);
        var before = mark.Box;
        mark.Update(_scope, Dpi);
        if (inside != _pressInside || mark.Box != before || !mark.Valid)
        {
            _pressInside = inside;
            Wake();
        }
    }

    internal void FocusOn(FrameworkElement target, double now)
    {
        EnsureDressed();
        if (!Active || _motion.Focus == FocusFx.None || MakeActionMark(target) is not { } mark) return;
        _focused = mark;
        _focusStart = now;
        NotifyMarks();
        Wake();
    }

    private FxMark? MakeActionMark(FrameworkElement target)
    {
        if (!target.IsEnabled || !target.IsVisible || FxMark.For(target) is not { } mark) return null;
        mark.Update(_scope, Dpi);
        return mark.Valid && FxShapes.Accepts(Dip(mark.Box), new DipRect(0, 0, ActualWidth, ActualHeight)) ? mark : null;
    }

    internal void ClearActionMarks()
    {
        bool hadMarks = _pressed is not null || _focused is not null;
        _pressed = _focused = null;
        _keyPress = false;
        if (hadMarks) Wake();
    }

    private bool UpdateActionMarks(double now, DpiScale dpi)
    {
        bool moving = false;
        if (_pressed is { } pressed)
        {
            var before = pressed.Box;
            pressed.Update(_scope, dpi);
            if (!pressed.Valid || (!PressHeld && now - _pressEnd >= PressOut))
            {
                _pressed = null;
                _keyPress = false;
            }
            else moving = !PressHeld || now - _pressStart < PressIn || before != pressed.Box;
        }
        if (_focused is { } focused)
        {
            focused.Update(_scope, dpi);
            if (!focused.Valid || now - _focusStart >= FocusDuration) _focused = null;
            else moving = true;
        }
        return moving;
    }

    private double PressPresence(double now) => PressHeld
        ? (_pressInside ? MotionCurve.Ease(MotionCurve.Linear(now - _pressStart, PressIn)) : 0)
        : _releaseAmount * (1 - MotionCurve.HoverOut(MotionCurve.Linear(now - _pressEnd, PressOut)));
}
