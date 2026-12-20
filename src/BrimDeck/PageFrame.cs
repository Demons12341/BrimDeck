using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace BrimDeck;

// Let WPF present the current layout before building the next part. The build itself runs below
// input and render priority, outside the rendering callback. No timer or animation duration involved.
internal static class PageFrame
{
    public static void Next(Action build)
    {
        CompositionTarget.Rendering += Frame;
        void Frame(object? sender, EventArgs args)
        {
            CompositionTarget.Rendering -= Frame;
            Dispatcher.CurrentDispatcher.InvokeAsync(build, DispatcherPriority.Background);
        }
    }

    public static void Reveal(FrameworkElement part)
    {
        var fade = Soft.FadeOpacity(0, part.Opacity, Soft.Short);
        fade.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop;
        fade.Completed += (_, _) => BrowserLabel.RefreshAfterFade(part);
        part.BeginAnimation(UIElement.OpacityProperty, fade);
    }
}
