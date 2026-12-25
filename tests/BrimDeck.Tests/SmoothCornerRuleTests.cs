using System.Text.RegularExpressions;

// The rule of the open panel's corners (src/BrimDeck/SmoothBorder.cs): what is inside the panel has the corners of the panel's own
// outline (CornerCurve), so a rounded element there is a SmoothBorder and a rounded rectangle drawn by hand goes through
// SmoothCorners. A Border's quarter circles look much the same on their own and are easily written again; beside the others, or
// over one of the same size, the difference shows. Corners under 5 are too small for the curve and stay a Border's.
static class SmoothCornerRuleTests
{
    // Files that draw nothing inside the open panel, or what has kept its own corners.
    private static readonly (string Files, string Why)[] Exempt =
    [
        (@"^Settings|Preview\.cs$|^(HsvColorPicker|ScriptEditor|FieldBox|SyncCodeBox)\.cs$", "the settings window follows Windows"),
        (@"^(ControlDialog|DataMoveWindow|DataStartup|FileTransferDialog)\.cs$|^NeteaseControlResources\.xaml$", "dialogs of their own, in the settings' look"),
        (@"^Compact|^MainWindow\.(Compact|Hover)|Strip(View)?\.cs$|^(ClockFace|PowerGlyphs|NoticeMarks)\.cs$", "the collapsed row and its glyphs"),
        (@"^IslandNotice", "a notice over the island, outside the open panel"),
        (@"^(IslandBorder|MainWindow\.Shadow|ReboundSlices|MoveOverlay|MainWindow\.(Lifecycle|Move|ThemeFade)|MainWindow\.xaml)\.cs$", "the island's outline itself"),
        (@"^(SmoothBorder|StreamedGeometry|PixelClip)\.cs$", "the drawing the rule is about"),
    ];

    // Borders with larger corners that stay: a part of the element as it is written, and why. Each stands for one element, so that
    // another written alike is still found.
    private static readonly (string File, string Part, string Why)[] Borders =
    [
        ("MainWindow.NoticeHeadTools.cs", "Background = rest is null ? Brushes.Transparent : UI.Brush(rest), Padding = new Thickness(8, 0, 8, 0)", "the notices' unread switch has kept its look"),
        ("PlannerPage.Day.cs", "Height = 20, CornerRadius = new CornerRadius(Look.Corner(6))", "an edge on the left alone, which SmoothBorder leaves to Border"),
        ("PlannerPage.Day.cs", "CornerRadius = new CornerRadius(Look.Corner(5)), Background = UI.Brush(rest), BorderBrush", "an edge on the left alone, which SmoothBorder leaves to Border"),
        ("WeatherView.Pane.cs", "CornerRadius = new CornerRadius(Look.Corner(7))", "an edge on the left alone, which SmoothBorder leaves to Border"),
        ("WeatherView.cs", "CornerRadius = new CornerRadius(Look.Corner(height / 2))", "a capsule"),
        ("WeatherView.DotMatrix.cs", "stale ? palette.StaleHalo : palette.LiveHalo", "a circle"),
        ("MusicResources.xaml", "{DynamicResource PanelR9}", "the seek bar's focus ring: a capsule"),
        ("App.xaml", "{DynamicResource PanelR5}", "the unread switch's focus ring"),
        ("App.xaml", "BorderThickness=\"{TemplateBinding BorderThickness}\" CornerRadius=\"8\"", "a button without a style, which the panel has none of"),
        ("App.xaml", "x:Name=\"Track\"", "a check box without a style: a capsule, and none in the panel"),
        ("App.xaml", "{DynamicResource PanelR6}", "the settings' tooltips"),
        ("App.xaml", "{DynamicResource MenuSurface}", "the tray's and the settings' menus"),
    ];

    // Rounded rectangles drawn by hand, or used as a clip, that are not SmoothCorners': the file, a part of the call as it is
    // written (none: all of the file's), and why.
    private static readonly (string File, string Part, string Why)[] Drawn =
    [
        ("AgendaEditor.cs", "open ? rect : whole", "the edge of the editor's sweep, which moves the whole time it is there"),
        ("InteractionFx.Draw.cs", "(brush, null, r, radius, radius)", "a hover mark over a control that has quarter circles itself"),
        ("InteractionFx.Draw.cs", "(null, pen, r, ", "a mark's edge over a control that has quarter circles itself"),
        ("MonitorGauges.cs", "", "bars and cells of the charts"),
        ("MonitorProcesses.cs", "_grantRect, bh / 2, bh / 2", "a capsule"),
        ("MusicVisuals.cs", "(box, corner, corner)", "the collapsed row's cover, whose clip RowLayer copies"),
        ("MusicVisuals.cs", "(x, y, w, h), radius, radius", "the equalizer's bars"),
        ("QuotaBar.cs", "", "capsules"),
        ("ResizeGripLayer.cs", "", "capsules"),
        ("RowLayer.cs", "plain.Rect, plain.RadiusX", "a copy of a clip that something else gave its corners"),
    ];

    // What a scan for borders cannot see, as it has to be written: the file, the part, and what is lost without it.
    private static readonly (string File, string Part, string Why)[] Kept =
    [
        ("MainWindow.NoticeHeadTools.cs", "FindResource(\"PanelPlainKeyboardFocus\")", "the unread switch's focus ring with its own quarter circles"),
        ("MainWindow.Notices.cs", "look: Look, smooth: true)", "the notice's large letter plate with the panel's corners"),
    ];

    // Corners given after the element was made, whose element this check cannot see: each is a SmoothBorder.
    private static readonly HashSet<string> Later =
    [
        "AgendaFields.cs _fill", "MainWindow.Navigation.cs chrome", "MainWindow.Navigation.cs PageCapsule", "MainWindow.ShelfSelect.cs row",
        "MainWindow.ShelfSelect.cs frame", "NoticeLetter.cs ground",
    ];

    // Classes that are a Border: with corners under 5, or none.
    private static readonly HashSet<string> Derived = ["MailRichView.cs Picture"];

    public static void Run(Action<string, bool> check)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "BrimDeck.sln"))) root = root.Parent;
        if (root is null) { check("Panel corners: the source tree is found", false); return; }

        List<string> borders = [], drawn = [];
        var unused = Borders.ToHashSet();
        var unusedDrawn = Drawn.ToHashSet();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root.FullName, "src", "BrimDeck")).Where(f => f.EndsWith(".cs") || f.EndsWith(".xaml")))
        {
            string name = Path.GetFileName(file), text = File.ReadAllText(file);
            if (Exempt.Any(e => Regex.IsMatch(name, e.Files))) continue;
            void Found(List<string> list, int at, string what) => list.Add($"{name}:{text[..at].Count(c => c == '\n') + 1} {what}");
            foreach (var (at, element, corners) in Elements(text, name.EndsWith(".xaml")))
            {
                if (Small(corners)) continue;
                var known = Borders.Where(b => b.File == name && element.Contains(b.Part)).ToList();
                if (!known.Any(unused.Remove)) Found(borders, at, corners);
            }
            foreach (Match later in Regex.Matches(text, @"(\w+)\.CornerRadius\s*=(?!=)|(\w+)\.SetValue\(Border\.CornerRadiusProperty"))
                if (later.Groups[1] is { Success: true } target && !Later.Contains($"{name} {target.Value}")) Found(borders, later.Index, later.Value);
            foreach (Match derived in Regex.Matches(text, @"\bclass (\w+)[^\r\n{]*: (Clip)?Border\b"))
                if (!Derived.Contains($"{name} {derived.Groups[1].Value}")) Found(borders, derived.Index, derived.Value);
            if (text.Contains("typeof(Border)")) Found(borders, text.IndexOf("typeof(Border)"), "typeof(Border)");

            foreach (Match match in Regex.Matches(text, @"\bDrawRoundedRectangle\(.*, ([^,;]+), [^,;]+\);|\bnew RectangleGeometry\((?:new Rect\([^()]*(?:\([^()]*\)[^()]*)*\)|[^,()]+), ([^,()]+), [^,()]+\)|\bRadiusX = ([^,;}\r\n]+)"))
            {
                string radius = match.Groups.Cast<Group>().Skip(1).First(g => g.Success).Value;
                if (Small(radius)) continue;
                var known = Drawn.Where(d => d.File == name && match.Value.Contains(d.Part)).ToList();
                if (known.Count == 0) Found(drawn, match.Index, match.Value);
                foreach (var one in known) unusedDrawn.Remove(one);
            }
        }
        check("Panel corners: rounded elements inside the open panel are SmoothBorders" + (borders.Count > 0
            ? $" ({string.Join("; ", borders)}: use SmoothBorder, or enter it in SmoothCornerRuleTests with the reason)" : ""), borders.Count == 0);
        check("Panel corners: rounded rectangles drawn inside the open panel go through SmoothCorners" + (drawn.Count > 0
            ? $" ({string.Join("; ", drawn)}: use DrawSmoothRectangle or SmoothCorners.Outline, or enter the file in SmoothCornerRuleTests with the reason)" : ""), drawn.Count == 0);
        unused.UnionWith(unusedDrawn);
        var lost = Kept.Where(k => !File.ReadAllText(Path.Combine(root.FullName, "src", "BrimDeck", k.File)).Contains(k.Part)).ToList();
        check("Panel corners: what the scan cannot see is as it was" + (lost.Count > 0 ? $" ({string.Join("; ", lost.Select(k => $"{k.File}: {k.Why}"))})" : ""), lost.Count == 0);
        check("Panel corners: every exception is still there" + (unused.Count > 0 ? $" ({string.Join("; ", unused.Select(b => $"{b.File}: {b.Why}"))})" : ""), unused.Count == 0);

        // What the scan has to see and what it has to let pass.
        string[] caught = ["new Border { CornerRadius = new CornerRadius(5) }", "new Border\n{\n    Child = new Grid { }, CornerRadius = new(Look.Corner(8))\n}",
            "new ClipBorder { CornerRadius = new CornerRadius(round ? 3 : 7) }", "new Border { CornerRadius = new CornerRadius(corner) }"];
        string[] passed = ["new Border { CornerRadius = new CornerRadius(4.9) }", "new Border { CornerRadius = new CornerRadius(first ? 4 : 0, 0, 0, last ? 4 : 0) }", "new Border { CornerRadius = new CornerRadius(Look.Corner(3)) }", "new SmoothBorder { CornerRadius = new CornerRadius(8) }",
            "new Border { Child = new SmoothBorder { CornerRadius = new CornerRadius(8) } }"];
        bool Caught(string code) => Elements(code, false).Any(e => !Small(e.Corners));
        check("Panel corners: the scan tells a Border with larger corners from the others", caught.All(Caught) && !passed.Any(Caught)
            && Elements("<Border CornerRadius=\"{DynamicResource PanelR5}\"/>", true).Any(e => !Small(e.Corners)) && Elements("<Border CornerRadius=\"{DynamicResource PanelR4}\"/>", true).All(e => Small(e.Corners)));
    }

    // Each Border made with corners of its own: where, the element as it is written, and its corners.
    private static IEnumerable<(int At, string Element, string Corners)> Elements(string text, bool xaml)
    {
        if (xaml)
        {
            foreach (Match match in Regex.Matches(text, @"<Border\b(?:[^>""]|""[^""]*"")*>"))
                if (Regex.Match(match.Value, @"\bCornerRadius=""([^""]*)""") is { Success: true } corners) yield return (match.Index, match.Value, corners.Groups[1].Value);
            yield break;
        }
        foreach (Match match in Regex.Matches(text, @"\bnew (?:Clip)?Border\b(?:\(\))?\s*\{"))
        {
            // The initializer's own part: what is in braces inside it belongs to other elements.
            var own = new System.Text.StringBuilder();
            int depth = 0, at = match.Index + match.Length - 1;
            do
            {
                if (text[at] == '}') depth--;
                if (depth <= 1 && (depth > 0 || text[at] == '{')) own.Append(text[at]);
                if (text[at] == '{') depth++;
            }
            while (++at < text.Length && depth > 0);
            string element = own.ToString();
            if (Regex.Match(element, @"\bCornerRadius = (.+?)(?=, \w+ = |,\s*\r?\n|\s*\r?\n|\s*\}?$)") is { Success: true } corners) yield return (match.Index, element, corners.Groups[1].Value);
        }
    }

    // Whether every corner is plainly under 5: written as numbers, by themselves or squared for a pixel theme (Look.Corner).
    private static bool Small(string corners)
    {
        string value = Regex.Replace(corners.Trim(), @"^new(?: CornerRadius)?\((.*)\)$", "$1");
        value = Regex.Replace(value, @"^\w+\.Corner\((.*)\)$", "$1");
        value = Regex.Replace(value, @"^\{DynamicResource PanelR(\d+)\}$", "$1");
        // Of a corner that is one of two, both.
        return value.Split(',').SelectMany(part => Regex.Replace(part, @"^[^?]+\?", "").Split(':'))
            .All(part => double.TryParse(part, System.Globalization.CultureInfo.InvariantCulture, out double corner) && corner < 5);
    }
}
