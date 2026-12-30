using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Linq;
using Microsoft.Win32;

static class Program
{
    internal const string ShowEvent = @"Local\DesktopGroups.Show";
    internal const string ExitEvent = @"Local\DesktopGroups.Exit";

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("--self-test")) return RunSelfTest();
        AppDomain.CurrentDomain.UnhandledException += (s, e) => LogFailure(e.ExceptionObject as Exception);
        if (args.Contains("--install-menu")) return DesktopMenu.SetEnabled(true) ? 0 : 1;
        if (args.Contains("--exit"))
        {
            SignalRunningCopy(ExitEvent);
            return 0;
        }
        bool first;
        using (var mutex = new System.Threading.Mutex(true, @"Local\DesktopGroups", out first))
        {
            if (!first)
            {
                SignalRunningCopy(ShowEvent);
                return 0;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var app = new DesktopGroups()) Application.Run(app);
        }
        return 0;
    }

    internal static void LogFailure(Exception error)
    {
        if (error == null) return;
        try
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DesktopGroups", "diagnostics.log");
            string entry = DateTime.Now.ToString("s") + " " + error.GetType().FullName +
                Environment.NewLine + error.StackTrace + Environment.NewLine;
            if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024) File.WriteAllText(path, entry);
            else File.AppendAllText(path, entry);
        }
        catch (Exception) { /* Diagnostics must not interrupt shutdown. */ }
    }

    static void SignalRunningCopy(string eventName)
    {
        try
        {
            using (var request = EventWaitHandle.OpenExisting(eventName)) request.Set();
        }
        catch (WaitHandleCannotBeOpenedException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal static string MoveItem(string source, string folder)
    {
        string name = Path.GetFileName(source);
        string target = Path.Combine(folder, name);
        if (String.Equals(source, target, StringComparison.OrdinalIgnoreCase)) return target;
        bool directory = Directory.Exists(source);
        if (!directory && !File.Exists(source)) throw new FileNotFoundException("找不到项目", source);
        string stem = directory ? name : Path.GetFileNameWithoutExtension(name);
        string extension = directory ? "" : Path.GetExtension(name);
        for (int suffix = 2; File.Exists(target) || Directory.Exists(target); suffix++)
            target = Path.Combine(folder, stem + " (" + suffix + ")" + extension);
        // Rename on the same drive. Across drives, let the Windows shell handle the move.
        if (String.Equals(Path.GetPathRoot(source), Path.GetPathRoot(target), StringComparison.OrdinalIgnoreCase))
        {
            if (directory) Directory.Move(source, target);
            else File.Move(source, target);
        }
        else if (directory)
            Microsoft.VisualBasic.FileIO.FileSystem.MoveDirectory(source, target);
        else
            Microsoft.VisualBasic.FileIO.FileSystem.MoveFile(source, target);
        return target;
    }

    static int RunSelfTest()
    {
        using (var icon = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("AppIcon.ico"))
            if (icon == null) return 28;
        if (!CheckSnap()) return 29;
        if (!CheckGlyph()) return 33;
        string root = Path.Combine(Path.GetTempPath(), "DesktopGroups-" + Guid.NewGuid().ToString("N"));
        string desktop = Directory.CreateDirectory(Path.Combine(root, "desktop")).FullName;
        string first = Directory.CreateDirectory(Path.Combine(root, "first")).FullName;
        string second = Directory.CreateDirectory(Path.Combine(root, "second")).FullName;
        try
        {
            string source = Path.Combine(desktop, "资料.txt");
            File.WriteAllText(source, "original");
            string grouped = MoveItem(source, first);
            if (File.Exists(source) || File.ReadAllText(grouped) != "original") return 1;
            File.WriteAllText(source, "existing");
            string restored = MoveItem(MoveItem(grouped, second), desktop);
            if (restored != Path.Combine(desktop, "资料 (2).txt") || File.ReadAllText(source) != "existing") return 2;
            string directory = Directory.CreateDirectory(Path.Combine(desktop, "项目")).FullName;
            File.WriteAllText(Path.Combine(directory, "子文件.txt"), "nested");
            if (!File.Exists(Path.Combine(MoveItem(directory, first), "子文件.txt"))) return 3;
            Application.EnableVisualStyles();
            if (!IconListView.CheckOverflow()) return 16;
            using (var app = new DesktopGroups(Path.Combine(root, "panels"), desktop))
            {
                try
                {
                    var panels = Application.OpenForms.OfType<GroupPanel>().ToArray();
                    if (panels.Length != 2 || panels.Any(p => !p.Visible)) return 4;
                    app.Transfer(new[] { restored }, panels[0].ItemsPath);
                    if (!File.Exists(Path.Combine(panels[0].ItemsPath, Path.GetFileName(restored)))) return 5;
                    string longName = "Digital Photo Professional 4 测试长名称";
                    Directory.CreateDirectory(Path.Combine(panels[0].ItemsPath, longName));
                    Directory.CreateDirectory(Path.Combine(panels[0].ItemsPath, "A"));
                    panels[0].RefreshItems();
                    var files = (IconListView)panels[0].Controls.Find("GroupIcons", true).Single();
                    var longItem = files.Items[longName];
                    files.Focus();
                    files.Items.Cast<ListViewItem>().First(i => i != longItem).Focused = true;
                    Size folded = longItem.Bounds.Size;
                    files.SelectFromPointer(longItem);
                    if (longItem.Bounds.Size != folded || folded.Height > files.IconCellSize.Height) return 22;
                    var shortItem = files.Items["A"];
                    files.SelectFromPointer(shortItem);
                    if (shortItem.Bounds.Size != folded || longItem.Bounds.Size != folded) return 23;
                    string movedName = files.Items[0].Name;
                    string movedPath = (string)files.Items[0].Tag;
                    int iconCount = files.Items.Count;
                    if (iconCount < 2) return 30;
                    panels[0].ReorderIcons(new[] { movedPath }, iconCount);
                    if (files.Items[iconCount - 1].Name != movedName || files.Items[0].Name == movedName) return 30;
                    int slot = files.IconCellSize.Width;
                    if (slot < 1 || files.IconInsertIndex(new Point(slot / 4, 2)) != 0
                        || files.IconInsertIndex(new Point(slot * 3 / 4, 2)) != 1) return 30;
                    using (var ordered = new GroupPanel(app, panels[0].Folder))
                    {
                        ordered.Show();
                        var orderedIcons = (IconListView)ordered.Controls.Find("GroupIcons", true).Single();
                        if (orderedIcons.Items.Count != iconCount || orderedIcons.Items[iconCount - 1].Name != movedName) return 30;
                    }
                    var button = (Button)panels[0].Controls.Find("PanelToggle", true).Single();
                    int height = panels[0].Height;
                    button.PerformClick();
                    if (panels[0].Height >= height) return 6;
                    XElement settings = XElement.Load(Path.Combine(panels[0].Folder, "panel.xml"));
                    if (!(bool)settings.Attribute("collapsed")) return 7;
                    button.PerformClick();
                    if (panels[0].Height != height) return 8;
                    var lockButton = (Button)panels[0].Controls.Find("PanelLock", true).Single();
                    lockButton.PerformClick();
                    if (!panels[0].Locked || lockButton.AccessibleName != "解锁分组") return 9;
                    using (var reopened = new GroupPanel(app, panels[0].Folder))
                        if (!reopened.Locked) return 10;
                    lockButton.PerformClick();
                    if (panels[0].Locked || (bool)XElement.Load(Path.Combine(panels[0].Folder, "panel.xml")).Attribute("locked")) return 11;
                    string doomed = Path.Combine(panels[0].ItemsPath, "待删.txt");
                    File.WriteAllText(doomed, "gone");
                    string outside = Path.Combine(desktop, "别删.txt");
                    File.WriteAllText(outside, "keep");
                    panels[0].RefreshItems();
                    var deleteItem = (ToolStripMenuItem)files.ContextMenuStrip.Items["DeleteItem"];
                    int beforeDelete = files.Items.Count;
                    lockButton.PerformClick();
                    if (deleteItem.Enabled || panels[0].DeleteItems(new[] { doomed }, false) || !File.Exists(doomed)) return 34;
                    lockButton.PerformClick();
                    if (!deleteItem.Enabled || !panels[0].DeleteItems(new[] { doomed, outside }, false)) return 34;
                    if (File.Exists(doomed) || !File.Exists(outside) || files.Items.Count != beforeDelete - 1) return 34;
                    string path = Path.Combine(panels[0].Folder, "panel.xml");
                    settings = XElement.Load(path);
                    settings.SetAttributeValue("width", 430);
                    settings.SetAttributeValue("height", 310);
                    settings.SetAttributeValue("columns", null); // A layout saved before width snapping.
                    settings.Save(path);
                    using (var resized = new GroupPanel(app, panels[0].Folder))
                    {
                        resized.Show();
                        var grid = (IconListView)resized.Controls.Find("GroupIcons", true).Single();
                        int step = grid.IconCellSize.Width;
                        int columns = Math.Max(1, 430 / step);
                        var snapped = new Size(columns * step, 310);
                        if (resized.Size != snapped || (int?)XElement.Load(path).Attribute("columns") != columns) return 12;
                        var resizedToggle = (Button)resized.Controls.Find("PanelToggle", true).Single();
                        if (resizedToggle.Right > resizedToggle.Parent.ClientSize.Width) return 15;
                        resizedToggle.PerformClick();
                        if (resized.Width != snapped.Width || resized.Height >= 310) return 13;
                        if (resizedToggle.Right > resizedToggle.Parent.ClientSize.Width) return 15;
                        resizedToggle.PerformClick();
                        if (resized.Size != snapped) return 14;
                    }
                    var sizeMenu = (ToolStripMenuItem)panels[0].Controls.Find("PanelOptions", true).Single().ContextMenuStrip.Items["IconSize"];
                    var size72 = sizeMenu.DropDownItems.OfType<ToolStripMenuItem>().SingleOrDefault(choice => (int)choice.Tag == 72);
                    if (!sizeMenu.Enabled || sizeMenu.DropDownItems.Count != 5 || size72 == null) return 31;
                    int beforeColumns = (int)XElement.Load(Path.Combine(panels[1].Folder, "panel.xml")).Attribute("columns");
                    size72.PerformClick();
                    int wideSlot = GroupPanel.IconSlotWidth(72);
                    var sized = (IconListView)panels[1].Controls.Find("GroupIcons", true).Single();
                    var otherIcons = (IconListView)panels[0].Controls.Find("GroupIcons", true).Single();
                    XElement sizedSettings = XElement.Load(Path.Combine(panels[1].Folder, "panel.xml"));
                    int sizedColumns = (int)sizedSettings.Attribute("columns");
                    var sharedAppearance = XElement.Load(Path.Combine(Path.GetDirectoryName(panels[1].Folder), "appearance.xml"));
                    if (sized.IconCellSize.Width != wideSlot || otherIcons.IconCellSize.Width != wideSlot
                        || panels[1].Width != sizedColumns * wideSlot || sizedColumns != beforeColumns
                        || (int?)sharedAppearance.Attribute("iconSize") != 72) return 31;
                    using (var sizedAgain = new GroupPanel(app, panels[1].Folder))
                    {
                        sizedAgain.Show();
                        var sizedGrid = (IconListView)sizedAgain.Controls.Find("GroupIcons", true).Single();
                        if (sizedGrid.IconCellSize.Width != wideSlot || sizedAgain.Width != sizedColumns * wideSlot) return 31;
                    }
                    lockButton.PerformClick();
                    if (sizeMenu.Enabled) return 32;
                    sizeMenu.DropDownItems.OfType<ToolStripMenuItem>().Single(choice => (int)choice.Tag == 96).PerformClick();
                    if (app.IconSize != 72) return 32;
                    var unlockedSizes = (ToolStripMenuItem)panels[1].Controls.Find("PanelOptions", true)
                        .Single().ContextMenuStrip.Items["IconSize"];
                    unlockedSizes.DropDownItems.OfType<ToolStripMenuItem>()
                        .Single(choice => (int)choice.Tag == 96).PerformClick();
                    int largerSlot = GroupPanel.IconSlotWidth(96);
                    if (app.IconSize != 96 || sized.IconCellSize.Width != largerSlot
                        || otherIcons.IconCellSize.Width != wideSlot) return 32;
                    using (var lockedAgain = new GroupPanel(app, panels[0].Folder))
                    {
                        var lockedGrid = (IconListView)lockedAgain.Controls.Find("GroupIcons", true).Single();
                        if (!lockedAgain.Locked || lockedGrid.IconCellSize.Width != wideSlot) return 32;
                    }
                    lockButton.PerformClick();
                    if (!sizeMenu.Enabled || otherIcons.IconCellSize.Width != largerSlot) return 32;
                    size72.PerformClick();
                    if (!CheckTodoEdits(app)) return 17;
                    if (!CheckPanelOptions(app, panels[0], panels[1])) return 21;
                }
                finally { app.ExitThread(); }
            }
            string tasksPath = Path.Combine(root, "panels", "todos.xml");
            var tasks = XElement.Load(tasksPath);
            tasks.Add(new XElement("task", new XAttribute("due", "2030-02-02"), "稍后"),
                new XElement("task", new XAttribute("due", "2030-02-01"), "先办"));
            tasks.Save(tasksPath);
            var appearancePath = Path.Combine(root, "panels", "appearance.xml");
            var appearance = XElement.Load(appearancePath);
            appearance.SetAttributeValue("glass", false);
            appearance.Save(appearancePath);
            using (var relaunched = new DesktopGroups(Path.Combine(root, "panels"), desktop))
            {
                try
                {
                    if (relaunched.IconSize != 72) return 31;
                    if (Application.OpenForms.OfType<TodoPanel>().Any(p => p.Visible)) return 18;
                    relaunched.OpenTodos();
                    var todo = Application.OpenForms.OfType<TodoPanel>().Single();
                    var list = (ListView)todo.Controls.Find("TodoList", true).Single();
                    var opacity = PanelOpacity(todo);
                    if (opacity.Value != (opacity.Enabled ? 41 : 60) ||
                        Application.OpenForms.OfType<GroupPanel>().Any(p => PanelOpacity(p).Value != opacity.Value)) return 26;
                    if (Application.OpenForms.OfType<DesktopPanel>().Any(p => GlassOption(p).Checked)) return 27;
                    if (Math.Abs(list.Font.SizeInPoints - 13f) > 0.2f) return 32;
                    if (todo.Location != new Point(32, 48) || list.Items.Count != 3
                        || !list.Items[0].Checked || list.Items[0].Text != "复核数据 & 图表") return 19;
                    if (list.Groups.Count != 3 || list.Items[2].Group != list.Groups[0]
                        || list.Items[1].Group != list.Groups[1] || list.Items[0].Group != list.Groups[2]) return 24;
                    list.Items[0].Checked = false;
                    list.Items[2].Checked = true;
                    var saved = XElement.Load(tasksPath);
                    if ((bool)saved.Element("task").Attribute("done")) return 20;
                    var earliest = saved.Elements("task").Single(task => task.Value == "先办");
                    if (!(bool)earliest.Attribute("done") || (string)earliest.Attribute("due") != "2030-02-01") return 25;
                }
                finally { relaunched.ExitThread(); }
            }
            return 0;
        }
        finally { Directory.Delete(root, true); }
    }

    static bool CheckTodoEdits(DesktopGroups app)
    {
        var todo = Application.OpenForms.OfType<TodoPanel>().Single();
        app.OpenTodos();
        if (Application.OpenForms.OfType<TodoPanel>().Single() != todo) return false;
        var input = (TextBox)todo.Controls.Find("TodoInput", true).Single();
        var submit = (Button)todo.Controls.Find("TodoSubmit", true).Single();
        var edit = (Button)todo.Controls.Find("TodoEdit", true).Single();
        var remove = (Button)todo.Controls.Find("TodoDelete", true).Single();
        var list = (ListView)todo.Controls.Find("TodoList", true).Single();
        input.Text = "  ";
        if (submit.Enabled) return false;
        input.Text = "  交材料 <A&B>  ";
        submit.PerformClick();
        input.Text = "交材料 <A&B>";
        submit.PerformClick();
        if (list.Items.Count != 2 || list.Items[0].Text != "交材料 <A&B>") return false;
        list.Items[0].Checked = true;
        list.Items[0].Selected = true;
        input.Text = "未提交的草稿";
        edit.PerformClick();
        input.Text = "取消这次编辑";
        edit.PerformClick();
        if (input.Text != "未提交的草稿" || list.Items[0].Text != "交材料 <A&B>") return false;
        edit.PerformClick();
        input.Text = "复核数据 & 图表";
        submit.PerformClick();
        if (!list.Items[0].Checked || input.Text != "未提交的草稿") return false;
        list.Items[1].Selected = true;
        remove.PerformClick();
        if (list.Items.Count != 1 || list.Items[0].Text != "复核数据 & 图表") return false;
        todo.SetFontStep(2);
        if (Math.Abs(list.Font.SizeInPoints - 13f) > 0.2f || !list.Items[0].Font.Strikeout) return false;
        todo.Location = new Point(32, 48);
        todo.Close();
        return !todo.Visible && !todo.IsDisposed;
    }

    static bool CheckSnap()
    {
        var other = new[] { new Rectangle(40, 100, 180, 140) };
        // Beside the other window, not flush against it: its right edge is 220, so the gap sits at 228.
        if (DesktopPanel.SnapEdges(new Rectangle(210, 108, 180, 140), other, 12, 8) != new Point(210, 100)) return false;
        if (DesktopPanel.SnapEdges(new Rectangle(400, 400, 180, 140), other, 12, 8) != new Point(400, 400)) return false;
        Point beside = DesktopPanel.SnapEdges(new Rectangle(224, 100, 180, 140), other, 12, 8);
        if (beside.X != 228 || beside.Y != 100) return false;
        Point rightOfTall = DesktopPanel.SnapEdges(new Rectangle(224, 112, 180, 55), other, 12, 8);
        if (rightOfTall != new Point(228, 100)) return false;
        Point rightOfTallOutsideReach = DesktopPanel.SnapEdges(new Rectangle(224, 113, 180, 55), other, 12, 8);
        if (rightOfTallOutsideReach != new Point(228, 113)) return false;
        var shortRight = new[] { new Rectangle(400, 100, 180, 55) };
        Point leftOfShort = DesktopPanel.SnapEdges(new Rectangle(208, 112, 180, 250), shortRight, 12, 8);
        if (leftOfShort != new Point(212, 100)) return false;
        Point leftOfShortOutsideReach = DesktopPanel.SnapEdges(new Rectangle(208, 113, 180, 250), shortRight, 12, 8);
        if (leftOfShortOutsideReach != new Point(212, 113)) return false;
        Point aligned = DesktopPanel.SnapEdges(new Rectangle(48, 108, 180, 140), other, 12, 8);
        if (aligned.X != 40 || aligned.Y != 100) return false;
        // The nearest window on the right owns the top. A window further right does not.
        var row = new[] {
            new Rectangle(40, 11, 180, 140),
            new Rectangle(416, 9, 180, 140),
            new Rectangle(604, 7, 180, 140) };
        Point tops = DesktopPanel.SnapEdges(new Rectangle(228, 11, 180, 140), row, 12, 8);
        if (tops.X != 228 || tops.Y != 9) return false;
        var column = new[] {
            new Rectangle(400, 900, 180, 140),
            new Rectangle(400, 100, 180, 140) };
        Point upper = DesktopPanel.SnapEdges(new Rectangle(212, 108, 180, 140), column, 12, 8);
        if (upper.X != 212 || upper.Y != 100) return false;
        Point lower = DesktopPanel.SnapEdges(new Rectangle(208, 880, 180, 140), column, 12, 8);
        if (lower != new Point(212, 880)) return false;

        var neighbor = new[] { new Rectangle(400, 100, 180, 140) };
        Rectangle resized = DesktopPanel.SnapResize(new Rectangle(40, 100, 350, 130), neighbor, 12, 8);
        if (resized.X != 40 || resized.Y != 100 || resized.Right != 392 || resized.Bottom != 240) return false;
        Rectangle alignedEdge = DesktopPanel.SnapResize(new Rectangle(40, 100, 530, 120), neighbor, 12, 8);
        if (alignedEdge.Right != 580 || alignedEdge.Top != 100) return false;
        Rectangle far = DesktopPanel.SnapResize(new Rectangle(40, 100, 200, 120), neighbor, 12, 8);
        return far.Width == 200 && far.Height == 120;
    }

    static bool CheckGlyph()
    {
        using (var raw = new Bitmap(48, 48, PixelFormat.Format32bppArgb))
        {
            using (var canvas = Graphics.FromImage(raw))
            {
                canvas.Clear(Color.Transparent);
                canvas.FillRectangle(Brushes.White, 16, 16, 16, 16);
            }
            using (Bitmap fitted = GroupPanel.FitGlyph(raw, 48))
            {
                Rectangle box = GroupPanel.ContentBounds(fitted);
                if (fitted.Width != 48 || box.Width < 40 || box.Height < 40) return false;
            }
        }
        using (var full = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
        {
            using (var canvas = Graphics.FromImage(full))
                canvas.Clear(Color.DodgerBlue);
            using (Bitmap fitted = GroupPanel.FitGlyph(full, 32))
            {
                Rectangle box = GroupPanel.ContentBounds(fitted);
                if (box.Width < 28 || box.Height < 28) return false;
            }
        }
        return true;
    }

    static TrackBar PanelOpacity(DesktopPanel panel)
    {
        return ((OpacitySetting)PanelSettings(panel)["BackgroundOpacity"]).Slider;
    }

    static ToolStripMenuItem GlassOption(DesktopPanel panel)
    {
        return (ToolStripMenuItem)PanelSettings(panel)["GlassEffect"];
    }

    static ToolStripItemCollection PanelSettings(DesktopPanel panel)
    {
        var menu = panel.Controls.Find("PanelOptions", true).Single().ContextMenuStrip;
        return ((ToolStripMenuItem)menu.Items["PanelSettings"]).DropDownItems;
    }

    static bool GlassMatches(GroupPanel panel, GroupPanel other, TodoPanel todo, bool enabled)
    {
        if (GlassOption(panel).Checked != enabled || GlassOption(other).Checked != enabled || GlassOption(todo).Checked != enabled) return false;
        if (other.CompositedSurface != panel.CompositedSurface || todo.CompositedSurface != panel.CompositedSurface) return false;
        var saved = XElement.Load(Path.Combine(Path.GetDirectoryName(panel.Folder), "appearance.xml"));
        return (bool)saved.Attribute("glass") == enabled;
    }

    static bool CheckPanelOptions(DesktopGroups app, GroupPanel panel, GroupPanel other)
    {
        var menu = panel.Controls.Find("PanelOptions", true).Single().ContextMenuStrip;
        var settings = ((ToolStripMenuItem)menu.Items["PanelSettings"]).DropDownItems;
        var glass = (ToolStripMenuItem)settings["GlassEffect"];
        var slider = ((OpacitySetting)settings["BackgroundOpacity"]).Slider;
        var otherSlider = PanelOpacity(other);
        var todo = Application.OpenForms.OfType<TodoPanel>().Single();
        var todoSlider = PanelOpacity(todo);
        var floating = (ToolStripMenuItem)menu.Items["FloatOnTop"];
        bool native = panel.CompositedSurface;
        if (slider.Value != 60 || !glass.Checked || !GlassOption(other).Checked || !GlassOption(todo).Checked
            || floating.Checked || panel.TopMost || (panel.Region == null) != native) return false;
        floating.PerformClick();
        if (slider.Enabled)
        {
            slider.Value = 100;
            if (panel.Opacity != 1) return false;
            glass.PerformClick();
            if (!GlassMatches(panel, other, todo, false)) return false;
            slider.Value = 37;
            if (otherSlider.Value != 37 || todoSlider.Value != 37) return false;
            if (!panel.CompositedSurface && Math.Abs(panel.Opacity - .37) > .01) return false;
        }
        if (!panel.TopMost || other.TopMost) return false;
        using (var restored = new GroupPanel(app, panel.Folder))
        {
            restored.ShowOnDesktop();
            var options = restored.Controls.Find("PanelOptions", true).Single().ContextMenuStrip;
            var appearance = ((ToolStripMenuItem)options.Items["PanelSettings"]).DropDownItems;
            if (!restored.TopMost || !((ToolStripMenuItem)options.Items["FloatOnTop"]).Checked
                || ((OpacitySetting)appearance["BackgroundOpacity"]).Slider.Value != slider.Value
                || ((ToolStripMenuItem)appearance["GlassEffect"]).Checked != glass.Checked) return false;
        }
        if (slider.Enabled)
        {
            glass.PerformClick();
            if (!GlassMatches(panel, other, todo, true)) return false;
            otherSlider.Value = 41;
            if (slider.Value != 41 || todoSlider.Value != 41) return false;
        }
        floating.PerformClick();
        return !panel.TopMost && panel.CompositedSurface == native && glass.Checked && (panel.Region == null) == native;
    }
}

static class StartupShortcut
{
    const string ShortcutName = "DesktopGroups.lnk";
    static readonly string Executable = typeof(StartupShortcut).Assembly.Location;

    static string StartupFolder
    {
        get
        {
            string folder = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            if (String.IsNullOrEmpty(folder)) throw new IOException("找不到当前用户的启动文件夹。");
            return folder;
        }
    }

    internal static bool Enabled
    {
        get
        {
            string folder = StartupFolder;
            return Directory.Exists(folder) && FindShortcuts(folder).Length != 0;
        }
    }

    internal static void SetEnabled(bool enabled)
    {
        string folder = StartupFolder;
        if (!enabled && !Directory.Exists(folder)) return;
        string[] shortcuts = FindShortcuts(folder);
        if (!enabled)
        {
            foreach (string path in shortcuts) File.Delete(path);
            return;
        }
        if (shortcuts.Length != 0) return;

        Directory.CreateDirectory(folder);
        string shortcutPath = Path.Combine(folder, ShortcutName);
        if (File.Exists(shortcutPath)) throw new IOException("启动文件夹中已有同名快捷方式。");
        UseShortcut(shortcutPath, shortcut =>
        {
            SetProperty(shortcut, "TargetPath", Executable);
            SetProperty(shortcut, "WorkingDirectory", Path.GetDirectoryName(Executable));
            SetProperty(shortcut, "Description", "登录 Windows 时启动小小桌面");
            shortcut.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            return true;
        });
    }

    static string[] FindShortcuts(string folder)
    {
        if (!Directory.Exists(folder)) return new string[0];
        return Directory.GetFiles(folder, "*.lnk").Where(path => UseShortcut(path, shortcut =>
        {
            string target = GetProperty(shortcut, "TargetPath");
            string arguments = GetProperty(shortcut, "Arguments").Trim();
            return String.Equals(target, Executable, StringComparison.OrdinalIgnoreCase)
                && (arguments.Length == 0 || arguments == "--show");
        })).ToArray();
    }

    static bool UseShortcut(string path, Func<object, bool> action)
    {
        object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
        try
        {
            object shortcut = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod,
                null, shell, new object[] { path });
            try { return action(shortcut); }
            finally { Marshal.ReleaseComObject(shortcut); }
        }
        finally { Marshal.ReleaseComObject(shell); }
    }

    static string GetProperty(object shortcut, string name)
    {
        return (string)shortcut.GetType().InvokeMember(name, BindingFlags.GetProperty, null, shortcut, null) ?? "";
    }

    static void SetProperty(object shortcut, string name, string value)
    {
        shortcut.GetType().InvokeMember(name, BindingFlags.SetProperty, null, shortcut, new object[] { value });
    }
}

static class DesktopMenu
{
    const string Prefix = @"Software\Classes\DesktopBackground\Shell\XiaoXiaoDesktop.";
    static readonly string Exe = "\"" + Application.ExecutablePath + "\"";

    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(uint change, uint flags, IntPtr item1, IntPtr item2);

    static bool Matches(string verb, string argument)
    {
        using (var key = Registry.CurrentUser.OpenSubKey(Prefix + verb + @"\command"))
            return key != null && String.Equals(key.GetValue("") as string, Exe + " " + argument,
                StringComparison.OrdinalIgnoreCase);
    }

    internal static bool Enabled
    {
        get
        {
            try { return Matches("Start", "--show") && Matches("Exit", "--exit"); }
            catch (Exception ex) { Program.LogFailure(ex); return false; }
        }
    }

    static void SetVerb(string verb, string caption, string argument, bool enabled)
    {
        if (!enabled)
        {
            if (Matches(verb, argument)) Registry.CurrentUser.DeleteSubKeyTree(Prefix + verb, false);
            return;
        }
        using (var key = Registry.CurrentUser.CreateSubKey(Prefix + verb))
        {
            key.SetValue("", caption);
            key.SetValue("Icon", Exe + ",0");
            using (var command = key.CreateSubKey("command")) command.SetValue("", Exe + " " + argument);
        }
    }

    internal static bool SetEnabled(bool enabled)
    {
        try
        {
            SetVerb("Start", "启动小小桌面", "--show", enabled);
            SetVerb("Exit", "关闭小小桌面", "--exit", enabled);
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
            return Enabled == enabled;
        }
        catch (Exception ex) { Program.LogFailure(ex); return false; }
    }
}

sealed class ShellHook : NativeWindow
{
    const int DesktopMessage = 0x8000 + 4;
    const uint ForegroundChanged = 3;
    const uint ObjectReorder = 0x8004;
    readonly WinEventProc desktopCallback;
    readonly IntPtr foregroundHook, reorderHook;
    readonly System.Windows.Forms.Timer layerTimer = new System.Windows.Forms.Timer { Interval = 60 };

    [DllImport("user32.dll")]
    static extern IntPtr GetDesktopWindow();
    delegate void WinEventProc(IntPtr hook, uint eventId, IntPtr window, int objectId,
        int childId, uint threadId, uint time);

    [DllImport("user32.dll")]
    static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEventProc callback,
        uint process, uint thread, uint flags);

    [DllImport("user32.dll")]
    static extern bool UnhookWinEvent(IntPtr hook);

    const int ResumeMessage = 0x8000 + 1;
    const int ShowMessage = 0x8000 + 2;
    const int ExitMessage = 0x8000 + 3;
    readonly int taskbarCreated;
    readonly Action<bool> wake;
    readonly Action close;

    internal ShellHook(Action<bool> wake, Action close)
    {
        this.wake = wake;
        this.close = close;
        taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        CreateHandle(new CreateParams
        {
            Caption = "小小桌面",
            Style = unchecked((int)0x80000000),
            ExStyle = 0x00000080 | 0x08000000,
            Width = 0,
            Height = 0
        });
        // Show Desktop can reorder top-level windows while Explorer already has focus.
        // Coalesce notifications and check again after the shell animation settles.
        int remainingChecks = 0;
        layerTimer.Tick += (s, e) =>
        {
            if (--remainingChecks == 0) layerTimer.Stop();
            DesktopPanel.CheckDesktopLayer();
        };
        desktopCallback = (hook, id, window, obj, child, thread, time) =>
        {
            if (Handle == IntPtr.Zero) return;
            if (id == ObjectReorder && window != GetDesktopWindow()) return;
            if (id == ForegroundChanged && !DesktopPanel.IsDesktopHost(window)) return;
            if (remainingChecks == 0) PostMessage(Handle, DesktopMessage, IntPtr.Zero, IntPtr.Zero);
            remainingChecks = 6;
        };
        foregroundHook = SetWinEventHook(ForegroundChanged, ForegroundChanged, IntPtr.Zero,
            desktopCallback, 0, 0, 2); // WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS
        reorderHook = SetWinEventHook(ObjectReorder, ObjectReorder, IntPtr.Zero, desktopCallback, 0, 0, 2);
    }

    internal void CloseShellHook()
    {
        if (foregroundHook != IntPtr.Zero) UnhookWinEvent(foregroundHook);
        if (reorderHook != IntPtr.Zero) UnhookWinEvent(reorderHook);
        layerTimer.Dispose();
        DestroyHandle();
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr hwnd, int message, IntPtr wparam, IntPtr lparam);

    internal void RequestResume()
    {
        if (Handle != IntPtr.Zero) PostMessage(Handle, ResumeMessage, IntPtr.Zero, IntPtr.Zero);
    }

    internal void RequestCommand(bool exit)
    {
        if (Handle != IntPtr.Zero) PostMessage(Handle, exit ? ExitMessage : ShowMessage, IntPtr.Zero, IntPtr.Zero);
    }

    protected override void WndProc(ref Message message)
    {
        const int power = 0x0218;
        if (message.Msg == DesktopMessage)
        {
            layerTimer.Start();
            DesktopPanel.CheckDesktopLayer();
            return;
        }
        if (message.Msg == ExitMessage) { close(); return; }
        if (message.Msg == taskbarCreated || message.Msg == 0x007E || message.Msg == 0x0320 ||
            (message.Msg == 0x001A && message.WParam == new IntPtr(0x0014))) wake(false);
        else if (message.Msg == ResumeMessage) wake(false);
        else if (message.Msg == ShowMessage) wake(true);
        else if (message.Msg == power)
        {
            int code = message.WParam.ToInt32();
            if (code == 0x0012 || code == 0x0007) wake(false);
        }
        base.WndProc(ref message);
    }
}

sealed class DesktopGroups : ApplicationContext
{
    readonly string root;
    readonly string desktop;
    readonly List<GroupPanel> groups = new List<GroupPanel>();
    readonly NotifyIcon tray;
    readonly Icon mark;
    readonly TodoPanel todos;
    internal static Icon WindowMark;
    readonly bool sessionOwned;
    EventWaitHandle showRequest, exitRequest;
    Thread commandThread;
    ShellHook shell;
    System.Windows.Forms.Timer wakeTimer, desktopTimer;
    bool showAllOnWake;
    ListViewItem hoverSelection;
    volatile bool exiting;
    bool confirmingExit;
    bool appearancePending;
    internal int BackgroundOpacity { get; private set; }
    internal bool LiquidGlass { get; private set; }
    internal int IconSize { get; private set; }
    internal Color FontColor { get; private set; }
    internal event Action BackgroundOpacityChanged;
    internal event Action LiquidGlassChanged;
    internal event Action FontColorChanged;

    static Icon LoadMark(Size size)
    {
        using (var stream = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("AppIcon.ico"))
        {
            if (stream == null) return (Icon)SystemIcons.Application.Clone();
            return new Icon(stream, size);
        }
    }

    public DesktopGroups(string testRoot = null, string testDesktop = null)
    {
        sessionOwned = testRoot == null;
        if (sessionOwned)
        {
            showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowEvent);
            exitRequest = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ExitEvent);
        }
        root = testRoot ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopGroups");
        desktop = testDesktop ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        Directory.CreateDirectory(root);
        string[] folders = Directory.GetDirectories(root);
        LoadAppearance(folders);
        var menu = new ContextMenuStrip { Font = PanelTypography.Body };
        menu.Items.Add("新建分组", null, (s, e) => AddGroup());
        menu.Items.Add("显示所有分组", null, (s, e) => BringDesktopBack(true));
        menu.Items.Add("待办事项", null, (s, e) => OpenTodos());
        menu.Items.Add("整理桌面文件…", null, (s, e) => ImportFiles());
        if (sessionOwned)
        {
            var desktopMenu = new ToolStripMenuItem("桌面右键菜单");
            menu.Opening += (s, e) => desktopMenu.Checked = DesktopMenu.Enabled;
            desktopMenu.Click += (s, e) =>
            {
                if (!DesktopMenu.SetEnabled(!desktopMenu.Checked))
                    MessageBox.Show("无法更新当前账户的桌面右键菜单。", "小小桌面");
            };
            menu.Items.Add(desktopMenu);
        }
        menu.Items.Add("退出", null, (s, e) => RequestExit());
        mark = LoadMark(SystemInformation.SmallIconSize);
        WindowMark = LoadMark(new Size(32, 32));
        tray = new NotifyIcon { Icon = mark, Text = "小小桌面", ContextMenuStrip = menu, Visible = testRoot == null };
        tray.DoubleClick += (s, e) => BringDesktopBack(true);
        foreach (string folder in folders)
            groups.Add(new GroupPanel(this, folder));
        if (groups.Count == 0)
        {
            Create("工作");
            Create("常用");
        }
        todos = new TodoPanel(this, root, InitialTodoBounds());
        foreach (var group in groups) group.ShowOnDesktop();
        if (todos.OpenOnStartup) todos.ShowOnDesktop();
        if (!sessionOwned) return;
        shell = new ShellHook(ScheduleWake, RequestExit);
        SystemEvents.PowerModeChanged += OnPowerMode;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        Application.ThreadException += OnThreadException;
        commandThread = new Thread(WaitForCommand) { IsBackground = true, Name = "小小桌面" };
        commandThread.Start();
        ScheduleWake(false);
        desktopTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        desktopTimer.Tick += (s, e) => DesktopPanel.CheckDesktopLayer();
        desktopTimer.Start();
    }

    void OnThreadException(object sender, ThreadExceptionEventArgs e)
    {
        Program.LogFailure(e.Exception);
        if (exiting) return;
        try { tray.ShowBalloonTip(4000, "小小桌面", "操作未完成，已记录异常。双击程序可重新显示窗口。", ToolTipIcon.Warning); }
        catch (System.ComponentModel.Win32Exception) { /* Explorer may still be restarting. */ }
    }

    void RequestExit()
    {
        if (exiting || confirmingExit) return;
        confirmingExit = true;
        try
        {
            if (Application.OpenForms.Cast<Form>().Any(f => f.Modal)) return;
            if (todos.HasDraft && MessageBox.Show("待办内容尚未保存，放弃编辑并退出小小桌面？",
                "小小桌面", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2)
                != DialogResult.Yes) return;
            ExitThread();
        }
        finally { confirmingExit = false; }
    }

    void OnPowerMode(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume && shell != null) shell.RequestResume();
    }

    void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionUnlock && shell != null) shell.RequestResume();
    }

    void WaitForCommand()
    {
        var requests = new WaitHandle[] { exitRequest, showRequest };
        while (!exiting)
        {
            int command = WaitHandle.WaitAny(requests);
            if (!exiting) shell.RequestCommand(command == 0);
        }
    }

    void ScheduleWake(bool showAll)
    {
        if (exiting) return;
        if (showAll) showAllOnWake = true;
        if (wakeTimer == null)
        {
            wakeTimer = new System.Windows.Forms.Timer { Interval = 800 };
            wakeTimer.Tick += (s, e) =>
            {
                wakeTimer.Stop();
                bool all = showAllOnWake;
                showAllOnWake = false;
                BringDesktopBack(all);
            };
        }
        wakeTimer.Stop();
        wakeTimer.Start();
    }

    void BringDesktopBack(bool showAll)
    {
        if (exiting) return;
        if (!showAll) RefreshTray();
        DesktopPanel.InvalidateDesktopAnchor();
        if (showAll)
        {
            ShowGroups();
            if (todos.OpenOnStartup) todos.ShowOnDesktop();
        }
        foreach (var panel in Application.OpenForms.OfType<DesktopPanel>().ToArray())
            if (panel.Visible) panel.RepairAfterResume();
    }

    void RefreshTray()
    {
        if (!sessionOwned) return;
        tray.Visible = false;
        tray.Icon = mark;
        tray.Text = "小小桌面";
        tray.Visible = true;
    }

    static XElement ReadAppearanceSource(string path)
    {
        try { return XElement.Load(path); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (System.Xml.XmlException) { return null; }
    }

    void LoadAppearance(string[] folders)
    {
        LiquidGlass = true;
        IconSize = 48;
        var saved = ReadAppearanceSource(Path.Combine(root, "appearance.xml"));
        string fontColor = saved == null ? null : (string)saved.Attribute("fontColor");
        int rgb;
        if (fontColor != null && fontColor.Length == 6 &&
            Int32.TryParse(fontColor, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb))
            FontColor = Color.FromArgb(rgb | unchecked((int)0xff000000));
        int percent = 0;
        bool opacityFromFile = saved != null && Int32.TryParse((string)saved.Attribute("opacity"), out percent);
        if (opacityFromFile) BackgroundOpacity = Math.Max(0, Math.Min(100, percent));
        bool glassFromFile = false;
        if (saved != null && saved.Attribute("glass") != null)
        {
            bool glass;
            if (Boolean.TryParse((string)saved.Attribute("glass"), out glass))
            {
                LiquidGlass = glass;
                glassFromFile = true;
            }
        }
        int icon = 0;
        bool iconFromFile = saved != null && Int32.TryParse((string)saved.Attribute("iconSize"), out icon) && IsIconSize(icon);
        if (iconFromFile) IconSize = icon;
        if (opacityFromFile && glassFromFile && iconFromFile) return;

        // Upgrade once. A saved slider value takes precedence over the older on/off setting.
        // The newest panel that recorded a glass choice supplies the shared blur switch.
        var paths = folders.Select(folder => Path.Combine(folder, "panel.xml"))
            .Concat(new[] { Path.Combine(root, "todo-window.xml") }).Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc).ThenBy(path => path, StringComparer.OrdinalIgnoreCase);
        int? migrated = null;
        bool opacitySettled = opacityFromFile;
        bool glassSettled = glassFromFile;
        bool iconSettled = iconFromFile;
        foreach (string path in paths)
        {
            var panel = ReadAppearanceSource(path);
            if (panel == null) continue;
            if (!opacitySettled)
            {
                if (Int32.TryParse((string)panel.Attribute("opacity"), out percent))
                {
                    migrated = Math.Max(0, Math.Min(100, percent));
                    opacitySettled = true;
                }
                else
                {
                    if (!migrated.HasValue && (string)panel.Attribute("opaque") == "true") migrated = 100;
                    if (!migrated.HasValue && (string)panel.Attribute("glass") == "false") migrated = 80;
                }
            }
            if (!glassSettled && panel.Attribute("glass") != null)
            {
                bool glass;
                if (Boolean.TryParse((string)panel.Attribute("glass"), out glass))
                {
                    LiquidGlass = glass;
                    glassSettled = true;
                }
            }
            if (!iconSettled)
            {
                int panelIcon;
                if (Int32.TryParse((string)panel.Attribute("iconSize"), out panelIcon) && IsIconSize(panelIcon))
                {
                    IconSize = panelIcon;
                    iconSettled = true;
                }
            }
            if (opacitySettled && glassSettled && iconSettled) break;
        }
        if (!opacityFromFile) BackgroundOpacity = migrated ?? 60;
        appearancePending = true;
        SaveAppearance();
    }

    internal void SetBackgroundOpacity(int percent)
    {
        if (BackgroundOpacity == percent) return;
        BackgroundOpacity = percent;
        appearancePending = true;
        if (BackgroundOpacityChanged != null) BackgroundOpacityChanged();
    }

    internal void SetLiquidGlass(bool enabled)
    {
        if (LiquidGlass == enabled) return;
        LiquidGlass = enabled;
        appearancePending = true;
        if (LiquidGlassChanged != null) LiquidGlassChanged();
    }

    internal static bool IsIconSize(int size)
    {
        return GroupPanel.IconSizes.Contains(size);
    }

    internal void SetIconSize(int size)
    {
        if (!IsIconSize(size) || IconSize == size) return;
        IconSize = size;
        appearancePending = true;
        foreach (var group in groups.ToArray())
            if (group.UseIconSize(size)) group.Save();
        SaveAppearance();
    }

    internal void SetFontColor(Color color)
    {
        if (FontColor.Equals(color)) return;
        FontColor = color;
        appearancePending = true;
        if (FontColorChanged != null) FontColorChanged();
        SaveAppearance();
    }

    internal void SaveAppearance()
    {
        if (!appearancePending) return;
        try
        {
            DesktopPanel.WriteXml(Path.Combine(root, "appearance.xml"), new XElement("appearance",
                new XAttribute("opacity", BackgroundOpacity), new XAttribute("glass", LiquidGlass),
                new XAttribute("iconSize", IconSize),
                FontColor.IsEmpty ? null : new XAttribute("fontColor",
                    (FontColor.ToArgb() & 0xffffff).ToString("X6", CultureInfo.InvariantCulture))));
            appearancePending = false;
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
            MessageBox.Show(ex.Message, "无法保存窗口外观", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    Rectangle InitialTodoBounds()
    {
        Rectangle area = Screen.PrimaryScreen.WorkingArea;
        Size size = TodoPanel.InitialSize;
        int left = Math.Max(area.Left, Math.Min(area.Left + SystemInformation.IconSpacingSize.Width + 16, area.Right - size.Width));
        int top = area.Top + 16;
        // Start beside the desktop icons and use a gap between existing panels when possible.
        var xs = new[] { left }.Concat(groups.Select(g => g.Right + 12));
        var ys = new[] { top }.Concat(groups.Select(g => g.Bottom + 12).OrderBy(y => y));
        foreach (int y in ys)
            foreach (int x in xs)
            {
                var candidate = new Rectangle(new Point(x, y), size);
                if (area.Contains(candidate) && !groups.Any(g => g.Bounds.IntersectsWith(candidate)))
                    return candidate;
            }
        return new Rectangle(new Point(left, top), size);
    }

    public void OpenTodos() { todos.OpenForInput(); }

    internal void EnableFileHover(IconListView list)
    {
        list.MouseMove += SelectFileUnderPointer;
        list.MouseDown += KeepManualSelection;
        list.KeyDown += KeepManualSelection;
    }

    void KeepManualSelection(object sender, EventArgs e)
    {
        if (hoverSelection != null && hoverSelection.ListView == sender) hoverSelection = null;
    }

    void SelectFileUnderPointer(object sender, MouseEventArgs e)
    {
        var list = (IconListView)sender;
        if (e.Button != MouseButtons.None || Control.MouseButtons != MouseButtons.None ||
            Control.ModifierKeys != Keys.None || list.Capture || list.SelectedIndices.Count > 1 ||
            list.ActiveFileMenu != null || (list.ContextMenuStrip != null && list.ContextMenuStrip.Visible)) return;

        var hit = list.GetItemAt(e.X, e.Y);
        if (hit == null || (hit == hoverSelection && hit.Selected)) return;
        // Only release a selection we made. Clicked selections belong to their own panel.
        if (hoverSelection != null && hoverSelection.ListView != null && hoverSelection.ListView != list &&
            hoverSelection.ListView.SelectedIndices.Count == 1 && hoverSelection.Selected)
            hoverSelection.Selected = false;
        hoverSelection = null;
        if (hit.Selected) return;
        list.SelectFromPointer(hit);
        hoverSelection = hit;
    }

    void ShowGroups()
    {
        foreach (var group in groups)
        {
            group.RefreshItems();
            group.ShowOnDesktop();
        }
    }

    public void AddGroup()
    {
        string name = Prompt("新建分组", "");
        if (name != null) Create(name).ShowOnDesktop();
    }

    GroupPanel Create(string name)
    {
        var group = new GroupPanel(this, Directory.CreateDirectory(Path.Combine(root, Guid.NewGuid().ToString("N"))).FullName);
        group.Rename(name);
        Rectangle area = Screen.PrimaryScreen.WorkingArea;
        const int margin = 12, gap = 14;
        int stride = group.Width + gap;
        int columns = Math.Max(1, (area.Width - margin + gap) / stride);
        int index = groups.Count;
        group.Location = new Point(area.Left + margin + index % columns * stride, area.Top + 20 + index / columns * 70);
        group.KeepOnScreen();
        group.Save();
        groups.Add(group);
        return group;
    }

    public void ImportFiles(GroupPanel group = null)
    {
        if (group == null)
        {
            if (groups.Count == 0) { AddGroup(); if (groups.Count == 0) return; }
            using (var dialog = new Form { Text = "选择分组", Font = PanelTypography.Body, StartPosition = FormStartPosition.CenterScreen, ClientSize = new Size(310, 100), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false })
            {
                var picker = new ComboBox { Left = 12, Top = 12, Width = 286, DropDownStyle = ComboBoxStyle.DropDownList };
                picker.Items.AddRange(groups.Select(g => g.Title).Cast<object>().ToArray());
                picker.SelectedIndex = 0;
                var next = new Button { Text = "选择桌面文件", Left = 168, Top = 50, Width = 130, Height = dialog.Font.Height + 8, DialogResult = DialogResult.OK };
                dialog.Controls.AddRange(new Control[] { picker, next });
                dialog.AcceptButton = next;
                if (dialog.ShowDialog() != DialogResult.OK) return;
                group = groups[picker.SelectedIndex];
            }
        }
        if (group.Locked)
        {
            MessageBox.Show(group, "请先解锁分组。", "分组已锁定");
            return;
        }
        using (var picker = new OpenFileDialog { InitialDirectory = desktop, Multiselect = true, DereferenceLinks = false, Title = "选择要移入分组的桌面文件" })
            if (picker.ShowDialog(group) == DialogResult.OK) Transfer(picker.FileNames, group.ItemsPath);
    }

    public void Transfer(IEnumerable<string> paths, string destination)
    {
        var errors = new List<string>();
        foreach (string path in paths)
        {
            try
            {
                string full = Path.GetFullPath(path);
                string parent = Path.GetDirectoryName(full);
                string commonDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
                bool allowed = String.Equals(parent, desktop, StringComparison.OrdinalIgnoreCase)
                    || String.Equals(parent, commonDesktop, StringComparison.OrdinalIgnoreCase)
                    || groups.Any(g => String.Equals(parent, g.ItemsPath, StringComparison.OrdinalIgnoreCase));
                if (!allowed) throw new IOException("请选择桌面或分组中的项目。");
                if (groups.Any(g => g.Locked &&
                    (String.Equals(g.ItemsPath, parent, StringComparison.OrdinalIgnoreCase)
                    || String.Equals(g.ItemsPath, destination, StringComparison.OrdinalIgnoreCase))))
                    throw new IOException("请先解锁分组。");
                Program.MoveItem(full, destination);
            }
            catch (Exception ex) { errors.Add(Path.GetFileName(path) + "  " + ex.Message); }
        }
        foreach (var group in groups) group.RefreshItems();
        if (errors.Count > 0) MessageBox.Show(String.Join(Environment.NewLine, errors), "部分项目未能移动", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    public void Restore(IEnumerable<string> paths) { Transfer(paths, desktop); }

    public void Remove(GroupPanel group)
    {
        if (Directory.EnumerateFileSystemEntries(group.ItemsPath).Any())
        {
            MessageBox.Show(group, "请先将分组内的项目移回桌面或移到其他分组。", "分组还有项目");
            return;
        }
        try
        {
            Directory.Delete(group.ItemsPath);
            File.Delete(Path.Combine(group.Folder, "panel.xml"));
            File.Delete(Path.Combine(group.Folder, "order.xml"));
            Directory.Delete(group.Folder);
            groups.Remove(group);
            group.Dispose();
        }
        catch (IOException ex) { MessageBox.Show(group, ex.Message, "无法删除分组"); }
        catch (UnauthorizedAccessException ex) { MessageBox.Show(group, ex.Message, "无法删除分组"); }
    }

    public bool Exiting { get { return exiting; } }

    protected override void ExitThreadCore()
    {
        exiting = true;
        if (sessionOwned)
        {
            Application.ThreadException -= OnThreadException;
            SystemEvents.PowerModeChanged -= OnPowerMode;
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            exitRequest.Set();
            commandThread.Join();
            exitRequest.Dispose();
            showRequest.Dispose();
        }
        if (desktopTimer != null) desktopTimer.Dispose();
        if (wakeTimer != null) wakeTimer.Dispose();
        SaveAppearance();
        foreach (var group in groups) group.Close();
        todos.Close();
        if (shell != null) shell.CloseShellHook();
        tray.Dispose();
        if (mark != null) mark.Dispose();
        if (WindowMark != null) WindowMark.Dispose();
        WindowMark = null;
        base.ExitThreadCore();
    }

    internal static string Prompt(string title, string value, int maxLength = 60)
    {
        using (var dialog = new Form { Text = title, Font = PanelTypography.Body, StartPosition = FormStartPosition.CenterScreen, ClientSize = new Size(310, 100), FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false })
        {
            var input = new TextBox { Left = 12, Top = 12, Width = 286, Text = value, MaxLength = maxLength };
            var ok = new Button { Text = "确定", Left = 218, Top = 52, Width = 80, Height = dialog.Font.Height + 8, DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "取消", Left = 130, Top = 52, Width = 80, Height = dialog.Font.Height + 8, DialogResult = DialogResult.Cancel };
            dialog.Controls.AddRange(new Control[] { input, ok, cancel });
            dialog.AcceptButton = ok;
            dialog.CancelButton = cancel;
            return dialog.ShowDialog() == DialogResult.OK && input.Text.Trim().Length > 0 ? input.Text.Trim() : null;
        }
    }
}

// Explorer's classic file menu. The shell owns the verbs and their submenus.
sealed class DesktopFileMenu : IDisposable
{
    [ComImport, Guid("000214e6-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellFolder
    {
        void ParseDisplayName();
        void EnumObjects();
        void BindToObject();
        void BindToStorage();
        void CompareIDs();
        void CreateViewObject(IntPtr owner, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IContextMenu menu);
    }

    [DllImport("shell32.dll", PreserveSig = false)]
    static extern void SHBindToObject(IntPtr parent, IntPtr pidl, IntPtr bindContext, ref Guid iid, out IShellFolder folder);

    [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemArray
    {
        void BindToHandler(IntPtr context, ref Guid handler, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IContextMenu menu);
    }

    [ComImport, Guid("000214e4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(IntPtr menu, uint index, uint first, uint last, uint flags);
        void InvokeCommand(ref InvokeInfo info);
        [PreserveSig] int GetCommandString(UIntPtr offset, uint kind, IntPtr reserved,
            [Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder buffer, uint length);
    }

    [ComImport, Guid("000214f4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu2
    {
        void QueryContextMenu();
        void InvokeCommand();
        void GetCommandString();
        [PreserveSig] int HandleMenuMsg(int message, IntPtr wparam, IntPtr lparam);
    }

    [ComImport, Guid("bcfce0a0-ec17-11d0-8d10-00a0c90f2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IContextMenu3
    {
        void QueryContextMenu();
        void InvokeCommand();
        void GetCommandString();
        void HandleMenuMsg();
        [PreserveSig] int HandleMenuMsg2(int message, IntPtr wparam, IntPtr lparam, out IntPtr result);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct InvokeInfo
    {
        internal int Size;
        internal uint Mask;
        internal IntPtr Owner, Verb, Parameters;
        [MarshalAs(UnmanagedType.LPStr)] internal string Directory;
        internal int Show, HotKey;
        internal IntPtr Icon, Title, VerbW, ParametersW;
        [MarshalAs(UnmanagedType.LPWStr)] internal string DirectoryW;
        internal IntPtr TitleW;
        internal Point Location;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHParseDisplayName(string path, IntPtr context, out IntPtr pidl, uint flags, IntPtr attributes);
    [DllImport("shell32.dll", PreserveSig = false)]
    static extern void SHCreateShellItemArrayFromIDLists(int count, IntPtr[] ids, out IShellItemArray items);
    [DllImport("user32.dll")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll")] static extern int GetMenuItemCount(IntPtr menu);
    [DllImport("user32.dll")] static extern uint GetMenuItemID(IntPtr menu, int index);
    [DllImport("user32.dll")] static extern bool DeleteMenu(IntPtr menu, uint index, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool AppendMenu(IntPtr menu, uint flags, UIntPtr id, string label);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool InsertMenu(IntPtr menu, uint position, uint flags, UIntPtr id, string label);
    [DllImport("user32.dll")]
    static extern int TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr owner, IntPtr options);

    const int First = 1, Last = 0x6fff, Restore = 0x7000;
    static bool shellMenuInitialized;
    readonly IntPtr popup = CreatePopupMenu();
    IContextMenu context;
    IContextMenu2 menu2;
    IContextMenu3 menu3;

    internal void Build(string[] paths, bool locked, bool extended, IntPtr backgroundOwner = default(IntPtr), int iconSize = 48)
    {
        // Some installed shell handlers stall when their first query is for a folder.
        // Initialize them once against our executable without displaying that menu.
        if (!shellMenuInitialized && Directory.Exists(paths[0]))
        {
            using (var initial = new DesktopFileMenu())
                initial.Query(new[] { Application.ExecutablePath }, 0);
        }
        const uint canRename = 0x10, extendedVerbs = 0x100;
        bool background = backgroundOwner != IntPtr.Zero;
        uint flags = paths.Length == 1 && !locked && !background ? canRename : 0;
        if (extended) flags |= extendedVerbs;
        Query(paths, flags, backgroundOwner);
        if (locked)
        {
            // Unknown extensions can move or delete files, so only keep known read/open verbs.
            for (int i = GetMenuItemCount(popup) - 1; i >= 0; i--)
                if (!AllowedWhenLocked(Verb(GetMenuItemID(popup, i)))) DeleteMenu(popup, (uint)i, 0x400);
        }
        if (background)
        {
            const uint byPosition = 0x400, submenu = 0x10, disabled = 3;
            uint groupFlags = byPosition | submenu | (locked ? disabled : 0);
            IntPtr view = CreatePopupMenu();
            IntPtr sort = CreatePopupMenu();
            if (!InsertMenu(popup, 0, groupFlags, new UIntPtr(unchecked((ulong)view.ToInt64())), "查看(&V)")) DestroyMenu(view);
            else
            {
                foreach (int size in GroupPanel.IconSizes)
                    AppendMenu(view, size == iconSize ? 8u : 0u, new UIntPtr(SizeBase + (uint)size), size + " 像素");
            }
            if (!InsertMenu(popup, 1, groupFlags, new UIntPtr(unchecked((ulong)sort.ToInt64())), "排序方式(&O)")) DestroyMenu(sort);
            else
            {
                AppendMenu(sort, 0, new UIntPtr(SortName), "名称");
                AppendMenu(sort, 0, new UIntPtr(SortType), "项目类型");
                AppendMenu(sort, 0, new UIntPtr(SortTime), "修改日期");
            }
            InsertMenu(popup, 2, byPosition, new UIntPtr(RefreshGroup), "刷新(&E)");
            InsertMenu(popup, 3, byPosition | 0x800, UIntPtr.Zero, null);
            AppendMenu(popup, 0x800, UIntPtr.Zero, null);
            AppendMenu(popup, 0, new UIntPtr(OpenGroup), "打开分组文件夹");
            AppendMenu(popup, 0x800, UIntPtr.Zero, null);
            AppendMenu(popup, 0, new UIntPtr(DisplaySettings), "显示设置(&D)");
            AppendMenu(popup, 0, new UIntPtr(Personalize), "个性化(&R)");
            return;
        }
        if (GetMenuItemCount(popup) <= 0) throw new InvalidOperationException("系统菜单为空");
        AppendMenu(popup, 0x800, UIntPtr.Zero, null);
        AppendMenu(popup, locked ? 3u : 0u, new UIntPtr(Restore), "移回桌面");
    }

    const uint RefreshGroup = 0x7001, OpenGroup = 0x7002;
    const uint SortName = 0x7003, SortType = 0x7004, SortTime = 0x7005, SizeBase = 0x7100;
    const uint DisplaySettings = 0x7006, Personalize = 0x7007;
    internal int RequestedSize { get; private set; }

    void Query(string[] paths, uint flags, IntPtr backgroundOwner = default(IntPtr))
    {
        if (popup == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
        var ids = new IntPtr[paths.Length];
        IShellItemArray items = null;
        try
        {
            for (int i = 0; i < paths.Length; i++)
                SHParseDisplayName(paths[i], IntPtr.Zero, out ids[i], 0, IntPtr.Zero);
            var iid = typeof(IContextMenu).GUID;
            if (backgroundOwner != IntPtr.Zero)
            {
                // The background belongs to the group's physical folder, including when empty.
                var folderId = typeof(IShellFolder).GUID;
                IShellFolder folder;
                SHBindToObject(IntPtr.Zero, ids[0], IntPtr.Zero, ref folderId, out folder);
                try { folder.CreateViewObject(backgroundOwner, ref iid, out context); }
                finally { Marshal.ReleaseComObject(folder); }
            }
            else
            {
                SHCreateShellItemArrayFromIDLists(ids.Length, ids, out items);
                var handler = new Guid("3981e225-f559-11d3-8e3a-00c04f6837d5"); // BHID_SFUIObject
                items.BindToHandler(IntPtr.Zero, ref handler, ref iid, out context);
            }
        }
        finally
        {
            if (items != null) Marshal.ReleaseComObject(items);
            foreach (IntPtr id in ids) Marshal.FreeCoTaskMem(id);
        }
        menu3 = context as IContextMenu3;
        if (menu3 == null) menu2 = context as IContextMenu2;
        Marshal.ThrowExceptionForHR(context.QueryContextMenu(popup, 0, First, Last, flags));
        shellMenuInitialized = true;
    }

    static bool AllowedWhenLocked(string verb)
    {
        return verb == "open" || verb == "copy" || verb == "properties" || verb == "runas"
            || verb == "opencontaining" || verb == "copypath" || verb == "copyaspath";
    }

    string Verb(uint id)
    {
        if (id < First || id > Last) return "";
        var buffer = new System.Text.StringBuilder(256);
        return context.GetCommandString(new UIntPtr(id - First), 4, IntPtr.Zero, buffer, 256) == 0
            ? buffer.ToString().ToLowerInvariant() : "";
    }

    internal bool Forward(ref Message message)
    {
        switch (message.Msg)
        {
            case 0x0117: // WM_INITMENUPOPUP
            case 0x002B: // WM_DRAWITEM
            case 0x002C: // WM_MEASUREITEM
            case 0x0120: // WM_MENUCHAR
                IntPtr result;
                if (menu3 != null && menu3.HandleMenuMsg2(message.Msg, message.WParam, message.LParam, out result) == 0)
                {
                    message.Result = result;
                    return true;
                }
                if (menu2 != null && message.Msg != 0x0120 &&
                    menu2.HandleMenuMsg(message.Msg, message.WParam, message.LParam) == 0)
                {
                    message.Result = new IntPtr(1);
                    return true;
                }
                break;
        }
        return false;
    }

    internal string Show(Control owner, Point point, string folder, bool locked)
    {
        int id = TrackPopupMenuEx(popup, 0x0102, point.X, point.Y, owner.Handle, IntPtr.Zero);
        if (id == RefreshGroup) return "refresh";
        if (id == OpenGroup) return "folder";
        if (id == DisplaySettings) return "ms-settings:display";
        if (id == Personalize) return "ms-settings:personalization";
        if (!locked && id == SortName) return "sortName";
        if (!locked && id == SortType) return "sortType";
        if (!locked && id == SortTime) return "sortTime";
        if (!locked && id > SizeBase && DesktopGroups.IsIconSize(id - (int)SizeBase))
        {
            RequestedSize = id - (int)SizeBase;
            return "size";
        }
        if (id == Restore) return locked ? "" : "restore";
        if (id < First || id > Last) return "";
        string verb = Verb((uint)id);
        if (locked && !AllowedWhenLocked(verb)) return "";
        if (verb == "rename" || verb == "delete") return verb;
        IntPtr offset = new IntPtr(id - First);
        var info = new InvokeInfo { Size = Marshal.SizeOf(typeof(InvokeInfo)), Owner = owner.Handle,
            Mask = 0x00004000 | 0x20000000, Verb = offset, VerbW = offset,
            Directory = folder, DirectoryW = folder, Show = 1, Location = point };
        if ((Control.ModifierKeys & Keys.Shift) != 0) info.Mask |= 0x10000000;
        if ((Control.ModifierKeys & Keys.Control) != 0) info.Mask |= 0x40000000;
        context.InvokeCommand(ref info);
        return "";
    }

    public void Dispose()
    {
        if (popup != IntPtr.Zero) DestroyMenu(popup);
        if (context != null) Marshal.ReleaseComObject(context);
    }
}

class IconListView : ListView
{
    internal Func<Point, bool> ShowFileMenu;
    internal DesktopFileMenu ActiveFileMenu;
    const int ScrollMessage = 0x1014; // LVM_SCROLL
    internal bool GlassBackground { get; set; }
    int wheelDelta;
    int appliedWheel;
    int insertionIndex = -1;
    Size iconWorkArea, iconSlot, appliedSlot;

    [StructLayout(LayoutKind.Sequential)]
    struct NativeRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr window, int message, IntPtr x, IntPtr y);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    static extern IntPtr SendWorkArea(IntPtr window, int message, IntPtr count, ref NativeRect area);

    public IconListView()
    {
        BorderStyle = BorderStyle.None;
        DoubleBuffered = true;
    }

    internal Size IconCellSize
    {
        get
        {
            long spacing = SendMessage(Handle, 0x1033, IntPtr.Zero, IntPtr.Zero).ToInt64(); // LVM_GETITEMSPACING
            int width = (int)(spacing & 0xffff), height = (int)((spacing >> 16) & 0xffff);
            return width > 0 && height > 0 ? new Size(width, height) : SystemInformation.IconSpacingSize;
        }
    }

    internal void UpdateIconWorkArea()
    {
        if (View != View.LargeIcon || !IsHandleCreated || Width < 1) return;
        Size cell = IconCellSize;
        int columns = Math.Max(1, Width / cell.Width);
        long rows = Math.Max(1L, (Items.Count + (long)columns - 1) / columns);
        // Use the full grid so rows wrap at the chosen column count even when they overflow vertically.
        var size = new Size(columns * cell.Width, (int)Math.Min(int.MaxValue, rows * cell.Height));
        if (size == iconWorkArea) return;
        iconWorkArea = size;
        var area = new NativeRect { Right = size.Width, Bottom = size.Height };
        SendWorkArea(Handle, 0x1041, new IntPtr(1), ref area); // LVM_SETWORKAREAS
    }

    internal void FitFileCaptions()
    {
        if (View != View.LargeIcon || !IsHandleCreated || LargeImageList == null || Items.Count == 0) return;
        // Fit the native item text too: Windows uses it to enlarge the focused item's hit box.
        // Name keeps the full display name for remeasurement and Tag keeps the launch path.
        Size cell = IconCellSize;
        int width = Math.Max(1, cell.Width - 6);
        using (var g = CreateGraphics())
        {
            const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl;
            var limit = new Size(width, int.MaxValue);
            int lineHeight = TextRenderer.MeasureText(g, "Ag", Font, limit, flags).Height;
            int lines = Math.Max(1, Math.Min(2, (cell.Height - LargeImageList.ImageSize.Height - 6) / lineHeight));
            Func<string, bool> fits = value =>
            {
                Size size = TextRenderer.MeasureText(g, value, Font, limit, flags);
                return size.Width <= width && size.Height <= lines * lineHeight;
            };
            foreach (ListViewItem item in Items)
            {
                string name = item.Name;
                if (name.Length == 0) continue;
                string caption = name;
                if (!fits(name))
                {
                    int[] starts = StringInfo.ParseCombiningCharacters(name);
                    int low = 0, high = starts.Length - 1;
                    while (low < high)
                    {
                        int mid = (low + high + 1) / 2;
                        if (fits(name.Substring(0, starts[mid]).TrimEnd() + "…")) low = mid;
                        else high = mid - 1;
                    }
                    caption = name.Substring(0, starts[low]).TrimEnd() + "…";
                }
                if (item.Text != caption) item.Text = caption;
                if (lines == 2)
                {
                    // The native list sizes both its selection and repaint area from the label.
                    // A space keeps an otherwise empty second line in the display caption.
                    int labelHeight = item.GetBounds(ItemBoundsPortion.Label).Height;
                    if (labelHeight > 0 && labelHeight < 2 * lineHeight) item.Text = caption + "\r\n ";
                }
            }
        }
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        FitFileCaptions();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        appliedSlot = Size.Empty;
        ApplyIconSlot();
        iconWorkArea = Size.Empty;
        FitFileCaptions();
        UpdateIconWorkArea();
    }

    internal void SetIconSlot(Size slot)
    {
        iconSlot = slot;
        if (IsHandleCreated) ApplyIconSlot();
    }

    void ApplyIconSlot()
    {
        if (iconSlot.Width < 1 || iconSlot == appliedSlot) return;
        long packed = ((long)iconSlot.Height << 16) | (uint)(iconSlot.Width & 0xFFFF);
        SendMessage(Handle, 0x1035, IntPtr.Zero, new IntPtr(packed)); // LVM_SETICONSPACING
        appliedSlot = iconSlot;
        iconWorkArea = Size.Empty;
    }

    internal int InsertionIndex
    {
        get { return insertionIndex; }
        set
        {
            if (insertionIndex == value) return;
            insertionIndex = value;
            if (IsHandleCreated) Invalidate();
        }
    }

    internal int IconInsertIndex(Point client)
    {
        if (Items.Count == 0) return 0;
        Size cell = IconCellSize;
        if (cell.Width < 1 || cell.Height < 1) return Items.Count;
        int columns = Math.Max(1, Math.Max(1, ClientSize.Width) / cell.Width);
        int origin = GetItemRect(0).Top;
        int col = client.X <= 0 ? 0 : client.X / cell.Width;
        if (col >= columns) col = columns - 1;
        int row = client.Y <= origin ? 0 : (client.Y - origin) / cell.Height;
        if (row < 0) row = 0;
        int index = row * columns + col;
        if (client.X - col * cell.Width > cell.Width / 2) index++;
        if (index < 0) return 0;
        return index > Items.Count ? Items.Count : index;
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateIconWorkArea();
    }

    internal void SelectFromPointer(ListViewItem item)
    {
        // Hover only changes a single selection. Leave all other tiles out of the update region.
        if (SelectedItems.Count == 1) SelectedItems[0].Selected = false;
        item.Selected = true;
        item.Focused = true;
        // Set the native Shift-selection anchor without giving the window keyboard focus.
        const int setSelectionMark = 0x1043;
        SendMessage(Handle, setSelectionMark, IntPtr.Zero, new IntPtr(item.Index));
    }

    protected override void OnDrawItem(DrawListViewItemEventArgs e)
    {
        if (View == View.LargeIcon) DrawGlassItem(e.Graphics, e.Item, true);
        else base.OnDrawItem(e);
    }

    protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
    {
        if (View == View.Details && e.ColumnIndex == 0) DrawGlassItem(e.Graphics, e.Item, false);
        else base.OnDrawSubItem(e);
    }

    void DrawGlassItem(Graphics target, ListViewItem item, bool tile)
    {
        Rectangle row = item.Bounds;
        Rectangle text = item.GetBounds(ItemBoundsPortion.Label);
        Rectangle image = item.GetBounds(ItemBoundsPortion.Icon);
        text.Offset(-row.X, -row.Y);
        image.Offset(-row.X, -row.Y);
        GlassMaterial.PaintLayer(target, row, g =>
        {
            if (!GlassBackground) g.Clear(BackColor);
            bool selected = item.Selected && (Focused || !HideSelection);
            bool contrastSelection = selected && SystemInformation.HighContrast;
            if (selected)
            {
                // A wide caption can extend past the icon slot by one pixel.
                var bounds = tile ? new RectangleF(image.X + 2, 1, image.Width - 4, row.Height - 2)
                    : new RectangleF(1, 2, row.Width - 2, row.Height - 4);
                using (var selection = GlassMaterial.Rounded(bounds, 8))
                using (var fill = new SolidBrush(contrastSelection ? SystemColors.Highlight :
                    tile ? Color.FromArgb(60, 204, 228, 251) : Color.FromArgb(36, 173, 217, 209)))
                using (var edge = new Pen(contrastSelection ? SystemColors.HighlightText :
                    tile ? Color.FromArgb(115, 213, 236, 255) : Color.FromArgb(67, 188, 224, 214)))
                {
                    g.FillPath(fill, selection);
                    g.DrawPath(edge, selection);
                }
            }
            if (tile && LargeImageList != null && item.ImageIndex >= 0 && item.ImageIndex < LargeImageList.Images.Count)
            {
                using (var icon = LargeImageList.Images[item.ImageIndex])
                    g.DrawImageUnscaled(icon, image.X + (image.Width - icon.Width) / 2, image.Y + (image.Height - icon.Height) / 2);
            }
            if (!tile && CheckBoxes)
            {
                int side = Math.Min(22, Math.Max(14, Font.Height * 2 / 3));
                text.X = Math.Max(side + 7, text.X);
                text.Width = Math.Max(1, row.Width - text.X - 3);
                var box = new RectangleF(Math.Max(1, (text.X - side) / 2f), (row.Height - side) / 2f, side, side);
                using (var fill = new SolidBrush(item.Checked ? Color.FromArgb(238, 175, 220, 207) : Color.FromArgb(17, 230, 242, 248)))
                using (var edge = new Pen(item.Checked ? Color.FromArgb(208, 240, 225) : Color.FromArgb(190, 199, 220, 226), 1.4f))
                {
                    g.FillEllipse(fill, box);
                    g.DrawEllipse(edge, box);
                }
                text.X += 5;
                text.Width = Math.Max(1, row.Width - text.X - 3);
                if (item.Checked)
                {
                    using (var tick = new Pen(Color.FromArgb(36, 67, 74), 2f) { LineJoin = LineJoin.Round })
                        g.DrawLines(tick, new[] { new PointF(box.X + side * .21f, box.Y + side * .50f),
                            new PointF(box.X + side * .43f, box.Y + side * .70f),
                            new PointF(box.X + side * .80f, box.Y + side * .28f) });
                }
            }
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (var format = new StringFormat(StringFormat.GenericTypographic))
            using (var ink = new SolidBrush(contrastSelection ? SystemColors.HighlightText : item.ForeColor))
            using (var shadow = new SolidBrush(Color.FromArgb(86, 13, 22, 35)))
            {
                format.Trimming = StringTrimming.EllipsisCharacter;
                format.Alignment = tile ? StringAlignment.Center : StringAlignment.Near;
                format.LineAlignment = tile ? StringAlignment.Near : StringAlignment.Center;
                format.FormatFlags = tile ? StringFormatFlags.LineLimit : StringFormatFlags.NoWrap;
                var beneath = text;
                beneath.Offset(0, 1);
                g.DrawString(item.Text, item.Font, shadow, beneath, format);
                g.DrawString(item.Text, item.Font, ink, text, format);
            }
            if (!tile || insertionIndex < 0) return;
            bool leading = insertionIndex == item.Index;
            bool trailing = insertionIndex == Items.Count && item.Index == Items.Count - 1 && !leading;
            if (!leading && !trailing) return;
            float x = leading ? 1f : Math.Max(1f, row.Width - 4f);
            using (var mark = new SolidBrush(Color.FromArgb(232, 214, 236, 228)))
                g.FillRectangle(mark, x, 3f, 3f, Math.Max(4f, row.Height - 6f));
        });
    }

    internal static bool CheckOverflow()
    {
        using (var form = new Form { ClientSize = new Size(200, 120) })
        using (var icons = new IconListView { Dock = DockStyle.Fill, View = View.LargeIcon })
        {
            form.Controls.Add(icons);
            for (int i = 0; i < 60; i++) icons.Items.Add("Item " + i);
            form.Show();
            icons.Refresh();
            int oldTop = icons.GetItemRect(0).Top;
            bool fullClient = icons.ClientSize == icons.Size;
            icons.ClientSizeChanged += (s, e) => { if (icons.ClientSize != icons.Size) fullClient = false; };
            icons.OnMouseWheel(new HandledMouseEventArgs(MouseButtons.None, 0, 0, 0, -120));
            if (!fullClient || icons.ClientSize != icons.Size) return false;
            if (SystemInformation.MouseWheelScrollLines != 0 && icons.GetItemRect(0).Top >= oldTop) return false;
        }
        // A fast flick is one large delta. It may only travel as far as the hidden icons.
        using (var form = new Form { ClientSize = new Size(200, 120) })
        using (var icons = new IconListView { Dock = DockStyle.Fill, View = View.LargeIcon })
        {
            form.Controls.Add(icons);
            for (int i = 0; i < 60; i++) icons.Items.Add("Item " + i);
            form.Show();
            icons.Refresh();
            int oldTop = icons.GetItemRect(0).Top;
            const int notches = 500;
            icons.OnMouseWheel(new HandledMouseEventArgs(MouseButtons.None, 0, 0, 0, -120 * notches));
            if (SystemInformation.MouseWheelScrollLines == 0)
            {
                if (icons.GetItemRect(0).Top != oldTop) return false;
            }
            else
            {
                int lines = SystemInformation.MouseWheelScrollLines;
                int requested = lines < 0 ? icons.ClientSize.Height * notches : lines * icons.Font.Height * notches;
                if (icons.appliedWheel <= 0 || icons.appliedWheel >= requested) return false;
                if (icons.GetItemRect(0).Top >= oldTop) return false;
            }
        }
        // Icons that already fit the window stay put, including during a fast flick.
        using (var form = new Form { ClientSize = new Size(320, 420) })
        using (var icons = new IconListView { Dock = DockStyle.Fill, View = View.LargeIcon })
        {
            form.Controls.Add(icons);
            for (int i = 0; i < 4; i++) icons.Items.Add("Item " + i);
            form.Show();
            icons.Refresh();
            Rectangle first = icons.GetItemRect(0);
            if (first.Height < 1 || first.Bottom > icons.ClientSize.Height) return false;
            int top = first.Top;
            icons.OnMouseWheel(new HandledMouseEventArgs(MouseButtons.None, 0, 0, 0, -120 * 40));
            icons.OnMouseWheel(new HandledMouseEventArgs(MouseButtons.None, 0, 0, 0, 120 * 40));
            return icons.GetItemRect(0).Top == top && icons.appliedWheel == 0;
        }
    }

    protected override void WndProc(ref Message message)
    {
        if (ActiveFileMenu != null && ActiveFileMenu.Forward(ref message)) return;
        if (message.Msg == 0x007B && ShowFileMenu != null) // WM_CONTEXTMENU
        {
            if (ActiveFileMenu != null) return;
            int packed = unchecked((int)message.LParam.ToInt64());
            Point point;
            if (packed == -1)
            {
                if (SelectedItems.Count == 0) { ShowFileMenu(PointToScreen(new Point(12, 12))); return; }
                var item = SelectedItems[0];
                item.EnsureVisible();
                point = PointToScreen(new Point(item.Bounds.Left, item.Bounds.Bottom));
            }
            else
            {
                point = new Point((short)packed, (short)(packed >> 16));
                Point client = PointToClient(point);
                var item = GetItemAt(client.X, client.Y);
                if (item == null) { SelectedItems.Clear(); ShowFileMenu(point); return; }
                if (!item.Selected) { SelectedItems.Clear(); item.Selected = true; }
            }
            if (ShowFileMenu(point)) return;
        }
        // Keep the native scroll range, but give the entire borderless HWND to the items.
        // This leaves no non-client strip for Windows to draw during a scroll or resize.
        const int calculateNonClient = 0x0083, hitTest = 0x0084, paintNonClient = 0x0085;
        if (message.Msg == calculateNonClient || message.Msg == paintNonClient)
        {
            message.Result = IntPtr.Zero;
            return;
        }
        if (message.Msg == hitTest)
        {
            // The last column and bottom row also receive normal item input.
            message.Result = new IntPtr(1); // HTCLIENT
            return;
        }
        base.WndProc(ref message);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        // Accumulate high-resolution wheel input and move the native list by the user's wheel setting.
        // A fast flick arrives as one large delta. Scrolling by that full distance and then clamping
        // makes a window full of icons jump and snap back, so only move as far as hidden icons allow.
        if (e is HandledMouseEventArgs) ((HandledMouseEventArgs)e).Handled = true;
        base.OnMouseWheel(e);
        int lines = SystemInformation.MouseWheelScrollLines;
        wheelDelta += e.Delta;
        int steps = wheelDelta / 120;
        wheelDelta %= 120;
        if (steps == 0 || lines == 0) return;
        int pixels = lines < 0 ? ClientSize.Height : lines * Font.Height;
        int dy = FittedWheelDelta(-steps * pixels);
        appliedWheel = dy;
        if (dy != 0) SendMessage(Handle, ScrollMessage, IntPtr.Zero, new IntPtr(dy));
    }

    int FittedWheelDelta(int dy)
    {
        if (dy == 0 || Items.Count == 0) return 0;
        if (View != View.LargeIcon) return dy;
        int above = 0, below = 0;
        bool any = false;
        foreach (ListViewItem item in Items)
        {
            Rectangle bounds = item.Bounds;
            if (bounds.Height < 1 || bounds.Width < 1) continue;
            any = true;
            if (bounds.Top < above) above = bounds.Top;
            int past = bounds.Bottom - ClientSize.Height;
            if (past > below) below = past;
        }
        if (!any) return 0;
        if (dy > 0) return Math.Min(dy, Math.Max(0, below));
        return Math.Max(dy, Math.Min(0, above));
    }
}

sealed class GroupPanel : DesktopPanel
{
    readonly DesktopGroups app;
    readonly IconListView list;
    readonly Label empty;
    ImageList icons = new ImageList { ImageSize = new Size(48, 48), ColorDepth = ColorDepth.Depth32Bit };
    int iconSize = 48;
    bool saveInitialLockedIconSize;

    public string Folder { get; private set; }
    public string ItemsPath { get; private set; }

    public GroupPanel(DesktopGroups app, string folder)
        : base(app, Path.Combine(folder, "panel.xml"), "小小桌面", "分组", new Rectangle(15, 20, 296, 226), 115)
    {
        this.app = app;
        Folder = folder;
        ItemsPath = Directory.CreateDirectory(Path.Combine(folder, "items")).FullName;
        PanelMenu.Items.Add("重命名", null, (s, e) => { string name = DesktopGroups.Prompt("重命名分组", Title); if (name != null) Rename(name); });
        var import = PanelMenu.Items.Add("添加桌面文件…", null, (s, e) => app.ImportFiles(this));
        var restore = PanelMenu.Items.Add("全部移回桌面", null, (s, e) => app.Restore(Directory.GetFileSystemEntries(ItemsPath)));
        PanelMenu.Items.Add("新建分组", null, (s, e) => app.AddGroup());
        PanelMenu.Items.Add("待办事项", null, (s, e) => app.OpenTodos());
        var remove = PanelMenu.Items.Add("删除空分组", null, (s, e) => app.Remove(this));
        PanelMenu.Opening += (s, e) => { import.Enabled = restore.Enabled = remove.Enabled = !Locked; };

        list = new IconListView { Name = "GroupIcons", AccessibleName = "分组图标",
            Dock = DockStyle.Fill, View = View.LargeIcon, LargeImageList = icons, Activation = ItemActivation.Standard,
            BorderStyle = BorderStyle.None, BackColor = SurfaceColor, ForeColor = TextColor, HideSelection = false };
        empty = new GlassLabel { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Color.FromArgb(219, 221, 229), BackColor = SurfaceColor };
        ContentArea.Controls.Add(list);
        ContentArea.Controls.Add(empty);
        var itemMenu = new ContextMenuStrip { Font = PanelTypography.Body };
        itemMenu.Items.Add("打开", null, (s, e) => OpenSelected());
        itemMenu.Items.Add("移回桌面", null, (s, e) => app.Restore(SelectedPaths()));
        var delete = new ToolStripMenuItem("删除") { Name = "DeleteItem" };
        delete.Click += (s, e) => DeleteSelected();
        itemMenu.Items.Add(delete);
        LockChanged += (s, e) =>
        {
            delete.Enabled = !Locked;
            UpdateEmptyText();
        };
        itemMenu.Opening += (s, e) =>
        {
            e.Cancel = list.SelectedItems.Count == 0;
            bool editable = !Locked;
            itemMenu.Items[1].Enabled = editable;
            delete.Enabled = editable;
        };
        list.ContextMenuStrip = itemMenu;
        list.ShowFileMenu = ShowFileMenu;
        empty.MouseUp += (s, e) =>
        {
            if (e.Button == MouseButtons.Right) ShowFileMenu(empty.PointToScreen(e.Location));
        };
        Shown += (s, e) => WatchShellChanges();
        list.KeyDown += (s, e) =>
        {
            if (e.KeyCode != Keys.Delete) return;
            e.Handled = true;
            e.SuppressKeyPress = true;
            DeleteSelected();
        };
        app.EnableFileHover(list);
        list.ItemActivate += (s, e) => OpenSelected();
        list.ItemDrag += (s, e) =>
        {
            if (Locked) return;
            var paths = SelectedPaths();
            if (paths.Length > 0)
                list.DoDragDrop(new DataObject(DataFormats.FileDrop, paths), DragDropEffects.Move);
        };
        list.QueryContinueDrag += (s, e) =>
        {
            if (e.Action != DragAction.Continue) list.InsertionIndex = -1;
        };
        EnableFileDrop(this);
        Disposed += (s, e) => { icons.Dispose(); itemMenu.Dispose(); };
        ApplyIconMetrics(app.IconSize);
        RestoreLayout(list);
        if (saveInitialLockedIconSize) Save();
        AddIconSizeMenu();
        Hints.SetToolTip(list, "拖动图标可调整顺序");
        delete.Enabled = !Locked;
        UpdateEmptyText();
        RefreshItems();
    }

    void WatchShellChanges()
    {
        // Cut completes later, when Explorer pastes the selection in another folder.
        var timer = new System.Windows.Forms.Timer { Interval = 250 };
        var watcher = new FileSystemWatcher(ItemsPath) {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName, SynchronizingObject = this
        };
        FileSystemEventHandler changed = (s, e) =>
        {
            if (IsDisposed || Disposing) return;
            timer.Stop();
            timer.Start();
        };
        watcher.Created += changed;
        watcher.Deleted += changed;
        watcher.Renamed += (s, e) => changed(s, e);
        timer.Tick += (s, e) =>
        {
            if (list.ActiveFileMenu != null || list.Capture) return;
            timer.Stop();
            var current = new HashSet<string>(list.Items.Cast<ListViewItem>().Select(ItemPath), StringComparer.Ordinal);
            string[] entries = ReadEntries();
            if (entries != null && !current.SetEquals(entries)) RefreshItems(entries);
        };
        Disposed += (s, e) => { watcher.Dispose(); timer.Dispose(); };
        try { watcher.EnableRaisingEvents = true; }
        catch (IOException ex) { Program.LogFailure(ex); }
        catch (UnauthorizedAccessException ex) { Program.LogFailure(ex); }
    }

    bool ShowFileMenu(Point point)
    {
        string[] paths = SelectedPaths();
        if (list.ActiveFileMenu != null) return true;
        bool background = paths.Length == 0;
        using (var menu = new DesktopFileMenu())
        {
            try
            {
                menu.Build(background ? new[] { ItemsPath } : paths, Locked,
                    (ModifierKeys & Keys.Shift) != 0, background ? list.Handle : IntPtr.Zero, iconSize);
            }
            catch (Exception ex)
            {
                Program.LogFailure(ex);
                if (background) PanelMenu.Show(this, PointToClient(point));
                return background;
            }
            list.ActiveFileMenu = menu;
            try
            {
                string action = menu.Show(list, point, ItemsPath, Locked);
                if (action == "refresh") RefreshItems();
                if (action == "size" && !Locked) app.SetIconSize(menu.RequestedSize);
                if (!Locked && action.StartsWith("sort", StringComparison.Ordinal)) SortIcons(action);
                if (action == "folder" || action.StartsWith("ms-settings:", StringComparison.Ordinal))
                {
                    string target = action == "folder" ? ItemsPath : action;
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true });
                }
                if (action == "restore" && !Locked) app.Restore(paths);
                if (action == "delete") DeleteSelected();
                if (action == "rename" && !Locked && paths.Length == 1) RenameItem(paths[0]);
            }
            catch (Exception ex)
            {
                if (ex.HResult != unchecked((int)0x800704C7)) MessageBox.Show(this, ex.Message, "无法执行此操作");
            }
            finally { list.ActiveFileMenu = null; }
        }
        return true;
    }

    void SortIcons(string action)
    {
        var files = list.Items.Cast<ListViewItem>().Select(ItemPath);
        var byName = StringComparer.CurrentCultureIgnoreCase;
        var ordered = action == "sortTime" ? files.OrderByDescending(File.GetLastWriteTimeUtc).ThenBy(Path.GetFileName, byName)
            : action == "sortType" ? files.OrderBy(p => Directory.Exists(p) ? "" : Path.GetExtension(p), byName).ThenBy(Path.GetFileName, byName)
            : files.OrderBy(Path.GetFileName, byName);
        SaveOrder(ordered);
        RefreshItems();
    }

    void RenameItem(string path)
    {
        string original = Path.GetFileName(path);
        bool shortcut = original.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && !Directory.Exists(path);
        string caption = shortcut ? Path.GetFileNameWithoutExtension(original) : original;
        string name = DesktopGroups.Prompt("重命名", caption, shortcut ? 251 : 255);
        if (name == null || name == caption) return;
        if (name == "." || name == ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name.EndsWith(".") || name.EndsWith(" ")) throw new ArgumentException("请输入有效的文件名。");
        if (shortcut && !name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) name += ".lnk";
        string target = Path.Combine(ItemsPath, name);
        if (Directory.Exists(path)) Directory.Move(path, target);
        else File.Move(path, target);
        foreach (ListViewItem item in list.Items)
            if (ItemPath(item) == path) item.Tag = target;
        SaveOrder();
        RefreshItems();
    }

    void DeleteSelected()
    {
        if (Locked) return;
        string[] paths = SelectedPaths();
        if (paths.Length == 0) return;
        string prompt = paths.Length == 1
            ? "要把「" + Path.GetFileName(paths[0]) + "」移到回收站吗？"
            : "要把选中的 " + paths.Length + " 个项目移到回收站吗？";
        if (MessageBox.Show(this, prompt, "删除", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK)
            return;
        DeleteItems(paths, true);
    }

    internal bool DeleteItems(IEnumerable<string> paths, bool recycle)
    {
        if (Locked || paths == null) return false;
        string root;
        try { root = Path.GetFullPath(ItemsPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar; }
        catch (ArgumentException) { return false; }
        catch (NotSupportedException) { return false; }
        catch (PathTooLongException) { return false; }
        bool removed = false;
        foreach (string path in paths)
        {
            string full;
            try { full = Path.GetFullPath(path); }
            catch (ArgumentException) { continue; }
            catch (NotSupportedException) { continue; }
            catch (PathTooLongException) { continue; }
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                if (Directory.Exists(full))
                {
                    if (recycle)
                        Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(full,
                            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                    else Directory.Delete(full, true);
                }
                else if (File.Exists(full))
                {
                    if (recycle)
                        Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(full,
                            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                            Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                    else File.Delete(full);
                }
                else continue;
                removed = true;
            }
            catch (OperationCanceledException) { }
            catch (IOException ex) { MessageBox.Show(this, ex.Message, "无法删除项目"); }
            catch (UnauthorizedAccessException ex) { MessageBox.Show(this, ex.Message, "无法删除项目"); }
        }
        if (!removed) return false;
        RefreshItems();
        SaveOrder();
        return true;
    }

    void UpdateEmptyText() { empty.Text = Locked ? "分组已锁定" : "把桌面图标拖到这里"; }

    protected override void ApplyFontColor()
    {
        base.ApplyFontColor();
        list.ForeColor = PickTextColor(TextColor);
        empty.ForeColor = PickTextColor(Color.FromArgb(219, 221, 229));
    }

    void EnableFileDrop(Control target)
    {
        target.AllowDrop = true;
        target.DragEnter += (s, e) =>
        {
            bool accept = AcceptsFiles(e.Data, e.AllowedEffect);
            e.Effect = accept ? DragDropEffects.Move : DragDropEffects.None;
            if (target == list && !accept) list.InsertionIndex = -1;
        };
        target.DragOver += (s, e) =>
        {
            if (target != list) return;
            bool accept = AcceptsFiles(e.Data, e.AllowedEffect);
            e.Effect = accept ? DragDropEffects.Move : DragDropEffects.None;
            list.InsertionIndex = accept ? list.IconInsertIndex(list.PointToClient(new Point(e.X, e.Y))) : -1;
        };
        target.DragLeave += (s, e) => { if (target == list) list.InsertionIndex = -1; };
        target.DragDrop += (s, e) =>
        {
            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (!AcceptsFiles(e.Data, e.AllowedEffect) || paths == null) return;
            if (target == list)
            {
                int index = list.IconInsertIndex(list.PointToClient(new Point(e.X, e.Y)));
                list.InsertionIndex = -1;
                DropOnIcons(paths, index);
            }
            else app.Transfer(paths, ItemsPath);
        };
        foreach (Control child in target.Controls) EnableFileDrop(child);
    }

    bool AcceptsFiles(IDataObject data, DragDropEffects allowed)
    {
        return !Locked && data != null && data.GetDataPresent(DataFormats.FileDrop) && (allowed & DragDropEffects.Move) != 0;
    }

    void DropOnIcons(string[] paths, int index)
    {
        if (PathsAreLocal(paths))
        {
            ReorderIcons(paths, index);
            return;
        }
        var before = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (string entry in Directory.GetFileSystemEntries(ItemsPath)) before.Add(entry);
        }
        catch (IOException) { app.Transfer(paths, ItemsPath); return; }
        catch (UnauthorizedAccessException) { app.Transfer(paths, ItemsPath); return; }
        app.Transfer(paths, ItemsPath);
        var added = new List<string>();
        foreach (ListViewItem item in list.Items)
        {
            string path = (string)item.Tag;
            if (!before.Contains(path)) added.Add(path);
        }
        if (added.Count > 0) ReorderIcons(added.ToArray(), index);
    }

    bool PathsAreLocal(string[] paths)
    {
        foreach (string path in paths)
        {
            try
            {
                if (!String.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), ItemsPath, StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            catch (ArgumentException) { return false; }
            catch (NotSupportedException) { return false; }
            catch (PathTooLongException) { return false; }
        }
        return paths.Length > 0;
    }

    internal void ReorderIcons(string[] paths, int index)
    {
        if (Locked || paths == null || paths.Length == 0 || list.Items.Count == 0) return;
        var moving = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in paths)
        {
            try { moving.Add(Path.GetFullPath(path)); }
            catch (ArgumentException) { }
            catch (NotSupportedException) { }
            catch (PathTooLongException) { }
        }
        var items = list.Items.Cast<ListViewItem>().ToList();
        var block = new List<ListViewItem>();
        foreach (ListViewItem item in items)
            if (moving.Contains(ItemPath(item))) block.Add(item);
        if (block.Count == 0) return;
        if (index < 0) index = 0;
        if (index > items.Count) index = items.Count;
        int removedBefore = 0;
        for (int i = 0; i < index; i++)
            if (moving.Contains(ItemPath(items[i]))) removedBefore++;
        var rest = new List<ListViewItem>();
        foreach (ListViewItem item in items)
            if (!moving.Contains(ItemPath(item))) rest.Add(item);
        int at = index - removedBefore;
        if (at < 0) at = 0;
        if (at > rest.Count) at = rest.Count;
        rest.InsertRange(at, block);
        bool same = rest.Count == items.Count;
        for (int i = 0; same && i < items.Count; i++)
            if (!String.Equals(ItemPath(rest[i]), ItemPath(items[i]), StringComparison.OrdinalIgnoreCase)) same = false;
        if (same) return;
        list.BeginUpdate();
        try
        {
            list.Items.Clear();
            foreach (ListViewItem item in rest) list.Items.Add(item);
            foreach (ListViewItem item in block) item.Selected = true;
            block[0].Focused = true;
        }
        finally { list.EndUpdate(); }
        list.FitFileCaptions();
        list.UpdateIconWorkArea();
        SaveOrder();
    }

    static string ItemPath(ListViewItem item)
    {
        return Path.GetFullPath((string)item.Tag);
    }

    List<string> LoadOrder()
    {
        var names = new List<string>();
        try
        {
            foreach (XElement item in XElement.Load(Path.Combine(Folder, "order.xml")).Elements("item"))
            {
                string name = (string)item.Attribute("name");
                if (!String.IsNullOrEmpty(name)) names.Add(name);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (System.Xml.XmlException) { }
        return names;
    }

    void SaveOrder()
    {
        SaveOrder(list.Items.Cast<ListViewItem>().Select(ItemPath));
    }

    void SaveOrder(IEnumerable<string> paths)
    {
        var document = new XElement("order");
        foreach (string path in paths)
            document.Add(new XElement("item", new XAttribute("name", Path.GetFileName(path))));
        try { DesktopPanel.WriteXml(Path.Combine(Folder, "order.xml"), document); }
        catch (IOException ex) { MessageBox.Show(this, ex.Message, "无法保存图标顺序"); }
        catch (UnauthorizedAccessException ex) { MessageBox.Show(this, ex.Message, "无法保存图标顺序"); }
    }

    void OpenSelected()
    {
        foreach (string path in SelectedPaths())
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "无法打开项目"); }
        }
    }

    string[] SelectedPaths() { return list.SelectedItems.Cast<ListViewItem>().Select(item => (string)item.Tag).ToArray(); }

    string[] ReadEntries()
    {
        try { return Directory.GetFileSystemEntries(ItemsPath); }
        catch (IOException ex) { Program.LogFailure(ex); return null; }
        catch (UnauthorizedAccessException ex) { Program.LogFailure(ex); return null; }
    }

    public void RefreshItems()
    {
        string[] entries = ReadEntries();
        if (entries != null) RefreshItems(entries);
    }

    void RefreshItems(string[] entries)
    {
        list.BeginUpdate();
        try
        {
            list.Items.Clear();
            icons.Images.Clear();
            // Create the native list up front so Add copies the pixels before each bitmap is disposed.
            if (icons.Handle == IntPtr.Zero) throw new InvalidOperationException("无法创建图标列表。");
            var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var order = LoadOrder();
            for (int i = 0; i < order.Count; i++)
                if (!rank.ContainsKey(order[i])) rank[order[i]] = i;
            foreach (string path in entries.OrderBy(entry =>
            {
                int placed;
                return rank.TryGetValue(Path.GetFileName(entry), out placed) ? placed : int.MaxValue;
            }).ThenBy(entry => Path.GetFileName(entry), StringComparer.CurrentCultureIgnoreCase))
            {
                using (Bitmap bitmap = ReadIcon(path, iconSize)) icons.Images.Add(bitmap);
                string name = Path.GetFileName(path);
                if (String.Equals(Path.GetExtension(name), ".lnk", StringComparison.OrdinalIgnoreCase) && !Directory.Exists(path))
                    name = Path.GetFileNameWithoutExtension(name);
                list.Items.Add(new ListViewItem(name, icons.Images.Count - 1) { Name = name, Tag = path });
            }
            list.Visible = list.Items.Count > 0;
            empty.Visible = list.Items.Count == 0;
        }
        finally { list.EndUpdate(); }
        list.FitFileCaptions();
        list.UpdateIconWorkArea();
    }

    protected override void ReadPanelSettings(XElement settings)
    {
        int savedSize;
        bool hasLockedSize = Int32.TryParse((string)settings.Attribute("lockedIconSize"), out savedSize)
            && DesktopGroups.IsIconSize(savedSize);
        saveInitialLockedIconSize = Locked && !hasLockedSize;
        ApplyIconMetrics(Locked && hasLockedSize ? savedSize : app.IconSize);
        // Keep the saved pixel width when the icon slot changes, instead of stretching the window.
        FitStoredWidthToCell(IconSlotWidth(iconSize));
    }

    protected override void WritePanelSettings(XElement settings)
    {
        if (Locked) settings.SetAttributeValue("lockedIconSize", iconSize);
    }

    internal static int IconSlotWidth(int size)
    {
        // The column is wider than the glyph, so icons and their captions do not sit against each other.
        return size + Math.Max(52, size / 2);
    }

    internal static readonly int[] IconSizes = { 32, 48, 64, 72, 96 };

    void AddIconSizeMenu()
    {
        var sizes = new ToolStripMenuItem("图标大小") { Name = "IconSize" };
        int[] presets = IconSizes;
        string[] labels = { "小 32", "中 48", "大 64", "72", "超大 96" };
        for (int i = 0; i < presets.Length; i++)
        {
            int size = presets[i];
            var choice = new ToolStripMenuItem(labels[i]) { Tag = size,
                ForeColor = SystemColors.MenuText, BackColor = SystemColors.Menu };
            choice.Click += (s, e) => { if (!Locked) app.SetIconSize(size); };
            sizes.DropDownItems.Add(choice);
        }
        sizes.DropDown.BackColor = SystemColors.Menu;
        sizes.DropDown.ForeColor = SystemColors.MenuText;
        sizes.DropDownOpening += (s, e) =>
        {
            Rectangle screen = Screen.FromPoint(Cursor.Position).WorkingArea;
            Point origin = sizes.Owner == null ? Cursor.Position
                : sizes.Owner.PointToScreen(new Point(sizes.Bounds.Right, sizes.Bounds.Top));
            sizes.DropDownDirection = origin.X + 180 > screen.Right
                ? ToolStripDropDownDirection.Left : ToolStripDropDownDirection.Right;
            foreach (ToolStripMenuItem choice in sizes.DropDownItems)
                choice.Checked = (int)choice.Tag == app.IconSize;
        };
        sizes.Enabled = !Locked;
        LockChanged += (s, e) =>
        {
            sizes.Enabled = !Locked;
            if (Locked) sizes.HideDropDown();
            else UseIconSize(app.IconSize);
        };
        sizes.MouseHover += (s, e) => { if (sizes.Enabled && !sizes.DropDown.Visible) sizes.ShowDropDown(); };
        PanelMenu.Items.Insert(1, sizes);
    }

    internal bool UseIconSize(int size)
    {
        if (Locked || !DesktopGroups.IsIconSize(size) || size == iconSize) return false;
        ApplyIconMetrics(size);
        RefreshItems();
        ApplyIconColumnWidth();
        KeepOnScreen();
        return true;
    }

    void ApplyIconMetrics(int size)
    {
        iconSize = size;
        var pixels = new Size(size, size);
        if (icons.ImageSize != pixels)
        {
            list.LargeImageList = null;
            var next = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = pixels };
            ImageList previous = icons;
            icons = next;
            list.LargeImageList = icons;
            previous.Dispose();
        }
        int line = Math.Max(1, TextRenderer.MeasureText("Ag", Font).Height);
        list.SetIconSlot(new Size(IconSlotWidth(size), size + line * 2 + 28));
    }

    static Bitmap ReadIcon(string path, int size)
    {
        try
        {
            using (Icon icon = ShellIcon(path, size)) return FrameIcon(icon, size);
        }
        catch (ArgumentException ex) { Program.LogFailure(ex); }
        catch (ExternalException ex) { Program.LogFailure(ex); }
        catch (IOException ex) { Program.LogFailure(ex); }
        using (Icon fallback = (Icon)SystemIcons.Application.Clone()) return FrameIcon(fallback, size);
    }

    static Bitmap FrameIcon(Icon icon, int size)
    {
        using (Bitmap raw = icon.ToBitmap())
            return FitGlyph(raw, size);
    }

    // Shell lists often hand back a small glyph centered in a large transparent canvas.
    // Crop to the painted pixels and scale those, so every icon fills the same square.
    internal static Bitmap FitGlyph(Bitmap raw, int size)
    {
        Rectangle content = ContentBounds(raw);
        bool sparse = content.Width >= 4 && content.Height >= 4
            && (content.Width * 100 < raw.Width * 88 || content.Height * 100 < raw.Height * 88);
        Rectangle source = sparse ? content : new Rectangle(0, 0, raw.Width, raw.Height);
        var frame = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var canvas = Graphics.FromImage(frame))
        {
            canvas.Clear(Color.Transparent);
            int drawWidth = size;
            int drawHeight = size;
            if (source.Width > 0 && source.Height > 0)
            {
                double scale = Math.Min((double)size / source.Width, (double)size / source.Height);
                drawWidth = Math.Max(1, (int)Math.Round(source.Width * scale));
                drawHeight = Math.Max(1, (int)Math.Round(source.Height * scale));
            }
            bool scaling = drawWidth != source.Width || drawHeight != source.Height;
            canvas.InterpolationMode = scaling ? InterpolationMode.HighQualityBicubic : InterpolationMode.NearestNeighbor;
            canvas.PixelOffsetMode = PixelOffsetMode.HighQuality;
            canvas.DrawImage(raw, new Rectangle((size - drawWidth) / 2, (size - drawHeight) / 2, drawWidth, drawHeight),
                source, GraphicsUnit.Pixel);
        }
        return frame;
    }

    internal static Rectangle ContentBounds(Bitmap raw)
    {
        int width = raw.Width, height = raw.Height;
        if (width < 1 || height < 1) return Rectangle.Empty;
        BitmapData data = raw.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int stride = data.Stride;
            int topOffset = 0;
            if (stride < 0)
            {
                topOffset = stride * (height - 1);
                stride = -stride;
            }
            byte[] bytes = new byte[stride * height];
            Marshal.Copy(IntPtr.Add(data.Scan0, topOffset), bytes, 0, bytes.Length);
            int left = width, top = height, right = -1, bottom = -1;
            for (int y = 0; y < height; y++)
            {
                int row = y * stride;
                for (int x = 0; x < width; x++)
                {
                    if (bytes[row + x * 4 + 3] <= 32) continue;
                    if (x < left) left = x;
                    if (y < top) top = y;
                    if (x > right) right = x;
                    if (y > bottom) bottom = y;
                }
            }
            if (right < left || bottom < top) return new Rectangle(0, 0, width, height);
            return Rectangle.FromLTRB(left, top, right + 1, bottom + 1);
        }
        finally { raw.UnlockBits(data); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ShellFileInfo
    {
        public IntPtr Icon;
        public int Index;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SHGetFileInfo(string path, uint attributes, out ShellFileInfo info, uint size, uint flags);

    [DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr icon);

    [DllImport("shell32.dll")]
    static extern int SHGetImageList(int size, ref Guid interfaceId, out IntPtr imageList);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int GetImageListIcon(IntPtr imageList, int index, uint flags, out IntPtr icon);

    static Icon ShellIcon(string path, int size)
    {
        ShellFileInfo info;
        uint infoSize = (uint)Marshal.SizeOf(typeof(ShellFileInfo));
        const uint systemIconIndex = 0x4000;
        int imageListId = size <= 32 ? 0 : size <= 48 ? 2 : 4;
        const uint transparent = 1;
        if (SHGetFileInfo(path, 0, out info, infoSize, systemIconIndex) != IntPtr.Zero)
        {
            var interfaceId = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950");
            IntPtr imageList;
            if (SHGetImageList(imageListId, ref interfaceId, out imageList) >= 0 && imageList != IntPtr.Zero)
            {
                try
                {
                    // Slot 10 is IImageList::GetIcon, including the three IUnknown slots.
                    IntPtr method = Marshal.ReadIntPtr(Marshal.ReadIntPtr(imageList), 10 * IntPtr.Size);
                    var getIcon = (GetImageListIcon)Marshal.GetDelegateForFunctionPointer(method, typeof(GetImageListIcon));
                    IntPtr icon;
                    if (getIcon(imageList, info.Index, transparent, out icon) >= 0 && icon != IntPtr.Zero)
                        return CloneShellIcon(icon);
                }
                finally { Marshal.Release(imageList); }
            }
        }

        SHGetFileInfo(path, 0, out info, infoSize, 0x100);
        return info.Icon == IntPtr.Zero ? (Icon)SystemIcons.Application.Clone() : CloneShellIcon(info.Icon);
    }

    static Icon CloneShellIcon(IntPtr icon)
    {
        try { return (Icon)Icon.FromHandle(icon).Clone(); }
        finally { DestroyIcon(icon); }
    }
}
