using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// About › 数据存储 (SettingsData): the data folder moved, its parts listed (one kept in a folder that is there, one on a drive
// that is not) and files a move left behind; and the windows of a move (DataMoveWindow, DataUnavailableDialog). The data folder
// is a temporary one, so nothing of the user's is read or written. For checking, not for the README.
internal sealed partial class Renderer
{
    private async Task DataStorageScene()
    {
        string original = DataHome.Default;
        string home = Path.Combine(Path.GetTempPath(), "BrimDeck-DataScene-" + Guid.NewGuid().ToString("N"));
        try
        {
            string root = Path.Combine(home, "Data", "BrimDeck"), sync = Path.Combine(home, "Nutstore", "BrimDeck");
            Directory.CreateDirectory(Path.Combine(root, "notices"));
            Directory.CreateDirectory(Path.Combine(sync, "agenda", "events"));
            File.WriteAllText(Path.Combine(root, "settings.json"), new string(' ', 250_000));
            File.WriteAllBytes(Path.Combine(root, "notices", "notices.dat"), new byte[1_050_000]);
            File.WriteAllText(Path.Combine(sync, "agenda", "events", "a.ics"), new string(' ', 20_000));
            DataHome.UseDefault(Path.Combine(home, "Local", "BrimDeck"));
            DataHome.Save(new DataPlaces
            {
                Root = root,
                Leftover = new(Path.Combine(home, "Local", "BrimDeck"), [new("shelf\\a1b2c3.dat", DataMove.InUse), new("notices\\notices.dat", DataMove.Denied), new("crash.log", DataMove.InUse)]),
            }.WithPart(DataPart.Agenda, sync).WithPart(DataPart.Shelf, @"Q:\BrimDeck"));
            string tail = Loc.IsEnglish ? "-en" : "";
            await CheckPage("data-storage" + tail, 7, 1500, SettingsTheme.Light);
            await CheckPage("data-storage-open" + tail, 7, 1900, SettingsTheme.Light, window => Program.SetField(window, "_dataOpen", true));
            await CheckPage("data-storage-open-dark" + tail, 7, 1900, SettingsTheme.Dark, window => Program.SetField(window, "_dataOpen", true));

            // The windows are internal to BrimDeck: made through reflection, driven through IDataMoveView.
            var moveType = Type.GetType("BrimDeck.DataMoveWindow, BrimDeck")!;
            foreach (var theme in new[] { SettingsTheme.Light, SettingsTheme.Dark })
            {
                string suffix = tail + (theme == SettingsTheme.Dark ? "-dark" : "");
                var move = (Window)Activator.CreateInstance(moveType, Program.Any, null, [theme], null)!;
                var view = (IDataMoveView)move;
                view.Step(DataMoveStep.Copying); view.Total(1712, 52L * 1024 * 1024); view.Progress(1046, 32L * 1024 * 1024);
                await RenderWindow(move, "data-move" + suffix, 480);
            }
            var unavailable = (Window)Activator.CreateInstance(Type.GetType("BrimDeck.DataUnavailableDialog, BrimDeck")!, Program.Any, null, [@"Q:\BrimDeck"], null)!;
            await RenderWindow(unavailable, "data-unavailable" + tail, 480);
        }
        finally
        {
            DataHome.UseDefault(original);
            try { Directory.Delete(home, true); } catch (IOException) { }
        }
    }

    // A window's content drawn at its width and the height it asks for, without showing it.
    private async Task RenderWindow(Window window, string name, double width)
    {
        const double scale = 1.5;
        await Settle();
        var root = (FrameworkElement)window.Content;
        var resources = window.Resources;
        window.Content = null;
        root.Resources = resources;
        TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
        root.Measure(new Size(width, double.PositiveInfinity));
        double height = Math.Ceiling(root.DesiredSize.Height);
        root.Arrange(new Rect(0, 0, width, height));
        await Settle();
        root.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(root); bitmap.Freeze();
        Write(bitmap, Path.Combine(output, name + ".png"));
        Console.WriteLine(name);
        window.Content = root;
    }
}
