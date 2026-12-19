using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace BrimDeck;

// WPF keeps a tooltip it opened for the pointer open while the pointer stays within the convex hull of the owner and the
// tooltip (PopupControlService's safe area). A tooltip shown below a row therefore stayed open while the pointer moved over
// everything between the row and the tooltip and well to either side of them. Here a tooltip closes as soon as the pointer
// leaves its owner, so it shows over exactly the area it opens over.
// The service has no public way to close its tooltip: setting IsOpen leaves it believing the tooltip is still shown, and the
// owner's tooltip would not open again until the pointer left the old area. Its own DismissToolTipsForOwner is called instead.
internal static class ToolTipBounds
{
    private static readonly PropertyInfo? Service = typeof(FrameworkElement)
        .GetProperty("PopupControlService", BindingFlags.NonPublic | BindingFlags.Static);
    private static readonly MethodInfo? Dismiss = Service?.PropertyType
        .GetMethod("DismissToolTipsForOwner", BindingFlags.NonPublic | BindingFlags.Instance, [typeof(DependencyObject)]);

    // The owner of the tooltip the service opened last, and that tooltip (closed directly if the service's method is missing).
    private static WeakReference<DependencyObject>? _owner;
    private static WeakReference<ToolTip>? _tip;

    public static bool Available => Dismiss is not null && Service is not null;

    public static void Install()
    {
        Debug.Assert(Available, "PopupControlService.DismissToolTipsForOwner was not found");
        var opening = new ToolTipEventHandler((_, args) => { if (args.OriginalSource is DependencyObject owner) _owner = new(owner); });
        EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.ToolTipOpeningEvent, opening, true);
        EventManager.RegisterClassHandler(typeof(FrameworkContentElement), FrameworkContentElement.ToolTipOpeningEvent, opening, true);
        EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler((sender, _) => _tip = new((ToolTip)sender)));
        var left = new MouseEventHandler((sender, _) => Left(sender));
        EventManager.RegisterClassHandler(typeof(UIElement), Mouse.MouseLeaveEvent, left, true);
        EventManager.RegisterClassHandler(typeof(ContentElement), Mouse.MouseLeaveEvent, left, true);
    }

    private static void Left(object sender)
    {
        if (_owner is null || !_owner.TryGetTarget(out var owner) || !ReferenceEquals(owner, sender)) return;
        _owner = null;
        if (Available) Dismiss!.Invoke(Service!.GetValue(null), [owner]);
        else if (_tip?.TryGetTarget(out var tip) == true) tip.IsOpen = false;
    }
}
