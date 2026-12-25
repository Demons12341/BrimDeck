using System.Windows;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

// The empty notices page, at each height, width, state, language and look. No source runs.
internal sealed partial class Renderer
{
    private async Task NoticeEmptyScene()
    {
        var themes = System.IO.Path.Combine(output, "themes"); System.IO.Directory.CreateDirectory(themes);
        System.IO.File.WriteAllText(System.IO.Path.Combine(themes, "draft-rain.json"), """
            { "formatVersion": 1, "id": "draft-rain", "name": "draft-rain", "base": "dark",
              "colors": { "surface": "#8F98A4", "textPrimary": "#FFFFFF", "textSecondary": "#FFFFFF", "textTertiary": "#FFFFFF", "success": "#A6DE63",
                "clock": "#FFFFFF", "fill": "#0B2A47", "fillSelected": "#1F3D5C", "switchFill": "#0B2A47", "hover": "#1F3D5C", "pressed": "#2A4A6B" } }
            """);
        var look = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!;
        var use = look.GetMethod("Use", [typeof(DeckSettings), typeof(bool), typeof(bool)])!;
        look.GetProperty("UserThemes")!.SetValue(null, PanelThemes.LoadFolder(themes));
        foreach (var info in PanelThemes.LoadFolder(themes)) Console.WriteLine($"theme {info.Id}: {info.Error ?? "ok"}");
        look.GetProperty("Loaded", Program.Any)!.SetValue(null, true);
        void Theme(string id) { _settings.PanelTheme = id; use.Invoke(null, [_settings, false, false]); Refresh(); }

        _settings.Animations = false; _settings.Style = CompactStyle.Capsule;
        _settings.UsagePage = false; _settings.MusicPage = _settings.MonitorPage = _settings.ClipboardPage = _settings.DevicesPage = _settings.WeatherPage = _settings.NoticesPage = true;
        _settings.AgendaPage = false;
        _settings.PageOrder = [DeckPage.Monitor, DeckPage.Music, DeckPage.Clipboard, DeckPage.Devices, DeckPage.Notices, DeckPage.Weather, DeckPage.Usage, DeckPage.Agenda];
        var centerType = Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!;
        var center = Activator.CreateInstance(centerType, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", center);
        var source = Program.Field(center, "_windows")!;
        var states = Type.GetType("BrimDeck.Native.NoticeSourceState, BrimDeck")!;
        void State(string name) { Program.SetField(center, "_enabled", name != "Off"); Program.SetProperty(source, "State", Enum.Parse(states, name)); }
        State("EventLog");
        SelectPage(DeckPage.Notices);

        // Said when everything has been drawn, so one run shows all that is wrong.
        bool failed = false;
        // A part cut by the header, the bottom margin (14) or a side.
        void Inside(string name)
        {
            var page = (FrameworkElement)Program.Field(_deck, "ContentCanvas")!;
            var empty = (System.Windows.Controls.Panel)Program.Field(_deck, "_pageEmpty")!;
            double top = empty.TransformToAncestor(page).Transform(default).Y, bottom = page.ActualHeight - 14;
            foreach (var part in empty.Children.Cast<FrameworkElement>().Where(part => part.IsVisible))
            {
                var box = part.TransformToAncestor(page).TransformBounds(new Rect(part.RenderSize));
                if (box.Top >= top - .01 && box.Bottom <= bottom + 1.01 && box.Left >= 0 && box.Right <= page.ActualWidth
                    && System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(part) is null) continue;
                Console.WriteLine($"FAIL {name}: a part is cut ({box}, page {top:0.#} to {bottom:0.#})"); failed = true;
            }
        }
        async Task Shot(string name, double width, double height, string? said = null)
        {
            _settings.NoticesWidth = width; _settings.NoticesHeight = height; Refresh();
            Program.SetField(_deck, "_noticeSyncSaid", said);
            _deck.SetExpanded(true, true);
            Program.Call(_deck, "RenderNotices", [typeof(bool)], true);
            await Settle();
            var empty = (FrameworkElement)Program.Field(_deck, "_pageEmpty")!;
            var page = (FrameworkElement)Program.Field(_deck, "ContentCanvas")!;
            string Box(FrameworkElement part) { var b = part.TransformToAncestor(page).TransformBounds(new Rect(part.RenderSize)); return $"{b.Left:0.#},{b.Top:0.#}-{b.Right:0.#},{b.Bottom:0.#}{(!part.IsVisible ? "(off)" : "")}"; }
            Console.WriteLine($"{name} canvas {page.ActualWidth:0}x{page.ActualHeight:0} | " + string.Join(" | ", ((System.Windows.Controls.Panel)empty).Children.Cast<FrameworkElement>().Select(Box)));
            Inside(name);
            await Save("empty-" + name, 2);
        }
        string cleared = Loc.T("已清除 1 条", "Cleared 1");
        Theme("draft-rain");
        await Shot("user-after", 448, 200, cleared);
        Theme(PanelThemes.Dark);
        foreach (int height in new[] { 140, 155, 170, 200, 215, 230, 280, 400 })
        {
            await Shot($"h{height}", 460, height);
        }
        await Shot("wide-200", 900, 200);
        foreach (var state in new[] { "NeedsAccess", "Denied", "Off" }) { State(state); await Shot("state-" + state, 460, 200); await Shot("state-low-" + state, 440, 140); }
        State("EventLog");
        await Shot("state-low-cleared", 440, 140, cleared);
        string language = Loc.Language;
        Loc.Use(Loc.English);
        foreach (int height in new[] { 140, 170, 200, 280 }) await Shot($"en-{height}", 440, height);
        State("Denied"); await Shot("en-denied-200", 440, 200); await Shot("en-denied-140", 440, 140);
        void Font(string name) { Type.GetType("BrimDeck.Fonts, BrimDeck")!.GetMethod("Use", [typeof(string)])!.Invoke(null, [name]); Refresh(); }
        // Wide fonts, and the display scales' rounding.
        foreach (var font in new[] { "Courier New", "Lucida Console", "Wide Latin" })
        {
            Font(font);
            foreach (int height in new[] { 140, 200, 280 }) await Shot($"font-{font.Replace(' ', '-')}-{height}", 440, height);
        }
        Font("");
        foreach (int scale in new[] { 125, 150 })
        {
            _settings.PanelScale = scale; Refresh();
            foreach (int height in new[] { 140, 169, 186, 224, 240 }) await Shot($"scale-{scale}-{height}", 440, height);
        }
        _settings.PanelScale = 100; Refresh();
        State("EventLog");
        Loc.Use(language);
        // The height changes as a drag does: every part's place and opacity over time.
        _settings.Animations = true;
        async Task Drag(string name, params double[] heights)
        {
            // At the pictures' scale from the start, and built at it: a change of scale measures and draws every text again.
            UseScale(2);
            _settings.NoticesHeight = heights[0]; Refresh(); _deck.SetExpanded(true, true); await Settle();
            Program.Call(_deck, "RenderNotices", [typeof(bool)], true); await Settle(); await Task.Delay(300);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var page = (FrameworkElement)Program.Field(_deck, "ContentCanvas")!;
            void Print(string when)
            {
                var parts = ((System.Windows.Controls.Panel)Program.Field(_deck, "_pageEmpty")!).Children.Cast<FrameworkElement>();
                Console.WriteLine($"drag {name} {when} {clock.ElapsedMilliseconds}ms | " + string.Join(" | ", parts.Select(part =>
                    part.IsVisible ? $"{part.TransformToAncestor(page).Transform(default).Y:0.0}@{part.Opacity:0.00}" : "off")));
            }
            Print("start");
            int frames = 0;
            void Frame(object? sender, EventArgs e) { frames++; Inside($"drag {name} frame {frames}"); }
            System.Windows.Media.CompositionTarget.Rendering += Frame;
            foreach (double height in heights.Skip(1))
            {
                _settings.NoticesHeight = height;
                Program.Call(_deck, "LayoutExpansion", [typeof(bool), typeof(bool), typeof(bool), typeof(bool)], true, true, true, false);
                Program.Call(_deck, "FitNoticeLayout", []);
                _deck.UpdateLayout(); Inside($"drag {name} h{height}"); Print($"h{height}");
                await Task.Delay(16); Print("  ");
            }
            await Task.Delay(300); Print("end");
            System.Windows.Media.CompositionTarget.Rendering -= Frame;
            // At rest the text is drawn as on a page built at this height.
            await Save($"empty-drag-{name}", 2);
            Program.Call(_deck, "RenderNotices", [typeof(bool)], true); await Settle(); await Task.Delay(100);
            await Save($"empty-fresh-{name}", 2);
            if (!System.IO.File.ReadAllBytes(System.IO.Path.Combine(output, $"empty-drag-{name}.png")).AsSpan().SequenceEqual(System.IO.File.ReadAllBytes(System.IO.Path.Combine(output, $"empty-fresh-{name}.png"))))
            { Console.WriteLine($"FAIL drag {name}: at rest it is drawn otherwise than a new page"); failed = true; }
        }
        await Drag("shrink", 230, 215);
        await Drag("grow", 215, 230);
        await Drag("title", 175, 160);
        await Drag("back", 230, 215, 230, 160);
        static double[] Line(double from, double to, int steps) => [from, .. Enumerable.Range(1, steps).Select(i => Math.Round(from + (to - from) * i / steps))];
        await Drag("fast", Line(280, 140, 6));
        await Drag("faster", Line(280, 140, 2));
        await Drag("open", Line(140, 280, 6));
        _settings.PanelScale = 150; Refresh(); await Settle();
        await Drag("fast-150", Line(280, 140, 6));
        _settings.PanelScale = 100; Refresh(); await Settle();
        _settings.Animations = false;
        Theme("light");
        await Shot("light-200", 460, 200);
        Theme(PanelThemes.Dark);
        if (failed) throw new InvalidOperationException("The empty notices page failed; see the FAIL lines above.");
    }
}
