using System.Windows;
using System.Windows.Media;

namespace BrimDeck;

public partial class MainWindow
{
    // The layer that draws the collapsed row's moving pictures outside WPF (RowLayer), made when a part first asks for it.
    private RowLayer? _rowLayer;
    internal RowLayer? RowLayerIfAny => _rowLayer;
    internal RowLayer RowLayerFor() => _rowLayer ??= new RowLayer(this);
    internal double RowLayerScale => VisualTreeHelper.GetDpi(this).DpiScaleX;
    // Whether the row stands still as a whole: collapsed and settled (SettledClip is taken back before anything moves the
    // surface), with no notice over the island, the row's own content not faded for one, no frame drawn over a part under the
    // pointer, and the island not being moved. RowLayer.Check is called where one of these changes outside an animation.
    internal bool RowLayerOpen => !_expanded && Island.SettledClip && !_islandCovered && !_compactFaded && !_hoverFrameShown && !_moveArmed
        && !_poweringOff && !_booting && !_bootWaiting && !Resizing && IsVisible;

#if MEM_BENCH
    // Which of the conditions above keep the layer closed: for the bench.
    internal string RowLayerWhy => string.Join(",", new (bool, string)[] { (_expanded, "expanded"), (!Island.SettledClip, "clip"), (_islandCovered, "covered"), (_compactFaded, "faded"),
        (_hoverFrameShown, "hover"), (_moveArmed, "move"), (_poweringOff, "off"), (_booting || _bootWaiting, "boot"), (Resizing, "resizing"), (!IsVisible, "hidden") }.Where(x => x.Item1).Select(x => x.Item2));
#endif

    // Before a picture is taken of the row as WPF draws it (the crossfade of its readings, a change of theme): what the layer
    // draws is drawn by WPF again, now, and stays there for as long as the picture is on show.
    private void RowLayerBack(double milliseconds)
    {
        RowLayer.Hold(milliseconds);
        Island.UpdateLayout();
    }
}
