using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Xml.Linq;

static class PanelTypography
{
    internal static readonly Font Body = Create("Noto Sans SC", 8.75f, FontStyle.Regular);
    internal static readonly Font Title = Create("Noto Sans SC Medium", 10.25f, FontStyle.Bold);
    internal static readonly Font Caption = Create("Noto Sans SC", 7.75f, FontStyle.Regular);

    internal static Font Sized(float points)
    {
        return Create("Noto Sans SC", points, FontStyle.Regular);
    }

    static Font Create(string familyName, float points, FontStyle fallbackStyle)
    {
        try
        {
            using (var family = new FontFamily(familyName))
                return new Font(family, points, FontStyle.Regular);
        }
        catch (ArgumentException)
        {
            return new Font("Microsoft YaHei UI", points, fallbackStyle);
        }
    }
}

sealed class OpacitySetting : ToolStripControlHost
{
    internal readonly TrackBar Slider;
    readonly Label valueLabel;

    internal OpacitySetting() : base(new Panel())
    {
        Name = "BackgroundOpacity";
        var panel = (Panel)Control;
        panel.Font = PanelTypography.Body;
        panel.BackColor = SystemColors.Menu;
        panel.ForeColor = SystemColors.MenuText;
        int line = panel.Font.Height + 4;
        var caption = new Label { Text = "全局背景不透明度", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        valueLabel = new Label { Dock = DockStyle.Right, Width = line * 2, TextAlign = ContentAlignment.MiddleRight };
        var heading = new Panel { Dock = DockStyle.Top, Height = line };
        heading.Controls.Add(caption);
        heading.Controls.Add(valueLabel);
        Slider = new TrackBar { Name = "OpacitySlider", AccessibleName = caption.Text, Dock = DockStyle.Fill,
            AutoSize = false, TickStyle = TickStyle.None, Minimum = 0, Maximum = 100, Value = 60,
            SmallChange = 1, LargeChange = 10, BackColor = panel.BackColor };
        panel.Padding = new Padding(8, 2, 8, 2);
        panel.Controls.Add(Slider);
        panel.Controls.Add(heading);
        AutoSize = false;
        Size = new Size(Math.Max(220, line * 8), line + Math.Max(32, line) + 4);
        Slider.ValueChanged += (s, e) => UpdateLabel();
        UpdateLabel();
    }

    internal void UpdateLabel()
    {
        valueLabel.Text = (Slider.Enabled ? Slider.Value : 100) + "%";
    }
}

abstract class DesktopPanel : Form
{
    const int HeaderHeight = 48;
    const int MinimumWidth = 296;
    readonly DesktopGroups organizer;
    readonly string settingsFile;
    readonly string panelKind;
    readonly int minimumHeight;
    readonly bool rememberVisibility;
    readonly HeaderIconButton toggle;
    readonly HeaderIconButton lockButton;
    readonly Panel resizeStrip;
    readonly GlassHeader header;
    readonly ToolStripMenuItem glassOption;
    readonly OpacitySetting opacitySetting;
    readonly ToolStripMenuItem floatingOption;
    readonly Dictionary<Control, Color> surfaces = new Dictionary<Control, Color>();
    readonly List<GlassButton> glassButtons = new List<GlassButton>();
    IconListView iconGrid;
    int iconColumns;
    bool iconMetricsAdjusted;
    bool materialReady, applyingMaterial, transparencyAllowed, changingLayer;
    int repairAttempts;
    System.Windows.Forms.Timer repairTimer;
    Size expandedSize;
    bool collapsed;

    protected static readonly Color HeaderColor = Color.FromArgb(38, 43, 54);
    protected static readonly Color SurfaceColor = Color.FromArgb(25, 29, 39);
    protected static readonly Color AccentColor = Color.FromArgb(240, 214, 173);
    protected static readonly Color TextColor = Color.FromArgb(249, 248, 246);
    protected static readonly Color ButtonColor = Color.FromArgb(52, 58, 72);
    protected readonly Panel ContentArea = new Panel { Dock = DockStyle.Fill, BackColor = SurfaceColor };
    protected readonly ContextMenuStrip PanelMenu = new ContextMenuStrip { Font = PanelTypography.Body };
    protected readonly ToolTip Hints = new ToolTip();
    protected event EventHandler LockChanged;

    public bool Locked { get; private set; }
    public bool OpenOnStartup { get; private set; }
    public bool CompositedSurface { get; private set; }
    public string Title { get { return Text; } }

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr handle, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")]
    static extern IntPtr GetWindow(IntPtr handle, uint command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindow(string className, string windowName);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent, IntPtr child, string className, string windowName);
    [DllImport("user32.dll")]
    static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);
    delegate bool EnumWindowsProc(IntPtr handle, IntPtr parameter);

    static int anchorGeneration;
    static int cachedAnchorGeneration = -1;
    static IntPtr cachedIconHost;

    internal static void InvalidateDesktopAnchor()
    {
        anchorGeneration++;
    }

    static IntPtr IconHost()
    {
        if (cachedAnchorGeneration == anchorGeneration && cachedIconHost != IntPtr.Zero &&
            FindWindowEx(cachedIconHost, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            return cachedIconHost;
        IntPtr progman = FindWindow("Progman", null);
        IntPtr host = progman != IntPtr.Zero && FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero
            ? progman : IntPtr.Zero;
        if (host == IntPtr.Zero)
        {
            EnumWindows((handle, parameter) =>
            {
                if (FindWindowEx(handle, IntPtr.Zero, "SHELLDLL_DefView", null) == IntPtr.Zero) return true;
                host = handle;
                return false;
            }, IntPtr.Zero);
        }
        cachedIconHost = host;
        cachedAnchorGeneration = anchorGeneration;
        return host;
    }

    internal static bool IsDesktopHost(IntPtr window)
    {
        return window != IntPtr.Zero && window == IconHost();
    }

    internal static void CheckDesktopLayer()
    {
        // Explorer can replace the desktop after sign-in or resume without restarting our process.
        IntPtr host = IconHost();
        if (host == IntPtr.Zero) return;
        var panels = new Dictionary<IntPtr, DesktopPanel>();
        foreach (Form form in Application.OpenForms)
        {
            var panel = form as DesktopPanel;
            if (panel != null && panel.Visible && panel.IsHandleCreated)
                panels[panel.Handle] = panel;
        }
        if (panels.Count == 0) return;
        var obscured = new List<DesktopPanel>();
        bool behindDesktop = false;
        EnumWindows((handle, parameter) =>
        {
            if (handle == host) behindDesktop = true;
            DesktopPanel panel;
            if (panels.TryGetValue(handle, out panel))
            {
                if (behindDesktop || panel.WindowState == FormWindowState.Minimized) obscured.Add(panel);
                panels.Remove(handle);
            }
            return panels.Count != 0;
        }, IntPtr.Zero);
        foreach (var panel in obscured)
        {
            if (panel.WindowState == FormWindowState.Minimized) panel.WindowState = FormWindowState.Normal;
            if (panel.TopMost) continue;
            // Insert directly above the desktop, without taking focus or moving ahead of other apps.
            panel.changingLayer = true;
            try { SetWindowPos(panel.Handle, DesktopSlot(panel.Handle), 0, 0, 0, 0, 0x0013); }
            finally { panel.changingLayer = false; }
        }
    }

    static IntPtr DesktopSlot(IntPtr self)
    {
        IntPtr icons = IconHost();
        if (icons == IntPtr.Zero) return HwndBottom;
        IntPtr above = GetWindow(icons, 3);
        for (int guard = 0; guard < 8 && (above == self || above == icons); guard++)
            above = above == IntPtr.Zero ? IntPtr.Zero : GetWindow(above, 3);
        return above;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WindowPosition
    {
        public IntPtr Window, After;
        public int X, Y, Width, Height;
        public uint Flags;
    }

    static readonly IntPtr HwndBottom = new IntPtr(1);

    protected DesktopPanel(DesktopGroups app, string settingsFile, string defaultTitle, string panelKind,
        Rectangle initialBounds, int minimumHeight, bool rememberVisibility = false)
    {
        organizer = app;
        if (DesktopGroups.WindowMark != null) Icon = DesktopGroups.WindowMark;
        this.settingsFile = settingsFile;
        this.panelKind = panelKind;
        this.minimumHeight = minimumHeight;
        this.rememberVisibility = rememberVisibility;
        expandedSize = initialBounds.Size;
        OpenOnStartup = true;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        MinimizeBox = false;
        Bounds = initialBounds;
        BackColor = SurfaceColor;
        ForeColor = TextColor;
        Font = PanelTypography.Body;

        var shell = new Panel { Dock = DockStyle.Fill, BackColor = SurfaceColor };
        header = new GlassHeader { Dock = DockStyle.Top, Height = HeaderHeight,
            Width = ClientSize.Width, BackColor = HeaderColor, ForeColor = Color.White,
            Font = PanelTypography.Title };
        header.Text = Text = defaultTitle;
        lockButton = HeaderButton(2, "PanelLock", HeaderGlyph.Unlocked);
        lockButton.Click += (s, e) => ToggleLock();
        toggle = HeaderButton(1, "PanelToggle", HeaderGlyph.Collapse);
        toggle.Click += (s, e) => Toggle();
        var more = HeaderButton(0, "PanelOptions", HeaderGlyph.More);
        more.AccessibleName = panelKind + "菜单";
        more.ContextMenuStrip = PanelMenu;
        header.ContextMenuStrip = PanelMenu;
        Hints.SetToolTip(more, more.AccessibleName);
        more.Click += (s, e) => PanelMenu.Show(more, new Point(0, more.Height));
        header.Controls.AddRange(new Control[] { lockButton, toggle, more });

        glassOption = new ToolStripMenuItem("液态玻璃") { Name = "GlassEffect", CheckOnClick = true, Checked = app.LiquidGlass };
        opacitySetting = new OpacitySetting();
        var settingsMenu = new ToolStripMenuItem("设置") { Name = "PanelSettings" };
        var fontColors = new ToolStripMenuItem("全局字体颜色") { Name = "GlobalFontColor" };
        var defaultColor = new ToolStripMenuItem("默认");
        defaultColor.Click += (s, e) => app.SetFontColor(Color.Empty);
        var customColor = new ToolStripMenuItem("选择颜色…");
        customColor.Click += (s, e) =>
        {
            using (var picker = new ColorDialog { Color = PickTextColor(TextColor), FullOpen = true })
                if (picker.ShowDialog(this) == DialogResult.OK) app.SetFontColor(picker.Color);
        };
        fontColors.DropDownItems.AddRange(new ToolStripItem[] { defaultColor, customColor });
        fontColors.DropDownOpening += (s, e) =>
        {
            defaultColor.Checked = app.FontColor.IsEmpty;
            customColor.Checked = !app.FontColor.IsEmpty;
        };
        var startup = new ToolStripMenuItem("开机自启") { Name = "StartWithWindows" };
        settingsMenu.DropDownOpening += (s, e) =>
        {
            try
            {
                startup.Checked = StartupShortcut.Enabled;
                startup.Enabled = true;
            }
            catch (Exception ex)
            {
                Program.LogFailure(ex);
                startup.Checked = startup.Enabled = false;
            }
        };
        startup.Click += (s, e) =>
        {
            try
            {
                StartupShortcut.SetEnabled(!StartupShortcut.Enabled);
                startup.Checked = StartupShortcut.Enabled;
            }
            catch (Exception ex)
            {
                Program.LogFailure(ex);
                MessageBox.Show(this, "无法更新开机自启设置。请检查是否能访问当前用户的启动文件夹。", "小小桌面");
            }
        };
        settingsMenu.DropDownItems.AddRange(new ToolStripItem[] { opacitySetting, glassOption, fontColors,
            new ToolStripSeparator(), startup });
        floatingOption = new ToolStripMenuItem("悬浮置顶") { Name = "FloatOnTop", CheckOnClick = true };
        PanelMenu.Items.Add(settingsMenu);
        PanelMenu.Items.Add(floatingOption);
        PanelMenu.Items.Add(new ToolStripSeparator());
        glassOption.Click += (s, e) =>
        {
            app.SetLiquidGlass(glassOption.Checked);
            app.SaveAppearance();
        };
        opacitySetting.Slider.Value = app.BackgroundOpacity;
        opacitySetting.Slider.ValueChanged += (s, e) =>
        {
            var slider = opacitySetting.Slider;
            if (!materialReady || applyingMaterial || !transparencyAllowed ||
                slider.Value == Math.Max(slider.Minimum, app.BackgroundOpacity)) return;
            app.SetBackgroundOpacity(slider.Value);
            if (!slider.Capture) app.SaveAppearance();
        };
        app.BackgroundOpacityChanged += ApplySharedOpacity;
        app.LiquidGlassChanged += ApplySharedGlass;
        app.FontColorChanged += ApplyFontColor;
        opacitySetting.Slider.MouseCaptureChanged += (s, e) => { if (!opacitySetting.Slider.Capture) app.SaveAppearance(); };
        settingsMenu.DropDownClosed += (s, e) => app.SaveAppearance();
        floatingOption.Click += (s, e) =>
        {
            ApplyFloating();
            Save();
        };

        var body = new Panel { Dock = DockStyle.Fill, BackColor = SurfaceColor };
        resizeStrip = new Panel { Dock = DockStyle.Bottom, Height = 17, BackColor = SurfaceColor };
        var grip = new GlassLabel { Name = "PanelResizeGrip", Text = "⋰", ForeColor = Color.FromArgb(177, 182, 196),
            TextAlign = ContentAlignment.MiddleCenter, Dock = DockStyle.Right, Width = 28,
            Cursor = Cursors.SizeNWSE, AccessibleName = "调整" + panelKind + "大小" };
        Hints.SetToolTip(grip, "拖动调整大小，边缘会吸附到旁边的窗口");
        resizeStrip.Controls.Add(grip);
        body.Controls.Add(ContentArea);
        body.Controls.Add(resizeStrip);
        // Keep the header's right-anchored buttons aligned from the very first layout pass.
        shell.Size = ClientSize;
        shell.Controls.Add(body);
        shell.Controls.Add(header);
        Controls.Add(shell);
        BindResizeGrip(grip);
        BindTitleDrag();
        FormClosing += (s, e) =>
        {
            app.SaveAppearance();
            if (!app.Exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HidePanel();
            }
        };
        Disposed += (s, e) =>
        {
            app.BackgroundOpacityChanged -= ApplySharedOpacity;
            app.LiquidGlassChanged -= ApplySharedGlass;
            app.FontColorChanged -= ApplyFontColor;
            if (repairTimer != null) repairTimer.Dispose();
            Hints.Dispose();
            PanelMenu.Dispose();
        };
        SizeChanged += (s, e) => UpdateCorners();
    }

    protected void RestoreLayout(IconListView grid = null)
    {
        iconGrid = grid;
        bool loaded = LoadSettings();
        int savedColumns = iconColumns;
        int savedWidth = expandedSize.Width;
        if (grid != null)
        {
            if (iconColumns < 1)
            {
                iconColumns = loaded ? Math.Max(1, expandedSize.Width / grid.IconCellSize.Width) : 3;
                ApplyIconColumnWidth();
            }
            AddColumnMenu();
        }
        KeepOnScreen();
        bool adjustedGrid = grid != null && loaded && (savedColumns != iconColumns || savedWidth != expandedSize.Width);
        if (adjustedGrid || iconMetricsAdjusted || (rememberVisibility && !File.Exists(settingsFile))) Save();
    }

    void AddColumnMenu()
    {
        var widths = new ToolStripMenuItem("图标列数") { Name = "IconColumns" };
        var lockItem = new ToolStripMenuItem { Name = "CompactLock" };
        var foldItem = new ToolStripMenuItem { Name = "CompactToggle" };
        lockItem.Click += (s, e) => ToggleLock();
        foldItem.Click += (s, e) => Toggle();
        PanelMenu.Items.Insert(0, widths);
        PanelMenu.Items.Insert(1, lockItem);
        PanelMenu.Items.Insert(2, foldItem);
        Hints.SetToolTip(resizeStrip.Controls["PanelResizeGrip"], "拖动调整大小。靠近其他窗口时边缘会吸附，左右留出一点空隙");
        header.SizeChanged += (s, e) => FitHeaderButtons();
        FitHeaderButtons();
        PanelMenu.Opening += (s, e) =>
        {
            lockItem.Text = lockButton.AccessibleName;
            lockItem.Visible = !lockButton.Visible;
            foldItem.Text = toggle.AccessibleName;
            foldItem.Visible = !toggle.Visible;
            widths.Enabled = !Locked;
            int maximum = Math.Max(1, Screen.FromPoint(Location).WorkingArea.Width / iconGrid.IconCellSize.Width);
            var items = widths.DropDownItems;
            while (items.Count > maximum)
            {
                var last = items[items.Count - 1];
                items.RemoveAt(items.Count - 1);
                last.Dispose();
            }
            while (items.Count < maximum)
            {
                int count = items.Count + 1;
                items.Add(new ToolStripMenuItem(count + " 列", null, (sender, args) =>
                {
                    if (Locked || iconColumns == count) return;
                    iconColumns = count;
                    ApplyIconColumnWidth();
                    KeepOnScreen();
                    Save();
                }));
            }
            for (int i = 0; i < items.Count; i++)
                ((ToolStripMenuItem)items[i]).Checked = i + 1 == iconColumns;
        };
    }

    void FitHeaderButtons()
    {
        lockButton.Visible = header.Width >= 200;
        toggle.Visible = header.Width >= 154;
        Hints.SetToolTip(header, header.Width < 200 ? Title : null);
    }

    int FitColumnWidth(int columns, int availableWidth, int cellWidth)
    {
        iconColumns = Math.Max(1, Math.Min(columns, availableWidth / cellWidth));
        return iconColumns * cellWidth;
    }

    internal void ApplyIconColumnWidth()
    {
        if (iconGrid == null) return;
        int cell = iconGrid.IconCellSize.Width;
        int available = Screen.FromPoint(Location).WorkingArea.Width;
        expandedSize = new Size(FitColumnWidth(Math.Max(1, iconColumns), available, cell), expandedSize.Height);
    }

    int PreserveIconWidth(int availableWidth)
    {
        int cell = Math.Max(1, iconGrid.IconCellSize.Width);
        int width = expandedSize.Width;
        if (width > availableWidth)
        {
            int columns = availableWidth / cell;
            width = columns < 1 ? Math.Min(cell, Math.Max(1, availableWidth)) : columns * cell;
        }
        if (width < 1) width = Math.Min(cell, Math.Max(1, availableWidth));
        iconColumns = Math.Max(1, width / cell);
        return width;
    }

    protected override bool ShowWithoutActivation { get { return true; } }

    void ApplyFloating()
    {
        changingLayer = true;
        try
        {
            TopMost = floatingOption.Checked;
            if (Visible)
            {
                if (TopMost) BringToFront(); else LowerToDesktop();
            }
        }
        finally { changingLayer = false; }
    }

    void LowerToDesktop()
    {
        if (!TopMost && IsHandleCreated) SetWindowPos(Handle, HwndBottom, 0, 0, 0, 0, 0x0013);
    }

    public void RepairAfterResume()
    {
        if (IsDisposed || !IsHandleCreated) return;
        repairAttempts = 0;
        TryRepairSurface();
        if (!Visible) return;
        if (repairTimer == null)
        {
            repairTimer = new System.Windows.Forms.Timer { Interval = 1200 };
            repairTimer.Tick += (s, e) =>
            {
                if (IsDisposed || !Visible || !GlassMaterial.TransparencyAllowed() || repairAttempts >= 4)
                {
                    repairTimer.Stop();
                    return;
                }
                if (CompositedSurface)
                {
                    // A successful call before the wallpaper loads can still leave the system tint.
                    repairTimer.Stop();
                    ApplySharedOpacity();
                    return;
                }
                TryRepairSurface();
            };
        }
        repairTimer.Start();
    }

    void TryRepairSurface()
    {
        repairAttempts++;
        if (IsDisposed || !IsHandleCreated || !Visible) return;
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        KeepOnScreen();
        ApplyMaterial();
        if (TopMost) SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0013);
        else LowerToDesktop();
        Invalidate(true);
    }

    public void ShowOnDesktop()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        LowerToDesktop();
        if (CompositedSurface) ApplySharedOpacity();
    }

    HeaderIconButton HeaderButton(int indexFromRight, string name, HeaderGlyph glyph)
    {
        const int target = 36, rightMargin = 8;
        return new HeaderIconButton { Name = name, Glyph = glyph,
            Bounds = new Rectangle(header.Width - rightMargin - (indexFromRight + 1) * target,
                (HeaderHeight - target) / 2, target, target),
            Anchor = AnchorStyles.Top | AnchorStyles.Right, Cursor = Cursors.Hand };
    }

    void BindResizeGrip(Control grip)
    {
        Point origin = Point.Empty;
        Size original = Size.Empty;
        grip.MouseDown += (s, e) =>
        {
            if (Locked || collapsed || e.Button != MouseButtons.Left) return;
            origin = grip.PointToScreen(e.Location);
            original = Size;
            grip.Capture = true;
        };
        grip.MouseMove += (s, e) =>
        {
            if (Locked || collapsed || !grip.Capture || e.Button != MouseButtons.Left) return;
            Point pointer = grip.PointToScreen(e.Location);
            Rectangle area = Screen.FromPoint(Location).WorkingArea;
            int requested = original.Width + pointer.X - origin.X;
            int requestedHeight = original.Height + pointer.Y - origin.Y;
            int available = area.Right - Left;
            var proposed = new Rectangle(Left, Top, requested, requestedHeight);
            Rectangle snapped = SnapResizeToOthers(proposed);
            bool widthSnapped = snapped.Right != proposed.Right;
            bool heightSnapped = snapped.Bottom != proposed.Bottom;
            int width;
            if (widthSnapped)
            {
                int minWidth = iconGrid != null ? iconGrid.IconCellSize.Width : MinimumWidth;
                width = Math.Max(minWidth, Math.Min(snapped.Width, Math.Max(minWidth, available)));
                if (iconGrid != null)
                    iconColumns = Math.Max(1, width / Math.Max(1, iconGrid.IconCellSize.Width));
            }
            else if (iconGrid != null)
            {
                int cell = iconGrid.IconCellSize.Width;
                width = FitColumnWidth((requested + cell / 2) / cell, available, cell);
            }
            else width = Math.Max(MinimumWidth, Math.Min(requested, available));
            int room = Math.Max(minimumHeight, area.Bottom - Top);
            int height = heightSnapped
                ? Math.Max(minimumHeight, Math.Min(snapped.Height, room))
                : Math.Max(minimumHeight, Math.Min(requestedHeight, room));
            expandedSize = new Size(width, height);
            if (Size != expandedSize) Size = expandedSize;
        };
        grip.MouseUp += (s, e) => { if (e.Button == MouseButtons.Left) grip.Capture = false; };
        grip.MouseCaptureChanged += (s, e) => { if (!grip.Capture) Save(); };
    }

    void BindTitleDrag()
    {
        Point origin = Point.Empty;
        Point original = Point.Empty;
        header.MouseDown += (s, e) =>
        {
            if (Locked || e.Button != MouseButtons.Left) return;
            origin = Cursor.Position;
            original = Location;
            header.Capture = true;
        };
        header.MouseMove += (s, e) =>
        {
            if (Locked || !header.Capture || e.Button != MouseButtons.Left) return;
            Point pointer = Cursor.Position;
            var proposed = new Point(original.X + pointer.X - origin.X, original.Y + pointer.Y - origin.Y);
            Location = SnapToOtherGroups(proposed);
        };
        header.MouseUp += (s, e) =>
        {
            if (Locked || e.Button != MouseButtons.Left) return;
            header.Capture = false;
            KeepOnScreen();
            Save();
        };
        header.DoubleClick += (s, e) => Toggle();
    }

    Point SnapToOtherGroups(Point proposed)
    {
        if (!(this is GroupPanel)) return proposed;
        var others = new List<Rectangle>();
        foreach (Form form in Application.OpenForms)
        {
            var group = form as GroupPanel;
            if (group == null || group == this || !group.Visible) continue;
            others.Add(group.Bounds);
        }
        if (others.Count == 0) return proposed;
        return SnapEdges(new Rectangle(proposed, Size), others.ToArray(), SnapReach, SnapGap);
    }

    Rectangle SnapResizeToOthers(Rectangle proposed)
    {
        var others = new List<Rectangle>();
        foreach (Form form in Application.OpenForms)
        {
            var panel = form as DesktopPanel;
            if (panel == null || panel == this || !panel.Visible) continue;
            others.Add(panel.Bounds);
        }
        if (others.Count == 0) return proposed;
        return SnapResize(proposed, others.ToArray(), SnapReach, SnapGap);
    }

    const int SnapReach = 12;
    const int SnapGap = 8;

    // Match edges. Windows that sit beside or above one another keep a small gap instead of touching.
    // Side-by-side snapping aligns nearby top edges regardless of window height.
    internal static Point SnapEdges(Rectangle moving, Rectangle[] others, int limit, int gap)
    {
        int x = moving.X, y = moving.Y;
        int bestX = limit + 1, bestY = limit + 1;
        int bestSide = 0, bestSideVertical = int.MaxValue;
        int neighborTop = moving.Top;
        foreach (Rectangle other in others)
        {
            int besideRight = other.Left - moving.Width - gap;
            int[] xs = {
                other.Left, other.Right - moving.Width,
                other.Right + gap, besideRight };
            for (int i = 0; i < xs.Length; i++)
            {
                int edge = xs[i];
                int distance = Math.Abs(edge - moving.X);
                // At equal horizontal distance, prefer the right neighbor, then the left neighbor.
                int side = i == 3 ? 2 : i == 2 ? 1 : 0;
                int vertical = Math.Abs(other.Top - moving.Y);
                bool closer = distance < Math.Abs(bestX);
                bool sameX = distance == Math.Abs(bestX);
                bool preferSide = sameX && side > bestSide;
                bool nearerRow = sameX && side != 0 && side == bestSide && vertical < bestSideVertical;
                if (distance <= limit && (closer || preferSide || nearerRow))
                {
                    bestX = edge - moving.X;
                    x = edge;
                    bestSide = side;
                    bestSideVertical = vertical;
                    neighborTop = other.Top;
                }
            }
            int[] ys = {
                other.Top, other.Bottom - moving.Height,
                other.Bottom + gap, other.Top - moving.Height - gap };
            foreach (int edge in ys)
            {
                int distance = Math.Abs(edge - moving.Y);
                if (distance <= limit && distance < Math.Abs(bestY))
                {
                    bestY = edge - moving.Y;
                    y = edge;
                }
            }
        }
        if (bestSide != 0 && bestSideVertical <= limit) y = neighborTop;
        return new Point(x, y);
    }

    // Resize keeps the top-left corner. The right and bottom edges align, and stop a small gap short of the next window.
    internal static Rectangle SnapResize(Rectangle moving, Rectangle[] others, int limit, int gap)
    {
        int right = moving.Right;
        int bottom = moving.Bottom;
        int bestX = limit + 1, bestY = limit + 1;
        int snappedRight = right, snappedBottom = bottom;
        foreach (Rectangle other in others)
        {
            int[] rights = { other.Right, other.Left - gap };
            foreach (int edge in rights)
            {
                int distance = Math.Abs(edge - right);
                if (distance <= limit && distance < Math.Abs(bestX))
                {
                    bestX = edge - right;
                    snappedRight = edge;
                }
            }
            int[] bottoms = { other.Bottom, other.Top - gap };
            foreach (int edge in bottoms)
            {
                int distance = Math.Abs(edge - bottom);
                if (distance <= limit && distance < Math.Abs(bestY))
                {
                    bestY = edge - bottom;
                    snappedBottom = edge;
                }
            }
        }
        return new Rectangle(moving.Left, moving.Top,
            Math.Max(1, snappedRight - moving.Left), Math.Max(1, snappedBottom - moving.Top));
    }

    void UpdateCorners()
    {
        // DWM clips the live backdrop and every child together. A window region disables that clip.
        if (!materialReady || CompositedSurface || ClientSize.Width < 1 || ClientSize.Height < 1) return;
        using (var outline = GlassMaterial.Rounded(ClientRectangle, 14))
            Region = new Region(outline);
    }

    protected override void OnLoad(EventArgs e)
    {
        if (!materialReady)
        {
            BindGlassControls(this);
            materialReady = true;
        }
        ApplyFontColor();
        ApplyMaterial();
        base.OnLoad(e);
    }

    protected Color PickTextColor(Color defaultColor)
    {
        return organizer.FontColor.IsEmpty || SystemInformation.HighContrast ? defaultColor : organizer.FontColor;
    }

    protected virtual void ApplyFontColor()
    {
        header.ForeColor = PickTextColor(Color.White);
        Invalidate(true);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (materialReady) ApplyMaterial();
    }

    protected override void WndProc(ref Message message)
    {
        const int windowPosChanging = 0x0046;
        const uint noZOrder = 0x0004;
        if (message.Msg == windowPosChanging && floatingOption != null && !changingLayer)
        {
            // An activation must not swap adjacent glass panels: their shadows sample each other.
            // HWND_BOTTOM after sleep lands behind the wallpaper, so pin that request above the desktop icons.
            var position = (WindowPosition)Marshal.PtrToStructure(message.LParam, typeof(WindowPosition));
            if ((position.Flags & noZOrder) == 0)
            {
                bool toBottom = position.After == HwndBottom;
                bool layerChange = position.After == new IntPtr(-1) || position.After == new IntPtr(-2);
                if (!floatingOption.Checked && (toBottom || !Visible || layerChange))
                    position.After = DesktopSlot(Handle);
                else if (Visible && !layerChange && !toBottom)
                    position.Flags |= noZOrder;
                Marshal.StructureToPtr(position, message.LParam, false);
            }
        }
        base.WndProc(ref message);
        if (!materialReady || applyingMaterial || !IsHandleCreated || Disposing) return;
        const int compositionChanged = 0x031E, settingsChanged = 0x001A, displayChanged = 0x007E, dpiChanged = 0x02E0;
        if (message.Msg == compositionChanged ||
            (message.Msg == settingsChanged && GlassMaterial.TransparencyAllowed() != transparencyAllowed))
            ApplyMaterial();
        if (iconGrid != null && (message.Msg == settingsChanged || message.Msg == displayChanged || message.Msg == dpiChanged))
            BeginInvoke((MethodInvoker)(() =>
            {
                if (IsDisposed || Disposing) return;
                KeepOnScreen();
                iconGrid.FitFileCaptions();
                iconGrid.UpdateIconWorkArea();
            }));
    }

    void BindGlassControls(Control control)
    {
        var button = control as GlassButton;
        if (button != null) glassButtons.Add(button);
        else if (control == this || control.BackColor == SurfaceColor || control.BackColor == HeaderColor)
            surfaces[control] = control.BackColor;
        foreach (Control child in control.Controls) BindGlassControls(child);
    }

    void ApplySharedOpacity()
    {
        var slider = opacitySetting.Slider;
        int percent = Math.Max(slider.Minimum, organizer.BackgroundOpacity);
        slider.Value = percent;
        if (!materialReady || applyingMaterial || !transparencyAllowed) return;
        if (CompositedSurface)
        {
            if (!GlassMaterial.SetTint(Handle, glassOption.Checked, percent)) ApplyMaterial();
        }
        else Opacity = percent / 100.0;
    }

    void ApplySharedGlass()
    {
        bool enabled = organizer.LiquidGlass;
        if (glassOption.Checked != enabled) glassOption.Checked = enabled;
        if (!materialReady || applyingMaterial) return;
        ApplyMaterial();
    }

    void ApplyMaterial()
    {
        if (!materialReady || applyingMaterial || !IsHandleCreated) return;
        applyingMaterial = true;
        try
        {
            transparencyAllowed = GlassMaterial.TransparencyAllowed();
            var slider = opacitySetting.Slider;
            glassOption.Enabled = slider.Enabled = transparencyAllowed;
            if (transparencyAllowed)
            {
                // A layered whole-window opacity also dims text and prevents native acrylic.
                Opacity = 1;
                AllowTransparency = false;
                if (Region != null) Region = null;
                CompositedSurface = GlassMaterial.Enable(Handle, glassOption.Checked, organizer.BackgroundOpacity);
            }
            else
            {
                if (CompositedSurface) GlassMaterial.Disable(Handle);
                CompositedSurface = false;
            }
            // Without a compositor WinForms fades the entire window. Keep it reachable at the minimum.
            slider.Minimum = transparencyAllowed && !CompositedSurface ? 1 : 0;
            slider.Value = Math.Max(slider.Minimum, organizer.BackgroundOpacity);
            if (!CompositedSurface) Opacity = transparencyAllowed ? slider.Value / 100.0 : 1;
            opacitySetting.UpdateLabel();
            foreach (var surface in surfaces)
            {
                surface.Key.BackColor = CompositedSurface ? Color.Black : surface.Value;
                var list = surface.Key as IconListView;
                if (list != null)
                {
                    list.GlassBackground = CompositedSurface;
                    list.OwnerDraw = CompositedSurface || list.View == View.LargeIcon ||
                        (list is DueListView && !SystemInformation.HighContrast);
                }
                var label = surface.Key as GlassLabel;
                if (label != null) label.Glass = CompositedSurface;
            }
            foreach (var button in glassButtons)
            {
                button.Glass = CompositedSurface;
                button.FlatAppearance.MouseOverBackColor = button.BackColor;
                button.FlatAppearance.MouseDownBackColor = button.BackColor;
            }
            header.Glass = CompositedSurface;
            header.Specular = glassOption.Checked;
            UpdateCorners();
            Invalidate(true);
        }
        finally { applyingMaterial = false; }
    }

    public void Rename(string name)
    {
        header.Text = Text = name;
        if (iconGrid != null && header.Width < 200) Hints.SetToolTip(header, name);
        Save();
    }

    void ToggleLock()
    {
        Locked = !Locked;
        ApplyState();
        if (LockChanged != null) LockChanged(this, EventArgs.Empty);
        Save();
    }

    void Toggle()
    {
        collapsed = !collapsed;
        KeepOnScreen();
        Save();
    }

    void ApplyState()
    {
        Size = new Size(expandedSize.Width, collapsed ? HeaderHeight : expandedSize.Height);
        resizeStrip.Visible = !Locked && !collapsed;
        toggle.Glyph = collapsed ? HeaderGlyph.Expand : HeaderGlyph.Collapse;
        toggle.AccessibleName = (collapsed ? "展开" : "折叠") + panelKind;
        Hints.SetToolTip(toggle, toggle.AccessibleName);
        lockButton.Glyph = Locked ? HeaderGlyph.Locked : HeaderGlyph.Unlocked;
        lockButton.AccessibleName = (Locked ? "解锁" : "锁定") + panelKind;
        Hints.SetToolTip(lockButton, lockButton.AccessibleName);
        header.Cursor = Locked ? Cursors.Default : Cursors.SizeAll;
    }

    public void KeepOnScreen()
    {
        Rectangle area = (iconGrid == null ? Screen.FromRectangle(Bounds) : Screen.FromPoint(Location)).WorkingArea;
        int width = iconGrid == null ? Math.Min(expandedSize.Width, Math.Max(MinimumWidth, area.Width))
            : PreserveIconWidth(area.Width);
        expandedSize = new Size(
            width,
            Math.Min(expandedSize.Height, Math.Max(minimumHeight, area.Height)));
        ApplyState();
        Location = new Point(
            Math.Max(area.Left, Math.Min(Left, area.Right - Width)),
            Math.Max(area.Top, Math.Min(Top, area.Bottom - Height)));
    }

    protected void HidePanel()
    {
        if (rememberVisibility)
        {
            OpenOnStartup = false;
            Save();
        }
        Hide();
    }

    protected void RevealPanel()
    {
        bool changed = !OpenOnStartup || collapsed;
        OpenOnStartup = true;
        collapsed = false;
        KeepOnScreen();
        if (changed) Save();
        ShowOnDesktop();
        Activate();
    }

    bool LoadSettings()
    {
        try
        {
            XElement settings = XElement.Load(settingsFile);
            header.Text = Text = (string)settings.Attribute("name") ?? Title;
            Location = new Point((int?)settings.Attribute("x") ?? Left, (int?)settings.Attribute("y") ?? Top);
            collapsed = (bool?)settings.Attribute("collapsed") ?? false;
            Locked = (bool?)settings.Attribute("locked") ?? false;
            floatingOption.Checked = (bool?)settings.Attribute("floating") ?? false;
            ApplyFloating();
            OpenOnStartup = !rememberVisibility || ((bool?)settings.Attribute("visible") ?? true);
            int.TryParse((string)settings.Attribute("columns"), out iconColumns);
            expandedSize = new Size(
                Math.Max(iconGrid == null ? MinimumWidth : 1, (int?)settings.Attribute("width") ?? expandedSize.Width),
                Math.Max(minimumHeight, (int?)settings.Attribute("height") ?? expandedSize.Height));
            ReadPanelSettings(settings);
            return true;
        }
        catch (IOException) { }
        catch (System.Xml.XmlException) { }
        catch (FormatException) { }
        return false;
    }

    protected virtual void ReadPanelSettings(XElement settings) { }

    protected void FitStoredWidthToCell(int cellWidth)
    {
        if (cellWidth < 1 || iconColumns < 1) return;
        int fitted = Math.Max(1, (expandedSize.Width + cellWidth / 2) / cellWidth);
        if (fitted == iconColumns) return;
        iconColumns = fitted;
        iconMetricsAdjusted = true;
    }

    protected virtual void WritePanelSettings(XElement settings) { }

    public void Save()
    {
        var settings = new XElement("panel", new XAttribute("name", Title),
            new XAttribute("x", Left), new XAttribute("y", Top), new XAttribute("collapsed", collapsed),
            new XAttribute("locked", Locked), new XAttribute("width", expandedSize.Width),
            new XAttribute("height", expandedSize.Height), new XAttribute("floating", floatingOption.Checked));
        if (rememberVisibility) settings.SetAttributeValue("visible", OpenOnStartup);
        if (iconGrid != null) settings.SetAttributeValue("columns", iconColumns);
        WritePanelSettings(settings);
        try { WriteXml(settingsFile, settings); }
        catch (IOException ex) { MessageBox.Show(this, ex.Message, "无法保存窗口设置"); }
        catch (UnauthorizedAccessException ex) { MessageBox.Show(this, ex.Message, "无法保存窗口设置"); }
    }

    internal static void WriteXml(string path, XElement document)
    {
        string temporary = path + ".tmp";
        document.Save(temporary);
        if (File.Exists(path)) File.Replace(temporary, path, null);
        else File.Move(temporary, path);
    }
}
