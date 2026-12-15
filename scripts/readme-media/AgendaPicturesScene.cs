using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;

namespace ReadmeMedia;

// The pictures of a day's note (run only when named: agenda-pictures): pictures in lines (two side by side, one among words), one
// under the pointer, one selected with the words, one shown over the note, pictures kept before they could sit in lines, pictures
// only, many pictures (going on to further lines), a wide and a tall picture, and the narrow and low panels; and, printed, the
// caret's height beside pictures and words, whether the note reads back as it was given, a part of a web page pasted, a picture
// moved, and a deletion undone. The pictures are drawn here (plain shapes), put through the app's own preparing of a picture. For
// checking, not for the README.
internal sealed partial class Renderer
{
    private async Task AgendaPicturesScene()
    {
        const double scale = 2;
        var folder = Path.Combine(Path.GetTempPath(), "BrimDeck.AgendaPicturesScene." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var center = Activator.CreateInstance(Type.GetType("BrimDeck.AgendaCenter, BrimDeck")!, Program.Any, null, [folder, Dispatcher.CurrentDispatcher], null)!;
        Program.SetProperty(app, "Agenda", center);
        for (int i = 0; i < 200 && Program.GetProperty(center, "ReadState") is null; i++) await Task.Delay(20);
        var book = (AgendaBook)Program.GetProperty(center, "Book")!;
        var now = new DateTime(2026, 11, 22, 14, 20, 0);
        Program.SetProperty(_deck, "AgendaClock", (Func<DateTime>)(() => now));
        _settings.Animations = false; _settings.AgendaPage = true; _settings.AgendaView = AgendaView.Note;
        var today = DateOnly.FromDateTime(now);
        var prepare = Type.GetType("BrimDeck.AgendaPictures, BrimDeck")!.GetMethod("Prepare", Program.Any)!;
        (string, byte[]) Picture(int width, int height, Color from, Color to, bool alpha = false)
        {
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                var fill = new LinearGradientBrush(from, to, 30);
                if (alpha) context.DrawEllipse(fill, null, new Point(width / 2.0, height / 2.0), width / 2.0, height / 2.0);
                else context.DrawRectangle(fill, null, new Rect(0, 0, width, height));
                context.DrawEllipse(new SolidColorBrush(Color.FromArgb(160, 255, 255, 255)), null, new Point(width * .3, height * .35), width * .12, width * .12);
            }
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = new MemoryStream(); encoder.Save(stream);
            var prepared = prepare.Invoke(null, [stream.ToArray()])!;
            return ((string)Program.GetProperty(prepared, "Type")!, (byte[])Program.GetProperty(prepared, "Bytes")!);
        }
        var screenshot = Picture(2400, 1500, Color.FromRgb(40, 80, 160), Color.FromRgb(120, 200, 230));
        var receipt = Picture(600, 1400, Color.FromRgb(250, 245, 230), Color.FromRgb(220, 210, 190));
        var round = Picture(300, 300, Color.FromRgb(230, 90, 70), Color.FromRgb(250, 180, 60), alpha: true);
        var wide = Picture(3000, 600, Color.FromRgb(30, 120, 80), Color.FromRgb(180, 220, 120));
        Console.WriteLine($"prepared: {screenshot.Item1} {screenshot.Item2.Length}, {receipt.Item1} {receipt.Item2.Length}, {round.Item1} {round.Item2.Length}, {wide.Item1} {wide.Item2.Length}");

        string parcel = Loc.T("快递在 3 号柜，驿站 21:00 关门。", "The parcel is in locker 3; the station closes at 21:00.");
        book.SetNote(today, Loc.T("评审时带上上次的反馈记录，重点说竖排的最小宽度。", "Bring last round's feedback to the review; mainly the narrowest vertical width.")
            + "\n\n" + parcel + "\n" + Loc.T("记得带伞。", "Take an umbrella."));
        book.AddNotePictures(today, [screenshot, receipt, round]);
        // In lines: the screenshot (at 45 % of the note) and the receipt side by side on the second line, the round one among the
        // words of the third.
        var placed = book.NotePictures(today);
        book.SetNoteContent(today, book.Note(today), [placed[0] with { Line = 1, Column = 0, Width = 0.45 }, placed[1] with { Line = 1, Column = 0 },
            placed[2] with { Line = 2, Column = parcel.IndexOf(Loc.T("，", ";"), StringComparison.Ordinal) + 1 }], new Dictionary<string, byte[]>());
        var legacy = today.AddDays(4);
        book.SetNote(legacy, Loc.T("以前加的图片排在文字后面", "Pictures added before sit after the words"));
        book.AddNotePictures(legacy, [round, wide]);
        var picturesOnly = today.AddDays(1);
        book.AddNotePictures(picturesOnly, [wide, screenshot]);
        var many = today.AddDays(2);
        book.SetNote(many, Loc.T("装修参考", "Ideas for the flat"));
        var colors = new[] { Colors.SteelBlue, Colors.IndianRed, Colors.Goldenrod, Colors.SeaGreen, Colors.SlateBlue, Colors.Peru, Colors.CadetBlue, Colors.Orchid, Colors.Teal, Colors.Tomato };
        book.AddNotePictures(many, colors.Select((color, i) => Picture(800 + i * 40, 600, color, Colors.White)).ToList());

        async Task Resize(double width, double height) { _settings.AgendaWidth = width; _settings.AgendaHeight = height; Refresh(); await Settle(); }
        object Page() => Program.Field(_deck, "_agenda")!;
        void Choose(DateOnly day) => Program.Call(Page(), "Choose", [typeof(DateOnly)], day);
        void View(AgendaView view) => Program.Call(Page(), "SetView", [typeof(AgendaView)], view);
        void Redraw() => Program.Call(Page(), "Show", [typeof(bool)], true);
        async Task Shot(string name) { Redraw(); await Settle(); await Save("note-pictures-" + name, scale); }
        List<FrameworkElement> Pictures() => ((System.Collections.IEnumerable)Program.Call(Editor(), "Views", Type.EmptyTypes)!).Cast<FrameworkElement>().ToList();
        void HoverPicture(int index)
        {
            var all = Pictures();
            if (index >= all.Count) { Console.WriteLine("no picture to hover: " + index); return; }
            all[index].RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = UIElement.MouseEnterEvent });
        }
        object Editor() => Program.Field(Page(), "_noteEditor")!;
        RichTextBox Box() => (RichTextBox)Program.GetProperty(Editor(), "Box")!;

        SelectPage(DeckPage.Agenda);
        await Resize(760, 330);
        _deck.SetExpanded(true, true);
        await Settle();
        View(AgendaView.Note);
        {
            // Typing between two pictures side by side, line after line: the note must keep answering (a picture's width once
            // followed the scroll bar coming and going, and the two chased each other without end; the caret where two pictures
            // met, in neither line, hung the panel when typed at).
            var between = today.AddDays(5);
            book.SetNote(between, Loc.T("上面一行\n\n下面一行", "A line above\n\nA line below"));
            book.AddNotePictures(between, [screenshot, round]);
            var two = book.NotePictures(between);
            book.SetNoteContent(between, book.Note(between), [two[0] with { Line = 1, Column = 0 }, two[1] with { Line = 1, Column = 0 }], new Dictionary<string, byte[]>());
            // Tall panels a pixel apart, so that a line typed takes the note just past what shows of it at once in one of them.
            for (int height = 556; height <= 578; height += 2)
            {
                await Resize(760, height);
                Choose(today); await Settle();
                Program.SetField(Page(), "_noteDirty", false);
                Choose(between); await Settle();
                var box = Box();
                box.Focus();
                box.CaretPosition = (System.Windows.Documents.TextPointer)Program.Call(Editor(), "Position", [typeof(int), typeof(int)], 1, 1)!;
                if (height == 556) Console.WriteLine($"caret between the two pictures: in {box.CaretPosition.Parent?.GetType().Name}, height {box.CaretPosition.GetCharacterRect(System.Windows.Documents.LogicalDirection.Backward).Height:0.#}");
                var scroll = (ScrollViewer)box.Template.FindName("PART_ContentHost", box);
                for (int step = 0; step < 6; step++)
                {
                    var started = DateTime.UtcNow;
                    var composition = new TextComposition(InputManager.Current, box, Loc.T("字", "w"));
                    box.RaiseEvent(new TextCompositionEventArgs(Keyboard.PrimaryDevice, composition) { RoutedEvent = TextCompositionManager.TextInputEvent });
                    await Settle();
                    box.CaretPosition = box.CaretPosition.InsertParagraphBreak();
                    await Settle();
                    Console.WriteLine($"height {height} step {step}: settled in {(DateTime.UtcNow - started).TotalMilliseconds:0} ms, extent {scroll.ExtentHeight:0} of {scroll.ViewportHeight:0}");
                }
                if (height == 556)
                {
                    var typed = Program.Call(Editor(), "Read", Type.EmptyTypes)!;
                    Console.WriteLine("typed between: " + ((string)Program.GetProperty(typed, "Text")!).Replace("\n", " | ") + " ; "
                        + string.Join(", ", ((System.Collections.IEnumerable)Program.GetProperty(typed, "Pictures")!).Cast<AgendaPicture>().Select(each => $"line {each.Line} column {each.Column}")));
                    await Save("note-pictures-760-between-typed", scale);
                }
                Program.SetField(Page(), "_noteDirty", false);
            }
            await Resize(760, 330);
        }
        Choose(today); await Shot("760-words");
        HoverPicture(0); await Settle(); await Save("note-pictures-760-hover", scale);
        {
            // The wheel past the note's top and bottom stays with the note (it once went on to the panel and switched the page);
            // on a note with nothing to scroll it goes on to the panel.
            bool Kept(int delta)
            {
                var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta) { RoutedEvent = UIElement.MouseWheelEvent };
                var page = Program.GetProperty(_deck, "CurrentPage");
                Box().RaiseEvent(wheel);
                var after = Program.GetProperty(_deck, "CurrentPage");
                if (!Equals(page, after)) { Console.WriteLine($"the wheel switched the page: {page} to {after}"); SelectPage(DeckPage.Agenda); }
                return wheel.Handled;
            }
            var viewer = (ScrollViewer)Box().Template.FindName("PART_ContentHost", Box());
            viewer.ScrollToTop(); await Settle();
            bool top = Kept(120);
            viewer.ScrollToBottom(); await Settle();
            bool bottom = Kept(-120);
            Console.WriteLine($"wheel on a note that scrolls ({viewer.ScrollableHeight:0} to scroll): up at the top kept {top}, down at the bottom kept {bottom}");
            viewer.ScrollToTop();
            Program.SetField(Page(), "_noteDirty", false);
            Choose(today.AddDays(3)); await Settle();
            Console.WriteLine($"wheel on an empty note: kept {Kept(-120)}");
            Choose(today); await Settle();
        }
        {
            var box = Box();
            System.Windows.Documents.TextPointer At(int line, int offset) => (System.Windows.Documents.TextPointer)Program.Call(Editor(), "Position", [typeof(int), typeof(int)], line, offset)!;
            string Rect(System.Windows.Documents.TextPointer at)
            {
                var rect = at.GetCharacterRect(System.Windows.Documents.LogicalDirection.Backward);
                if (rect.IsEmpty) rect = at.GetCharacterRect(System.Windows.Documents.LogicalDirection.Forward);
                return $"top {rect.Top:0.#} height {rect.Height:0.#}";
            }
            // The first line's letters against the hint's: the hint must sit where typed words go; and a line of words is 21 high.
            var first = At(0, 1).GetCharacterRect(System.Windows.Documents.LogicalDirection.Forward);
            Console.WriteLine($"first letter at x={first.Left:0.##} y={first.Top:0.##} h={first.Height:0.##}; last line {Rect(At(3, 1))}");
            Console.WriteLine($"caret before the first picture: {Rect(At(1, 0))}; between the two: {Rect(At(1, 1))}; after them: {Rect(At(1, 2))}");
            Console.WriteLine($"caret beside the words of the third line: {Rect(At(2, 3))}; right after its picture: {Rect(At(2, parcel.IndexOf(Loc.T("，", ";"), StringComparison.Ordinal) + 2))}");
            void ReadBack(string name)
            {
                var content = Program.Call(Editor(), "Read", Type.EmptyTypes)!;
                Console.WriteLine(name + ": " + ((string)Program.GetProperty(content, "Text")!).Replace("\n", " | "));
                foreach (AgendaPicture each in (System.Collections.IEnumerable)Program.GetProperty(content, "Pictures")!)
                    Console.WriteLine($"  picture {each.Key[..6]} line {each.Line} column {each.Column} width {each.Width}");
            }
            ReadBack("read back");
            // Words and the pictures of the second line selected together.
            box.Selection.Select(At(0, 0), At(1, 2));
            await Settle(); await Save("note-pictures-760-selected", scale);
            box.Selection.Select(box.Document.ContentEnd, box.Document.ContentEnd);
            // Deleted with its button, then undone.
            int before = Pictures().Count;
            Program.Call(Editor(), "Remove", [Pictures()[0].GetType()], Pictures()[0]);
            await Settle();
            int deleted = Pictures().Count;
            Program.Call(Editor(), "Undo", Type.EmptyTypes);
            await Settle();
            Console.WriteLine($"pictures: {before}, after deleting {deleted}, after undoing {Pictures().Count}");
            // The round picture moved to the start of the note, then the move undone.
            var roundView = Pictures()[2];
            var start = box.TranslatePoint(At(0, 0).GetCharacterRect(System.Windows.Documents.LogicalDirection.Forward).TopLeft, (UIElement)Editor());
            Program.Call(Editor(), "Moved", [roundView.GetType(), typeof(Point)], roundView, new Point(start.X + 1, start.Y + 8));
            await Settle();
            ReadBack("moved to the start");
            Program.Call(Editor(), "Undo", Type.EmptyTypes);
            await Settle();
            ReadBack("move undone");
            // Copied from the note (the data it would put on the clipboard; the clipboard itself is not touched here) and pasted into
            // another day's note: a line break and a picture (as a picture is selected with the mouse), then words and pictures.
            async Task CopyAndPaste(string name, System.Windows.Documents.TextPointer from, System.Windows.Documents.TextPointer to, DateOnly into)
            {
                box.Selection.Select(from, to);
                var data = (DataObject)Program.Call(Editor(), "SelectionData", Type.EmptyTypes)!;
                string plain = data.GetDataPresent(DataFormats.UnicodeText) ? (string)data.GetData(DataFormats.UnicodeText)! : "(none)";
                string fragment = BrimDeck.Core.ClipboardSync.ClipboardHtml.Fragment((string)data.GetData(DataFormats.Html)!);
                Console.WriteLine($"{name} copied: formats {string.Join(",", data.GetFormats(false))}; words '{plain.Replace("\n", "\\n")}'; html pictures {System.Text.RegularExpressions.Regex.Matches(fragment, "<img").Count}");
                box.Selection.Select(box.Document.ContentEnd, box.Document.ContentEnd);
                Program.SetField(Page(), "_noteDirty", false);
                Choose(into); await Settle();
                if (Program.Call(Editor(), "PasteFrom", [typeof(IDataObject)], data) is Task pasting) await pasting;
                else Console.WriteLine($"{name}: pasted as words by the box");
                await Settle();
                ReadBack(name + " pasted");
                Program.SetField(Page(), "_noteDirty", false);
                Choose(today); await Settle();
                box = Box();
            }
            await CopyAndPaste("a picture with a line break", At(0, 49), At(1, 1), today.AddDays(7));
            await CopyAndPaste("words and pictures", At(0, 3), At(2, 4), today.AddDays(8));
            // A picture copied and pasted at the end of its own note: a second one, apart from the first; then the paste undone.
            await CopyAndPaste("a picture pasted again in its own note", At(0, 49), At(1, 1), today);
            Console.WriteLine($"pictures in the note: {Pictures().Count}, the two alike apart: {!ReferenceEquals(Pictures()[0], Pictures()[^1])}");
            await Save("note-pictures-760-pasted-again", scale);
            Program.Call(Editor(), "Undo", Type.EmptyTypes);
            await Settle();
            Console.WriteLine($"after undoing the paste: {Pictures().Count}");
            // A part of a web page pasted at the end of the first line: words, a picture, more words.
            string address = "data:image/png;base64," + Convert.ToBase64String(wide.Item2);
            var pieces = BrimDeck.Core.Agenda.NoteHtml.Pieces($"<p>{Loc.T("网页上的字", "Words on a page")}</p><div><img src=\"{address}\" alt=\"x\"><br></div><p>{Loc.T("图下面的字", "Words under it")}</p>");
            Console.WriteLine("page pieces: " + string.Join(" + ", pieces.Select(each => each.Words is { } words ? "'" + words.Replace("\n", "\\n") + "'" : "picture")));
            var task = (Task)Program.Call(Editor(), "PastePage", [typeof(IReadOnlyList<BrimDeck.Core.Agenda.NoteHtml.Piece>), typeof(System.Windows.Documents.TextPointer)], pieces, At(3, 5))!;
            await task; await Settle();
            ReadBack("page pasted");
            await Save("note-pictures-760-pasted", scale);
            Program.Call(Editor(), "Undo", Type.EmptyTypes);
            await Settle();
            // Shown over the note.
            Program.Call(Page(), "OpenPicture", [Pictures()[0].GetType()], Pictures()[0]);
            await Settle(); await Save("note-pictures-760-full", scale);
            Program.Call(Page(), "ClosePicture", Type.EmptyTypes);
            Program.Call(Page(), "OpenPicture", [Pictures()[1].GetType()], Pictures()[1]);
            await Settle(); await Save("note-pictures-760-full-tall", scale);
            Program.Call(Page(), "ClosePicture", Type.EmptyTypes);
            Program.SetField(Page(), "_noteDirty", false);
        }
        Choose(legacy); await Shot("760-legacy");
        Choose(picturesOnly); await Shot("760-only");
        Choose(many); await Shot("760-many");
        Choose(today.AddDays(3)); await Shot("760-empty");
        await Resize(460, 280);
        Choose(today); await Shot("460-words");
        Program.SetField(Page(), "_noteTyping", true); await Shot("460-typing"); Program.SetField(Page(), "_noteTyping", false);
        Choose(many); await Shot("460-many");
        await Resize(760, 140);
        Choose(today); await Shot("760x140-words");
        Choose(picturesOnly); await Shot("760x140-only");
        await Resize(440, 140);
        Choose(today); await Shot("440x140-words");
        _settings.PanelTheme = PanelThemes.Light;
        Type.GetType("BrimDeck.PanelTheme, BrimDeck")!.GetMethod("Use", Program.Any)!.Invoke(null, [_settings, false, false]);
        await Resize(760, 330);
        Choose(today); await Shot("light-760-words");
        HoverPicture(0); await Settle(); await Save("note-pictures-light-760-hover", scale);
    }
}
