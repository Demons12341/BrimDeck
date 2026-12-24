using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;
using MediaState = BrimDeck.Core.MediaState;

namespace BrimDeck;

// The collapsed content of a notch on a side edge (MainWindow.Edge.cs): the parts the row shows side by side (RenderCompactMusic)
// stand one below the other, each on a line of its own across the column, in the same order, with the row's gap between them
// (CompactColumn). Text stays upright. The quota rings stand side by side as far as the column allows; each system reading and
// each device's battery has a line, and a reading wider than the column glides sideways in it, as the title does. A column longer
// than the notch glides down the edge and back (ColumnCarousel). An auto-width notch takes the column's length; the notch is as deep as the column is wide.
public partial class MainWindow
{
    private ColumnCarousel? _columnCarousel;
    private TimeSpan _columnElapsed;
    // One strip per reading; the first is also _compactStrip, which the sampler's demand looks at (MonitorPanel). All of them take
    // each reading (UpdateCompactStrips).
    private readonly List<MonitorStrip> _columnStrips = [];
    private readonly List<ReadingsCarousel> _columnReadings = [];
    // Pinned quota detail carousels in column mode keep per-app scroll progress separate from monitor/device readings.
    private readonly Dictionary<Guid, ReadingsCarousel> _columnQuotaCarousels = [];
    private readonly Dictionary<Guid, TimeSpan> _columnQuotaElapsed = [];

    // The column across the notch: its depth less ColumnPad on either side.
    private static double ColumnWidth(CollapsedShape shape)
        => Math.Max(0, (double.IsFinite(shape.Surface.Height) ? shape.Surface.Height : 0) - 2 * CollapsedLimits.ColumnPad * CompactMusicLayout.SafeScale(shape.Scale));

    private void RenderCompactColumn()
    {
        var shape = Collapsed; _compactRendered = shape;
        double scale = CompactMusicLayout.SafeScale(shape.Scale), dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double column = SnapDown(ColumnWidth(shape), dpi), room = SnapDown(CompactContentWidth(shape), dpi);
        bool media = Settings.ShowsMusic(EffectiveStyle) && _mediaTrack is { State: not MediaState.Stopped };
        bool cover = media && !PausedHides(PausedMusicHide.Cover), hideText = PausedHides(PausedMusicHide.Text);
        bool equalizer = CompactEqualizerShown;
        string text = media && !hideText ? CompactMusicLine(_mediaTrack!) : "";
        var apps = Settings.ShowsSummary(EffectiveStyle) ? Settings.EnabledApps : [];
        var clock = Settings.ShowsClock(EffectiveStyle) ? new ClockFace(Settings.ClockStyle, Settings.Clock24Hour, Settings.ClockSeconds, ClockFace.Palette(Settings, CoverColor, Look), DeckTime.Clock, scale, Look, ClockDate.Of(Settings)) { Dpi = dpi } : null;
        var transfer = TransferBadge(scale);
        var devices = CompactDevices(scale);
        // The weather stands its pieces one below the other (CompactWeatherBadge.Column).
        var weather = CompactWeatherColumn(scale, column);
        // The layout's sizes follow the scale alone at this width; the notices and the planner are built below, for the width the
        // other parts ask for.
        var layout = CompactMusicLayout.Calculate(10000, scale, media, apps.Count, text.Length > 0, FixedFace(scale, clock?.ReservedWidth ?? 0, transfer?.Width ?? 0, devices?.PreferredWidth ?? 0, weather?[0].Width ?? 0, 0, 0), 0, equalizer, Settings.EqualizerBars, ring: QuotaRing.Diameter(Settings.QuotaRingStyle));
        // One strip per reading, each alone on its line and centred in it. Each physical drive has a line of its own, its letters'
        // boxes and its figures, stacked or side by side as chosen in the settings, so any number of drives stand one below the other.
        var strips = new List<MonitorStrip>();
        if (Settings.ShowsMonitor(EffectiveStyle))
        {
            var colors = MonitorThemeColors.Strip(Settings, Look);
            _stripUnavailable = _stripAdmission.Hidden;
            void Line(CompactReading reading)
            {
                var strip = new MonitorStrip([reading], colors, scale, true, _stripPresence, dpi, _stripUnavailable, _stripAdmission, Settings.CoreDisplay, Settings.MonitorShowFree, Settings.CoreMatrixColumns,
                    _app.Monitor?.Latest?.Cpu.OrDefault?.Cores.Count ?? 0);
                if (strip.PreferredWidth > 0) strips.Add(strip);
            }
            foreach (var reading in CompactColumn.Readings(Settings.CompactReadings))
            {
                if (reading.Item != CompactMonitorItems.Storage) { Line(reading); continue; }
                // The letters of one physical drive share a line, as on the row: their boxes side by side, the drive's rates once.
                // A letter whose drive is not known yet stands alone.
                var latest = _app.Monitor?.Latest;
                foreach (var letters in CompactSources.Of(reading).GroupBy(letter => CompactSources.DriveOf(letter, latest) is { } number ? "#" + number : letter))
                {
                    var drive = reading.Copy(); drive.Sources = [.. letters];
                    Line(drive);
                }
            }
        }
        _stripLayout = _stripAdmission.Layout;
        bool animate = Animates;
        double gap = CompactMusicLayout.Gap(scale), ringGap = CompactMusicLayout.Whole(CompactColumn.RingGap * scale);
        // The devices one below the other, with the gap the readings' lines keep.
        devices?.Stack(gap);
        double edge = Math.Min(Snap(layout.TextEdge, dpi), CompactMusicLayout.Whole(CollapsedLimits.ColumnPad * scale));

        double ringsColumnWidth = apps.Count > 0 ? layout.RingSize : 0;
        // The quota details' lines, measured first: their width is one of the other parts' the notices and the planner follow.
        IReadOnlyList<QuotaStripItem>? quotaItems = null;
        QuotaStrip? quotaStrip = null;
        if (apps.Count > 0 && Settings.ShowsQuotaDetails && Settings.CompactOrder(EffectiveStyle).Contains(CompactPart.Rings))
        {
            quotaItems = QuotaDetailItems(apps);
            quotaStrip = new QuotaStrip(quotaItems, layout, ringGap, dpi, Look);
            double maxItemWidth = quotaStrip.ItemWidths.Count == 0 ? layout.RingSize : quotaStrip.ItemWidths.Max();
            ringsColumnWidth = Math.Min(maxItemWidth, CompactColumn.ReadingCap * scale);
        }
        // The width the parts other than the notices and the planner ask for (CompactColumn.Width). The notices' icons stand as many
        // side by side as it allows, one to a line without other parts; their words and the planner's wrap in it, never wider than
        // the column (ColumnAttention, AgendaStripView.Column).
        double others = CompactColumn.Width(scale, [layout.CoverSize * (cover ? 1 : 0), equalizer ? layout.EqualizerSize : 0, clock?.ReservedWidth ?? 0, transfer?.Width ?? 0, devices?.PreferredWidth ?? 0, weather?[0].Width ?? 0, ringsColumnWidth],
            strips.Select(strip => strip.PreferredWidth).Concat(weather?.Skip(1).Select(line => line.Width) ?? []));
        List<FrameworkElement>? notices = ColumnAttention(scale, column, others, out double noticeIcons, out var noticeWords);
        if (notices.Count == 0) notices = null;
        // The planner's part stands its kinds one below the other (AgendaStripView.Column).
        var agenda = CompactAgendaColumn(scale, column, Math.Max(others, CompactMusicLayout.Whole(ColumnSummaryLeast * scale)));
        var lines = new List<(FrameworkElement Element, double Height)>();
        // A line carries what its part opens the panel on, as the row's parts do (HoverPartAt, MainWindow.Hover.cs). The whole line
        // is the part, so the column is shared out by lines.
        void Add(FrameworkElement element, double height, object part)
        {
            element.HorizontalAlignment = HorizontalAlignment.Center; element.VerticalAlignment = VerticalAlignment.Center;
            var line = new Grid { Width = column, Height = height, Tag = HoverPartOf(part) };
            line.SetValue(CompactPartOfProperty, part);
            line.Children.Add(element);
            lines.Add((line, height));
        }
        if (cover)
        {
            var image = MusicVisuals.Cover(_mediaCover, layout.CoverSize, layout.CoverRadius, look: Look, compact: true);
            System.Windows.Automation.AutomationProperties.SetName(image, TrackCaption(_mediaTrack!));
            Add(image, layout.CoverSize, "cover");
        }
        foreach (var part in Settings.CompactOrder(EffectiveStyle))
        {
            switch (part)
            {
                case CompactPart.Rings when apps.Count > 0:
                    if (quotaItems is { } items && quotaStrip is not null)
                    {
                        for (int i = 0; i < items.Count; i++)
                        {
                            if (quotaStrip.ItemWidths[i] > column + .5)
                            {
                                Guid appId = apps[i].InstanceId;
                                var elapsed = _columnQuotaElapsed.GetValueOrDefault(appId);
                                var pinnedRow = QuotaStrip.CreatePinnedRow(items[i], layout, dpi, column, edge, elapsed, animate, 0, Look, out var carousel);
                                if (carousel is not null) _columnQuotaCarousels[appId] = carousel;
                                Add(pinnedRow, quotaStrip.RowHeight, CompactPart.Rings);
                            }
                            else
                            {
                                var singleStrip = new QuotaStrip([items[i]], layout, ringGap, dpi, Look);
                                Add(singleStrip, singleStrip.RowHeight, CompactPart.Rings);
                            }
                        }
                    }
                    else
                        Add(ColumnRings(apps, layout, ringGap, column, out double ringsHeight), ringsHeight, CompactPart.Rings);
                    break;
                case CompactPart.Music when text.Length > 0:
                    Add(_compactMarquee = CompactTitle(text, column, layout), layout.TextHeight, CompactPart.Music); break;
                case CompactPart.Monitor:
                    foreach (var strip in strips)
                    {
                        strip.Margin = new Thickness(0);
                        if (strip.PreferredWidth > column + .5)
                        {
                            var carousel = new ReadingsCarousel(strip, column, strip.PreferredWidth - column, edge, _stripElapsed, animate);
                            _columnReadings.Add(carousel);
                            Add(carousel, strip.Height, CompactPart.Monitor);
                        }
                        else { strip.Width = column; Add(strip, strip.Height, CompactPart.Monitor); }
                    }
                    break;
                case CompactPart.Equalizer when equalizer:
                    _compactEqualizer = new MusicEqualizer { Bars = Settings.EqualizerBars, Width = layout.EqualizerSize, Height = layout.EqualizerHeight, BarWidth = layout.EqualizerBar, Color = EqualizerColor, OnRowLine = true };
                    Add(_compactEqualizer, layout.EqualizerHeight, CompactPart.Equalizer); break;
                case CompactPart.Weather when weather is not null:
                {
                    var stacked = ColumnGroup(weather, scale, dpi, column);
                    Add(stacked, stacked.Height, CompactPart.Weather); break;
                }
                case CompactPart.Clock when clock is not null:
                    clock.Width = clock.ReservedWidth; Add(clock, clock.Height, CompactPart.Clock); _compactClock = clock; break;
                case CompactPart.Transfer when transfer is not null:
                    Add(transfer, transfer.Height, CompactPart.Transfer); break;
                // The agents' group and the notices' group a line each.
                case CompactPart.Notices when notices is not null:
                    foreach (var group in notices) Add(group, group.Height, CompactPart.Notices);
                    break;
                case CompactPart.Agenda when agenda is not null:
                    Add(agenda, agenda.Height, CompactPart.Agenda); break;
                // The devices a line each; should a device's line be wider than the column, they scroll as the readings do.
                case CompactPart.Devices when devices is not null:
                    if (devices.PreferredWidth > column + .5)
                    {
                        devices.Width = devices.PreferredWidth;
                        var carousel = new ReadingsCarousel(devices, column, devices.PreferredWidth - column, edge, _stripElapsed, animate);
                        _columnReadings.Add(carousel);
                        Add(carousel, devices.Height, CompactPart.Devices);
                    }
                    else { devices.Width = column; Add(devices, devices.Height, CompactPart.Devices); }
                    break;
            }
        }
        _columnStrips.AddRange(strips);
        _compactStrip = strips.FirstOrDefault();

        // The column's width and length for the shape (CollapsedGeometry.Resolve): the widest fixed part, the readings up to the cap,
        // and every line with the gaps; the surface never shortens below its tallest line.
        var stack = CompactColumn.Stack([.. lines.Select(line => line.Height)], gap);
        double wantedColumn = CompactColumn.Width(scale, [layout.CoverSize * (cover ? 1 : 0), equalizer ? layout.EqualizerSize : 0, clock?.ReservedWidth ?? 0, transfer?.Width ?? 0, devices?.PreferredWidth ?? 0, weather?[0].Width ?? 0, notices is null ? 0 : noticeIcons, ringsColumnWidth],
            strips.Select(strip => strip.PreferredWidth).Concat(weather?.Skip(1).Select(line => line.Width) ?? []).Concat(notices is null ? [] : noticeWords));
        double wanted = DevicePixels.Up(stack.Length, dpi);
        double required = lines.Count == 0 ? 0 : Math.Ceiling(lines.Max(line => line.Height));
        if (double.IsNaN(_compactWanted) || Math.Abs(wanted - _compactWanted) > .5 || Math.Abs(required - _compactRequired) > .5 || double.IsNaN(_compactColumn) || Math.Abs(wantedColumn - _compactColumn) > .5)
        { _compactWanted = wanted; _compactRequired = required; _compactColumn = wantedColumn; QueueCompactFit(); }

        var panel = new StackPanel { Width = column };
        // The column itself, then its lines (RowKeptPlaces).
        _columnPlaces = [("column", column, room)];
        double at = 0;
        for (int i = 0; i < lines.Count; i++)
        {
            if (i > 0) { lines[i].Element.Margin = new Thickness(0, gap, 0, 0); at += gap; }
            _columnPlaces.Add((lines[i].Element.GetValue(CompactPartOfProperty), at, lines[i].Height));
            at += lines[i].Height;
            panel.Children.Add(lines[i].Element);
        }
        var (_, travel) = CompactColumn.Place(stack.Length, room);
        FrameworkElement content = panel;
        if (travel > 0) content = _columnCarousel = new ColumnCarousel(panel, column, room, travel, edge, _columnElapsed, animate);
        else panel.VerticalAlignment = VerticalAlignment.Center;
        var host = new Grid { Width = column, Height = room };
        host.Children.Add(content);
        CompactRings.Children.Add(host); UpdateMusicTimer();
        _stripShowing = false; UpdateMonitorDemand();
    }

    // The quota rings in lines across the column, each line centred.
    private FrameworkElement ColumnRings(IReadOnlyList<AppEntry> apps, CompactMusicLayout layout, double gap, double column, out double height)
    {
        var rings = QuotaRings(apps);
        var (perLine, count) = CompactColumn.Rings(rings.Length, layout.RingSize, gap, column);
        height = count * layout.RingSize + Math.Max(0, count - 1) * gap;
        var canvas = new Canvas { Width = column, Height = height };
        for (int i = 0; i < rings.Length; i++)
        {
            int line = i / perLine, inLine = Math.Min(perLine, rings.Length - line * perLine);
            double start = (column - (inLine * layout.RingSize + (inLine - 1) * gap)) / 2;
            var ring = QuotaCarousel.Ring(rings[i], layout.RingSize, layout.RingThickness, layout.RingScale, Look, i < apps.Count ? CreditLogoFor(apps[i]) : null);
            Canvas.SetLeft(ring, Math.Round(start + (i % perLine) * (layout.RingSize + gap)));
            Canvas.SetTop(ring, line * (layout.RingSize + gap));
            canvas.Children.Add(ring);
        }
        System.Windows.Automation.AutomationProperties.SetName(canvas, Loc.T("配额环 ", "Quota rings ") + string.Join("\n", rings.Select(ring => ring.Tip)));
        return canvas;
    }

    // Every strip of the collapsed readings takes the new reading: the row's one, or the column's (one per reading).
    private void UpdateCompactStrips(MonitorSnapshot? snapshot, bool motion)
    {
        _compactStrip?.Update(snapshot, motion);
        foreach (var strip in _columnStrips) if (!ReferenceEquals(strip, _compactStrip)) strip.Update(snapshot, motion);
    }
}
