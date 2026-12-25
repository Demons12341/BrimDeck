using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck;

// What the clipboard and file transfer page and its two settings pages say while the saved list does not show (ShelfService.Trouble).
internal static class ShelfTroubleText
{
    public static string Title(ShelfTrouble trouble) => trouble == ShelfTrouble.SetAside
        ? Loc.T("以前的记录和分类已损坏", "Earlier history and categories are damaged")
        : Loc.T("暂时无法读取已保存的记录和分类", "Saved history and categories cannot be read right now");

    // The page's one line.
    public static string Line(ShelfTrouble trouble) => trouble switch
    {
        ShelfTrouble.SetAside => Loc.T("以前的记录和分类已损坏，原文件已另存", "Earlier history is damaged; its file is set aside"),
        ShelfTrouble.FolderMissing => Loc.T("保存数据的文件夹不可用，暂不记录新内容", "Data folder unavailable; new copies not recorded"),
        _ => Loc.T("暂时无法读取已保存的记录和分类，正在自动重试", "Saved history cannot be read yet; trying again")
    };

    // The settings' explanation under the title.
    public static string Reason(ShelfService shelf) => shelf.Trouble switch
    {
        ShelfTrouble.SetAside => Loc.T($"原文件已另存为 {System.IO.Path.GetFileName(shelf.SetAsidePath)}，新的内容正常保存。",
            $"The file was set aside as {System.IO.Path.GetFileName(shelf.SetAsidePath)}. New content is saved as usual."),
        ShelfTrouble.FolderMissing => Loc.T("保存数据的文件夹不可用，可能是磁盘未连接。恢复之前不记录新复制的内容，新建的分类也不会保存。",
            "The data folder is unavailable; its drive may not be connected. Until it is back, new copies are not recorded and new categories are not saved."),
        ShelfTrouble.Denied => Loc.T("没有权限读取 shelf.dat。读取成功前，新的记录和分类不会保存。",
            "No permission to read shelf.dat. New history and categories are not saved until it can be read."),
        _ => Loc.T("shelf.dat 可能正被其他程序使用。读取成功前，新的记录和分类不会保存。",
            "Another program may be using shelf.dat. New history and categories are not saved until it can be read.")
    };

    public static string StillUnread => Loc.T("仍无法读取，稍后会自动重试", "Still cannot be read; it will be tried again");
}

public partial class MainWindow
{
    // The strip over the columns, and the space under it. The columns are laid out for the height left (ShelfLayoutFor).
    private static double TroubleHeight(double height) => height < 180 ? 28 : 34;
    private static double TroubleGap(double height) => height < 180 ? 4 : 8;
    private double TroubleRoom(double height) => _app.Shelf.Trouble == ShelfTrouble.None ? 0 : TroubleHeight(height) + TroubleGap(height);

    private Border ShelfTroubleBar(ShelfLayout layout, double height)
    {
        var shelf = _app.Shelf;
        var trouble = shelf.Trouble;
        string text = ShelfTroubleText.Line(trouble);
        var row = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
        var mark = new Path
        {
            Data = Geometry.Parse("M 8,2 L 14.6,13.6 L 1.4,13.6 Z M 8,6.4 L 8,9.6 M 8,11.5 L 8,11.6"), Stroke = UI.Brush(WarnColor), StrokeThickness = 1.4,
            StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false
        };
        row.Children.Add(mark);
        // Docked to the right, so the last one comes first.
        void Add(string label, Action click)
        {
            var button = PillButton(label, primary: false, click);
            if (button.Content is Border face) face.Height = 24;
            button.Margin = new Thickness(6, 0, 0, 0); button.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(button, System.Windows.Controls.Dock.Right); row.Children.Add(button);
        }
        if (trouble == ShelfTrouble.SetAside)
        {
            Add(Loc.T("知道了", "Got it"), shelf.DismissSetAside);
            Add(Loc.T("查看文件", "Show file"), () => { if (shelf.SetAsidePath is { } path) ShowInFolder(path); });
        }
        else Add(Loc.T("立即重试", "Try now"), () => { if (!shelf.Retry()) ShowShelfNotice(ShelfTroubleText.StillUnread); });
        var words = Label(text, layout.Body, Look.Primary, HorizontalAlignment.Left, left: 8);
        words.ToolTip = text;
        row.Children.Add(words);
        var bar = new SmoothBorder
        {
            Height = TroubleHeight(height), CornerRadius = new CornerRadius(Look.Corner(8)), Background = UI.Brush(Look.Fill), Padding = new Thickness(10, 0, 5, 0),
            VerticalAlignment = VerticalAlignment.Top, Child = row
        };
        AutomationProperties.SetName(bar, text); AutomationProperties.SetLiveSetting(bar, AutomationLiveSetting.Polite);
        return bar;
    }
}
