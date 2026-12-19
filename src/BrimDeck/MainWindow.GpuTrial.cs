using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// Trial only. Read once, before Direct3D9Block would be installed. No process-wide render mode:
// only the panels lose their layered style, and each remaining layered HWND needs its own software target.
internal static class GpuTrial
{
    public static readonly bool Enabled = File.Exists(Path.Combine(AppContext.BaseDirectory, "render-gpu"));

    static GpuTrial()
    {
        if (!Enabled) return;
        Watch(typeof(Window));
        // A Popup (including a template's menu or drop-down) lives in the owner's tree. Its PopupRoot
        // lives in the new HWND, which can change each time the same Popup opens.
        if (typeof(Popup).Assembly.GetType("System.Windows.Controls.Primitives.PopupRoot") is { } root) Watch(root);
    }

    private static void Watch(Type root)
    {
        EventManager.RegisterClassHandler(root, FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler(FirstLayout));
    }

    private static void FirstLayout(object sender, SizeChangedEventArgs args)
    {
        if (sender is Window { AllowsTransparency: false }) return;
        var root = (FrameworkElement)sender;
        // Reopening a popup at the same size need not raise another SizeChanged or Loaded.
        if (root is not Window && args.PreviousSize == default)
        {
            PresentationSource.RemoveSourceChangedHandler(root, SourceChanged);
            PresentationSource.AddSourceChangedHandler(root, SourceChanged);
        }
        Software(PresentationSource.FromVisual(root));
    }

    private static void SourceChanged(object sender, SourceChangedEventArgs args) => Software(args.NewSource);

    private static void Software(PresentationSource? presentation)
    {
        if (presentation is HwndSource { CompositionTarget: { } target } source
            && target.RenderMode != RenderMode.SoftwareOnly && Layered(source.Handle))
            target.RenderMode = RenderMode.SoftwareOnly;
    }

    public static bool Layered(nint hwnd) => (GetWindowLongW(hwnd, -20) & 0x80000) != 0;
    [DllImport("user32")] private static extern int GetWindowLongW(nint hwnd, int index);
}

public partial class MainWindow
{
    private void StartGpuTrial(object? sender, EventArgs args)
    {
        var source = HwndSource.FromHwnd(Handle);
        var target = source.CompositionTarget!;
        target.BackgroundColor = Colors.Transparent;
        int frame = DwmExtendFrameIntoClientArea(Handle, [-1, -1, -1, -1]);
        int corners = DwmSetWindowAttribute(Handle, 33, 1, sizeof(int)); // DWMWCP_DONOTROUND
        int border = DwmSetWindowAttribute(Handle, 34, -2, sizeof(int)); // DWMWA_COLOR_NONE
        if (_lead is null)
            GpuTrialLog.Start(_app.Lifetime.Token, $"layered={GpuTrial.Layered(Handle)} frame={frame:x} corners={corners:x} border={border:x}");

        // A present reaches only the part of the surface inside the window region, and the region changes on this
        // thread while the frame for the same layout is presented later by the render thread. Pixels left outside keep
        // what they last held and show again when the region grows over them: the old panel after a closing, black
        // where nothing was ever presented. So a pixel leaves the region only after it was presented transparent:
        // the region grows at once, is cut down only once the layout has rested (Tighten), and is not set at all
        // until the whole surface was presented. A resize replaces the surface, so it begins again (Open); the
        // window is cloaked meanwhile, which hides the unpresented surface and still lets presents through.
        (Rect Surface, Rect Grips) applied = default;
        bool ready = false, rendered = false;
        (Rect Surface, Rect Grips) pending = default;
        var tighten = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(200) };
        var open = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(300) };
        var resized = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(300) };

        (Rect Surface, Rect Grips) Measure()
        {
            var bounds = Rect.Empty;
            var grips = Rect.Empty;
            if (HoverZone.IsVisible && PresentationSource.FromVisual(Island) == source)
            {
                Include(Island, new Rect(Island.RenderSize));
                if (ShadowHost.Opacity > 0 && IslandShadow.ShadowReach > 0)
                {
                    var shadow = new Rect(IslandShadow.RenderSize);
                    double pad = IslandShadow.ShadowReach + 2;
                    shadow.Inflate(pad, pad);
                    Include(IslandShadow, shadow);
                }
                if (HoverExtension.IsVisible) Include(HoverExtension, new Rect(HoverExtension.RenderSize));
                if (_lineDot is { IsVisible: true }) Include(_lineDot, new Rect(_lineDot.RenderSize));
                if (_grips.Shape == ResizeGripLayer.Form.Panel)
                {
                    // The side handles begin BELOW the header. A single bounding box would also
                    // intercept clicks on the neighbouring browser tabs at the top of the screen.
                    var r = _grips.Rect;
                    var area = ResizeGrips.PanelArea(r);
                    double height = area.Height - GripHeaderHeight;
                    if (height > 0) grips = PixelClip.ToAncestor(_grips, this).TransformBounds(
                        new Rect(area.X, area.Y + GripHeaderHeight, area.Width, height));
                }
                else if (_grips.Shape != ResizeGripLayer.Form.None) Include(_grips, VisualTreeHelper.GetContentBounds(_grips));
                // The dot also moves by render transform between layouts.
                if (_bootDot || _poweringOff) bounds.Inflate(DotMotion.Headroom, DotMotion.Headroom);
                if (_merge is { IsVisible: true }) Include(_merge, new Rect(_merge.RenderSize));
            }

            void Include(FrameworkElement element, Rect area)
            {
                if (area.Width > 0 && area.Height > 0) bounds.Union(PixelClip.ToAncestor(element, this).TransformBounds(area));
            }

            Rect Pixels(Rect area)
            {
                if (area.IsEmpty) return new Rect();
                var box = Rect.Transform(area, target.TransformToDevice);
                return new Rect(new Point(Math.Floor(box.Left), Math.Floor(box.Top)),
                    new Point(Math.Ceiling(box.Right), Math.Ceiling(box.Bottom)));
            }

            return (Pixels(bounds), Pixels(grips));
        }

        static Rect Join(Rect a, Rect b) => a.Width <= 0 || a.Height <= 0 ? b : b.Width <= 0 || b.Height <= 0 ? a : Rect.Union(a, b);

        bool Apply((Rect Surface, Rect Grips) pixels)
        {
            if (applied == pixels) return true;
            var region = Region(pixels.Surface);
            if (region == 0) return false;
            if (pixels.Grips.Width > 0 && !pixels.Surface.Contains(pixels.Grips))
            {
                var handles = Region(pixels.Grips);
                bool combined = handles != 0 && CombineRgn(region, region, handles, 2) != 0; // RGN_OR
                if (handles != 0) DeleteObject(handles);
                if (!combined) { DeleteObject(region); return false; }
            }
            var old = applied;
            applied = pixels; // SetWindowRgn sends window position messages synchronously.
            if (SetWindowRgn(source.Handle, region, true) != 0) return true; // Windows owns it now.
            applied = old;
            DeleteObject(region);
            return false;
        }

        void Update()
        {
            if (source.IsDisposed || !ready) return;
            var wanted = Measure();
            if (wanted == applied) return;
            var grown = (Surface: Join(applied.Surface, wanted.Surface), Grips: Join(applied.Grips, wanted.Grips));
            if (!Apply(grown)) return;
            if (grown == wanted) { tighten.Stop(); return; }
            // A layout that keeps updating elsewhere must not put the cut off for ever.
            if (tighten.IsEnabled && wanted == pending) return;
            pending = wanted;
            tighten.Stop();
            tighten.Start();
        }

        void Open()
        {
            if (source.IsDisposed) return;
            ready = false;
            tighten.Stop();
            resized.Stop();
            DwmSetWindowAttribute(Handle, 13, 1, sizeof(int)); // DWMWA_CLOAK
            SetWindowRgn(source.Handle, 0, true); // Redraw: the whole surface is presented again.
            open.Stop();
            if (rendered) open.Start();
        }

        tighten.Tick += (_, _) =>
        {
            tighten.Stop();
            if (!source.IsDisposed && ready) Apply(Measure());
        };
        open.Tick += (_, _) =>
        {
            open.Stop();
            if (source.IsDisposed) return;
            ready = true;
            applied = (new Rect(-1, -1, 0, 0), new Rect()); // No region is set: differs from every measured one.
            Apply(Measure());
            DwmSetWindowAttribute(Handle, 13, 0, sizeof(int));
        };
        // While the size still changes (a drag on a grip) the panel stays in view; it is opened anew once the size rests.
        resized.Tick += (_, _) => Open();
        _gpuResized = () =>
        {
            if (!rendered) return;
            resized.Stop();
            resized.Start();
        };
        source.AddHook(GpuMessages);
        ContentRendered += (_, _) => { rendered = true; Open(); };
        LayoutUpdated += (_, _) => Update();
        HoverZone.IsVisibleChanged += (_, _) => Update();
        Open();
    }

    private Action? _gpuResized;
    private nint _gpuSize = -1;

    private nint GpuMessages(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        // A new size gives the window a new surface, of which nothing has been presented yet.
        if (message == 0x0005 && lParam != _gpuSize) // WM_SIZE
        {
            _gpuSize = lParam;
            _gpuResized?.Invoke();
        }
        // The region handles the space outside the panel across processes. HTTRANSPARENT is only
        // a best effort for explicit whole-panel pass-through on a non-layered window.
        if (message == 0x0084 && _passingClicks && !_passingAround) // WM_NCHITTEST
        {
            handled = true;
            return -1;
        }
        return 0;
    }

    private static nint Region(Rect box) => CreateRectRgn((int)box.Left, (int)box.Top, (int)box.Right, (int)box.Bottom);
    [DllImport("dwmapi")] private static extern int DwmExtendFrameIntoClientArea(nint hwnd, int[] margins);
    [DllImport("dwmapi")] private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, in int value, int size);
    [DllImport("user32")] private static extern int SetWindowRgn(nint hwnd, nint region, bool redraw);
    [DllImport("gdi32")] private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32")] private static extern int CombineRgn(nint destination, nint first, nint second, int mode);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint region);
}
