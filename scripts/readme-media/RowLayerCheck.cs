using System.Collections;
using System.Reflection;
using System.Windows;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

internal sealed partial class Renderer
{
    // The bars alone on the row's layer (RowLayer), given up while a notice covers the island for longer than an empty layer
    // keeps its surface, have to be drawn again afterwards (issue 642). The real panel is used, off screen.
    private async Task CheckRowLayer()
    {
        _settings.Style = CompactStyle.Capsule;
        _settings.MusicText = CompactMusicText.None;
        _deck.ApplySettings();
        _deck.SetExpanded(false, true);
        await Settle();
        if (_deck.Left >= -10000) throw new InvalidOperationException("Expected an off-screen panel.");
        _deck.Opacity = 1;
        var type = Type.GetType("BrimDeck.RowLayer, BrimDeck")!;
        void Commit() => type.GetMethod("CommitAll", Program.Any)!.Invoke(null, null);
        object? Layer() => Program.Field(_deck, "_rowLayer");
        int Number(object target, string name) => (int)Program.Field(target, name)!;
        async Task Until(string what, Func<bool> done)
        {
            for (long end = Environment.TickCount64 + 5000; !done(); await Task.Delay(30))
                if (Environment.TickCount64 > end) throw new InvalidOperationException("Timed out: " + what);
        }
        // One step of the bars, handed to the layer when it takes them.
        bool Drawn()
        {
            var bars = Program.Field(_deck, "_compactEqualizer")!;
            Program.Call(bars, "Tick", [typeof(float), typeof(bool), typeof(double)], .5f, true, .033);
            Commit();
            return Layer() is not null && Program.Field(bars, "_piece") is { } piece && (bool)Program.GetProperty(piece, "On")!;
        }
        unsafe int Pixels()
        {
            var layer = Layer()!;
            var piece = Program.Field(Program.Field(_deck, "_compactEqualizer")!, "_piece")!;
            int width = Number(layer, "_width"), height = Number(layer, "_height");
            int left = Number(piece, "X") - Number(layer, "_left"), top = Number(piece, "Y") - Number(layer, "_top");
            int right = left + Number(piece, "W"), bottom = top + Number(piece, "H");
            if (left < 0 || top < 0 || right > width || bottom > height)
                throw new InvalidOperationException($"The bars ({left},{top} to {right},{bottom}) lie outside the layer's surface ({width}x{height}).");
            var bits = (byte*)Pointer.Unbox(Program.Field(layer, "_bits")!);
            int lit = 0;
            for (int y = top; y < bottom; y++)
                for (int x = left; x < right; x++)
                    if (bits[(y * width + x) * 4 + 3] > 0) lit++;
            return lit;
        }
        void Cover(bool covered) => Program.Call(_deck, "SetIslandCovered", [typeof(bool), typeof(bool), typeof(bool)], covered, false, true);

        await Until("the layer takes the bars", Drawn);
        if (Pixels() == 0) throw new InvalidOperationException("The layer shows no bars before the notice.");
        Cover(true);
        await Until("the layer is empty", () =>
        {
            Commit();
            return ((ICollection)Program.Field(Layer()!, "_leaving")!).Count == 0 && (double)Program.Field(Layer()!, "_emptySince")! != 0;
        });
        // As if the notice had covered the island for longer than EmptyKeep.
        Program.SetField(Layer()!, "_emptySince", (double)Program.Field(Layer()!, "_emptySince")! - 60);
        Commit();
        if ((Number(Layer()!, "_width"), Number(Layer()!, "_height")) != (64, 16)) throw new InvalidOperationException("An empty layer kept its surface.");
        Cover(false);
        await Until("the layer takes the bars again", Drawn);
        if (Pixels() == 0) throw new InvalidOperationException("The layer shows no bars after the notice.");
        Console.WriteLine("PASS: the bars are drawn again after a long notice emptied the row's layer");
    }
}
