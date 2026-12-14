using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Xml.Linq;

sealed class TodoPanel : DesktopPanel
{
    internal static readonly Size InitialSize = new Size(380, 304);
    static readonly float[] FontSteps = { 8.75f, 11f, 13f, 16f };

    sealed class Entry
    {
        public readonly string Text;
        public readonly bool Done;
        public readonly DateTime? Due;
        public Entry(string text, bool done, DateTime? due) { Text = text; Done = done; Due = due; }
    }

    sealed class TaskInput : TextBox
    {
        public bool Composing { get; private set; }
        internal Color PlaceholderColor { get; set; }

        protected override bool IsInputKey(Keys keyData)
        {
            return keyData == Keys.Enter || keyData == Keys.Escape || base.IsInputKey(keyData);
        }

        protected override void WndProc(ref Message message)
        {
            const int startComposition = 0x010D, endComposition = 0x010E;
            const int paint = 0x000F, print = 0x0317, printClient = 0x0318;
            if (message.Msg == startComposition) Composing = true;
            if (message.Msg == endComposition) Composing = false;
            base.WndProc(ref message);
            if (message.Msg != paint && message.Msg != print && message.Msg != printClient) return;
            if (TextLength != 0 || Composing) return;
            using (Graphics canvas = message.WParam == IntPtr.Zero ? CreateGraphics() : Graphics.FromHdc(message.WParam))
            {
                var panel = FindForm() as DesktopPanel;
                if (panel != null && panel.CompositedSurface)
                    GlassMaterial.PaintLayer(canvas, ClientSize, g =>
                    {
                        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                        using (var ink = new SolidBrush(PlaceholderColor.IsEmpty
                            ? Color.FromArgb(219, 226, 234) : PlaceholderColor))
                        using (var format = new StringFormat { LineAlignment = StringAlignment.Center })
                            g.DrawString("输入待办事项…", Font, ink, ClientRectangle, format);
                    });
                else
                    TextRenderer.DrawText(canvas, "输入待办事项…", Font, ClientRectangle,
                        PlaceholderColor.IsEmpty ? Color.FromArgb(191, 199, 212) : PlaceholderColor,
                        TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
            }
        }
    }

    readonly string dataFile;
    List<Entry> entries = new List<Entry>();
    readonly TaskInput input;
    readonly GlassButton dateButton;
    readonly Button submit;
    readonly Button edit;
    readonly Button remove;
    readonly DueListView list;
    readonly Label empty;
    readonly Label status;
    readonly Panel footer;
    Font completedFont;
    readonly Panel composer;
    ImageList rowSize;
    Font ownedFont;
    int fontStep;
    readonly ToolStripItem retry;
    ListViewItem editing;
    string draftBeforeEdit = "";
    DateTime? selectedDue, draftDueBeforeEdit;
    internal bool HasDraft
    {
        get { return editing != null || input.Composing || input.TextLength != 0 || selectedDue.HasValue; }
    }
    bool ready;
    bool fillingList;

    public TodoPanel(DesktopGroups app, string root, Rectangle initialBounds)
        : base(app, Path.Combine(root, "todo-window.xml"), "待办事项", "待办窗口", initialBounds, 210, true)
    {
        dataFile = Path.Combine(root, "todos.xml");
        completedFont = new Font(Font, FontStyle.Strikeout);
        int buttonWidth = Math.Max(52, TextRenderer.MeasureText("保存", Font).Width + 12);
        int buttonHeight = Math.Max(32, Font.Height + 10);

        composer = new Panel { Dock = DockStyle.Top, Height = buttonHeight + 20,
            Padding = new Padding(16, 11, 16, 9), BackColor = SurfaceColor };
        var field = new Panel { Dock = DockStyle.Fill, BackColor = HeaderColor, Padding = new Padding(10, 2, 4, 2) };
        var editor = new Panel { Dock = DockStyle.Fill, BackColor = HeaderColor };
        input = new TaskInput { Name = "TodoInput", AccessibleName = "待办内容",
            BorderStyle = BorderStyle.None, BackColor = HeaderColor, ForeColor = TextColor };
        field.SizeChanged += (s, e) =>
        {
            using (var shape = GlassMaterial.Rounded(field.ClientRectangle, 10)) field.Region = new Region(shape);
        };
        editor.Controls.Add(input);
        field.Paint += (s, e) =>
        {
            if (field.Width < 3 || field.Height < 3) return;
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var shape = GlassMaterial.Rounded(new RectangleF(1, 1, field.Width - 2, field.Height - 2), 9))
            using (var pen = new Pen(CompositedSurface ? Color.FromArgb(107, 218, 231, 241) : Color.FromArgb(88, 103, 118)))
                e.Graphics.DrawPath(pen, shape);
        };
        editor.Resize += (s, e) => input.SetBounds(0, Math.Max(0, (editor.Height - input.PreferredHeight) / 2),
            Math.Max(1, editor.Width), input.PreferredHeight);
        submit = ActionButton("TodoSubmit", "+", buttonHeight, GlassButtonStyle.Primary);
        submit.AccessibleName = "添加待办";
        Hints.SetToolTip(submit, submit.AccessibleName);
        dateButton = ActionButton("TodoDue", "日期", buttonHeight, GlassButtonStyle.Calendar);
        var dateMenu = new ContextMenuStrip { Font = Font, ShowImageMargin = false };
        var calendar = new MonthCalendar { Name = "DueCalendar", MaxSelectionCount = 1 };
        dateMenu.Items.Add(new ToolStripControlHost(calendar) { Margin = Padding.Empty, Padding = Padding.Empty });
        var clearDate = dateMenu.Items.Add("清除截止日期", null, (s, e) => SetDue(null));
        clearDate.Name = "ClearDue";
        calendar.DateSelected += (s, e) => { SetDue(e.Start.Date); dateMenu.Close(); };
        dateButton.ContextMenuStrip = dateMenu;
        dateMenu.Opening += (s, e) =>
        {
            var day = selectedDue ?? DateTime.Today;
            calendar.SetDate(day >= calendar.MinDate && day <= calendar.MaxDate ? day : DateTime.Today);
            clearDate.Enabled = selectedDue.HasValue;
        };
        dateButton.Click += (s, e) => dateMenu.Show(dateButton, new Point(0, dateButton.Height));
        ContentArea.SizeChanged += (s, e) => FitDateButton();
        SetDue(null);
        field.Controls.Add(editor);
        field.Controls.Add(dateButton);
        composer.Controls.Add(field);
        composer.Controls.Add(new Panel { Width = 8, Dock = DockStyle.Right });
        composer.Controls.Add(submit);

        footer = new Panel { Dock = DockStyle.Bottom, Height = buttonHeight + 7,
            Padding = new Padding(16, 6, 12, 1), BackColor = SurfaceColor };
        footer.Paint += PaintProgress;
        status = new GlassLabel { Dock = DockStyle.Fill, Font = PanelTypography.Caption, ForeColor = Color.FromArgb(203, 219, 222),
            TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        edit = ActionButton("TodoEdit", "编辑", buttonWidth);
        remove = ActionButton("TodoDelete", "删除", buttonWidth);
        edit.Font = remove.Font = PanelTypography.Caption;
        remove.ForeColor = Color.FromArgb(241, 200, 191);
        footer.Controls.Add(status);
        footer.Controls.Add(edit);
        footer.Controls.Add(new Panel { Width = 6, Dock = DockStyle.Right });
        footer.Controls.Add(remove);

        var listArea = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 0, 16, 0) };
        rowSize = new ImageList { ImageSize = new Size(1, Math.Max(30, Font.Height + 12)) };
        list = new DueListView { Name = "TodoList", AccessibleName = "待办列表", Dock = DockStyle.Fill,
            View = View.Details, HeaderStyle = ColumnHeaderStyle.None, BorderStyle = BorderStyle.None,
            CheckBoxes = true, FullRowSelect = true, MultiSelect = false, HideSelection = false,
            UseCompatibleStateImageBehavior = false, SmallImageList = rowSize, ShowItemToolTips = true,
            BackColor = SurfaceColor, ForeColor = TextColor };
        var textColumn = list.Columns.Add("待办内容");
        list.ClientSizeChanged += (s, e) => textColumn.Width = Math.Max(1, list.ClientSize.Width - 2);
        empty = new TodoEmptyLabel { Dock = DockStyle.Fill, Text = "还没有待办事项", BackColor = SurfaceColor,
            ForeColor = Color.FromArgb(199, 203, 214), TextAlign = ContentAlignment.MiddleCenter };
        empty.Click += (s, e) => input.Focus();
        listArea.Controls.Add(list);
        listArea.Controls.Add(empty);
        empty.BringToFront();
        ContentArea.Controls.Add(listArea);
        ContentArea.Controls.Add(footer);
        ContentArea.Controls.Add(composer);

        var fontSizes = new ToolStripMenuItem("字体大小") { Name = "FontSize" };
        string[] fontLabels = { "标准", "较大", "大", "特大" };
        for (int i = 0; i < fontLabels.Length; i++)
        {
            int step = i;
            var choice = new ToolStripMenuItem(fontLabels[i]);
            choice.Click += (s, e) => SetFontStep(step);
            fontSizes.DropDownItems.Add(choice);
        }
        fontSizes.DropDownOpening += (s, e) =>
        {
            for (int i = 0; i < fontSizes.DropDownItems.Count; i++)
                ((ToolStripMenuItem)fontSizes.DropDownItems[i]).Checked = i == fontStep;
        };
        PanelMenu.Items.Add(fontSizes);
        retry = PanelMenu.Items.Add("重新读取待办", null, (s, e) => LoadEntries());
        PanelMenu.Items.Add("隐藏待办窗口", null, (s, e) => HidePanel());
        submit.Click += (s, e) => SubmitEntry();
        edit.Click += (s, e) => { if (editing == null) EditSelected(); else FinishEditing(); };
        remove.Click += (s, e) => DeleteSelected();
        input.TextChanged += (s, e) => UpdateActions();
        input.KeyDown += (s, e) =>
        {
            if (input.Composing) return;
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SubmitEntry(); }
            if (e.KeyCode == Keys.Escape && editing != null) { e.SuppressKeyPress = true; FinishEditing(); }
        };
        list.SelectedIndexChanged += (s, e) => UpdateActions();
        list.ItemCheck += OnItemCheck;
        list.KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.F2) { e.SuppressKeyPress = true; EditSelected(); }
            if (e.KeyCode == Keys.Delete) { e.SuppressKeyPress = true; DeleteSelected(); }
        };
        Disposed += (s, e) =>
        {
            dateMenu.Dispose();
            if (ownedFont != null) ownedFont.Dispose();
            completedFont.Dispose();
            rowSize.Dispose();
        };
        ApplyFontStep(0);
        RestoreLayout();
        LoadEntries();
    }

    protected override void ReadPanelSettings(XElement settings)
    {
        int step = (int?)settings.Attribute("fontStep") ?? 0;
        if (step < 0 || step >= FontSteps.Length) step = 0;
        ApplyFontStep(step);
    }

    protected override void WritePanelSettings(XElement settings)
    {
        settings.SetAttributeValue("fontStep", fontStep);
    }

    internal void SetFontStep(int step)
    {
        if (step < 0 || step >= FontSteps.Length || step == fontStep) return;
        ApplyFontStep(step);
        Save();
    }

    void ApplyFontStep(int step)
    {
        fontStep = step;
        Font use = step == 0 ? PanelTypography.Body : PanelTypography.Sized(FontSteps[step]);
        Font previousOwned = ownedFont;
        Font previousDone = completedFont;
        ownedFont = step == 0 ? null : use;
        completedFont = new Font(use, FontStyle.Strikeout);
        list.Font = input.Font = empty.Font = status.Font = edit.Font = remove.Font = submit.Font = dateButton.Font = use;
        if (dateButton.ContextMenuStrip != null) dateButton.ContextMenuStrip.Font = use;
        list.HeadingFont = use;
        int buttonHeight = Math.Max(32, use.Height + 10);
        composer.Height = buttonHeight + 20;
        footer.Height = buttonHeight + 7;
        int buttonWidth = Math.Max(52, TextRenderer.MeasureText("保存", use).Width + 12);
        edit.Width = remove.Width = buttonWidth;
        var rows = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(1, Math.Max(30, use.Height + 12)) };
        list.SmallImageList = rows;
        ImageList previousRows = rowSize;
        rowSize = rows;
        if (previousRows != null) previousRows.Dispose();
        list.SetHeadingPadding(Math.Max(2, (use.Height - 14) / 2));
        foreach (ListViewItem row in list.Items) StyleRow(row, row.Checked);
        if (input.Parent != null)
            input.SetBounds(0, Math.Max(0, (input.Parent.Height - input.PreferredHeight) / 2),
                Math.Max(1, input.Parent.Width), input.PreferredHeight);
        FitDateButton();
        UpdateActions();
        if (previousOwned != null && previousOwned != use) previousOwned.Dispose();
        if (previousDone != null) previousDone.Dispose();
        list.Invalidate();
        input.Invalidate();
    }

    static GlassButton ActionButton(string name, string text, int width, GlassButtonStyle style = GlassButtonStyle.Text)
    {
        var button = new GlassButton { Name = name, Text = text, Width = width, Dock = DockStyle.Right,
            ButtonStyle = style, Cursor = Cursors.Hand,
            ForeColor = TextColor, BackColor = ButtonColor, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false };
        button.FlatAppearance.BorderSize = 0;
        return button;
    }

    public void OpenForInput()
    {
        if (!ready) LoadEntries();
        RevealPanel();
        input.Focus();
    }

    void SetDue(DateTime? date)
    {
        selectedDue = date;
        dateButton.Text = date.HasValue ? date.Value.ToString("MM/dd", CultureInfo.InvariantCulture) : "日期";
        FitDateButton();
        dateButton.AccessibleName = date.HasValue ? "截止日期 " + DateHeading(date) : "设置截止日期";
        Hints.SetToolTip(dateButton, dateButton.AccessibleName);
    }

    void FitDateButton()
    {
        dateButton.CompactCalendar = ContentArea.ClientSize.Width < 350;
        int textWidth = TextRenderer.MeasureText(dateButton.Text, dateButton.Font, Size.Empty, TextFormatFlags.NoPadding).Width;
        dateButton.Width = dateButton.CompactCalendar ? (selectedDue.HasValue ? textWidth + 14 : 32) : textWidth + 36;
    }

    static string DateHeading(DateTime? date)
    {
        return date.HasValue ? date.Value.ToString("yyyy年M月d日", CultureInfo.InvariantCulture) : "无截止日期";
    }

    ListViewGroup GroupFor(DateTime? date)
    {
        int index = 0;
        foreach (ListViewGroup group in list.Groups)
        {
            var other = (DateTime?)group.Tag;
            if (other == date) return group;
            if (date.HasValue && (!other.HasValue || date.Value < other.Value)) break;
            index++;
        }
        var added = new ListViewGroup(DateHeading(date)) { Tag = date };
        list.Groups.Insert(index, added);
        return added;
    }

    void LoadEntries()
    {
        try
        {
            // Only a missing file means a new list. A read error must not replace someone's tasks.
            XElement saved;
            try { saved = XElement.Load(dataFile); }
            catch (FileNotFoundException) { saved = new XElement("todos"); }
            if (saved.Name != "todos") throw new InvalidDataException("待办文件格式不正确。");
            entries = saved.Elements("task").Select(task =>
                new Entry(task.Value, (bool?)task.Attribute("done") ?? false,
                    task.Attribute("due") == null ? (DateTime?)null : DateTime.ParseExact(
                        (string)task.Attribute("due"), "yyyy-MM-dd", CultureInfo.InvariantCulture))).ToList();
            ready = true;
            empty.Text = "还没有待办事项";
            Hints.SetToolTip(empty, "");
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is UnauthorizedAccessException || ex is FormatException
                || ex is System.Xml.XmlException || ex is InvalidDataException)) throw;
            ready = false;
            empty.Text = "无法读取待办，请在 ⋯ 菜单中重新读取";
            Hints.SetToolTip(empty, ex.Message);
        }
        retry.Visible = !ready;
        input.Enabled = ready;
        dateButton.Enabled = ready;
        fillingList = true;
        list.BeginUpdate();
        try
        {
            list.Items.Clear();
            list.Groups.Clear();
            foreach (Entry entry in entries) list.Items.Add(CreateRow(entry));
        }
        finally { list.EndUpdate(); fillingList = false; }
        UpdateCount();
        UpdateActions();
    }

    ListViewItem CreateRow(Entry entry)
    {
        var row = new ListViewItem(entry.Text, GroupFor(entry.Due)) { Checked = entry.Done, ToolTipText = entry.Text };
        StyleRow(row, entry.Done);
        return row;
    }

    void StyleRow(ListViewItem row, bool done)
    {
        row.Font = done ? completedFont : list.Font;
        row.ForeColor = PickTextColor(done ? Color.FromArgb(174, 181, 195) : TextColor);
    }

    protected override void ApplyFontColor()
    {
        base.ApplyFontColor();
        input.ForeColor = list.ForeColor = PickTextColor(TextColor);
        input.PlaceholderColor = list.DateTextColor = PickTextColor(Color.Empty);
        status.ForeColor = PickTextColor(Color.FromArgb(203, 219, 222));
        empty.ForeColor = PickTextColor(Color.FromArgb(199, 203, 214));
        submit.ForeColor = dateButton.ForeColor = edit.ForeColor = PickTextColor(TextColor);
        remove.ForeColor = PickTextColor(Color.FromArgb(241, 200, 191));
        foreach (ListViewItem row in list.Items) StyleRow(row, row.Checked);
        list.Invalidate();
        input.Invalidate();
    }

    void UpdateActions()
    {
        submit.Enabled = ready && !String.IsNullOrWhiteSpace(input.Text);
        bool selected = list.SelectedItems.Count == 1;
        edit.Enabled = ready && (selected || editing != null);
        remove.Enabled = ready && selected && editing == null;
        string action = editing == null ? "+" : "保存";
        if (submit.Text != action)
        {
            submit.Text = action;
            submit.Width = editing == null ? Math.Max(32, submit.Font.Height + 10) : edit.Width;
            submit.AccessibleName = editing == null ? "添加待办" : "保存待办";
            Hints.SetToolTip(submit, submit.AccessibleName);
        }
        edit.Text = editing == null ? "编辑" : "取消";
    }

    void UpdateCount()
    {
        int pending = entries.Count(entry => !entry.Done);
        status.Text = pending == 0 ? "全部完成" : String.Format("剩余 {0} 项", pending);
        bool hasEntries = ready && entries.Count != 0;
        list.Visible = footer.Visible = hasEntries;
        empty.Visible = !hasEntries;
        footer.Invalidate();
    }

    void PaintProgress(object sender, PaintEventArgs e)
    {
        int width = footer.Width - 32;
        if (width < 1 || entries.Count == 0) return;
        var band = new Rectangle(16, 1, width, 2);
        GlassMaterial.PaintLayer(e.Graphics, band, g =>
        {
            if (!CompositedSurface) g.Clear(footer.BackColor);
            using (var track = new SolidBrush(Color.FromArgb(64, 188, 211, 216)))
            using (var fill = new SolidBrush(Color.FromArgb(185, 164, 217, 206)))
            {
                g.FillRectangle(track, 0, 0, width, 1);
                g.FillRectangle(fill, 0, 0, width * (entries.Count(t => t.Done) / (float)entries.Count), 2);
            }
        });
    }

    // Persist first so a failed write never leaves a checkbox or edited row claiming success.
    bool SaveChange(int index, Entry replacement)
    {
        var next = new List<Entry>(entries);
        if (replacement == null) next.RemoveAt(index);
        else if (index == next.Count) next.Add(replacement);
        else next[index] = replacement;
        try
        {
            WriteXml(dataFile, new XElement("todos", next.Select(entry =>
                new XElement("task", new XAttribute("done", entry.Done), entry.Due.HasValue
                    ? new XAttribute("due", entry.Due.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) : null, entry.Text))));
        }
        catch (Exception ex)
        {
            if (!(ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException
                || ex is System.Xml.XmlException)) throw;
            MessageBox.Show(this, ex.Message, "无法保存待办事项", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        entries = next;
        return true;
    }

    void SubmitEntry()
    {
        string text = input.Text.Trim();
        if (!ready || text.Length == 0) return;
        int index = editing == null ? entries.Count : editing.Index;
        var entry = new Entry(text, editing != null && entries[index].Done, selectedDue);
        if (!SaveChange(index, entry)) return;
        ListViewItem row;
        if (editing == null)
        {
            row = list.Items.Add(CreateRow(entry));
            input.Clear();
            SetDue(null);
        }
        else
        {
            row = editing;
            row.Text = row.ToolTipText = entry.Text;
            var previous = row.Group;
            row.Group = GroupFor(entry.Due);
            if (previous.Items.Count == 0) list.Groups.Remove(previous);
            FinishEditing();
        }
        UpdateCount();
        row.Selected = true;
        row.EnsureVisible();
        input.Focus();
    }

    void EditSelected()
    {
        if (!ready || editing != null || list.SelectedItems.Count != 1) return;
        editing = list.SelectedItems[0];
        draftBeforeEdit = input.Text;
        draftDueBeforeEdit = selectedDue;
        SetDue(entries[editing.Index].Due);
        input.Text = editing.Text;
        input.Focus();
        input.SelectAll();
        UpdateActions();
    }

    void FinishEditing()
    {
        editing = null;
        input.Text = draftBeforeEdit;
        SetDue(draftDueBeforeEdit);
        draftBeforeEdit = "";
        draftDueBeforeEdit = null;
        UpdateActions();
        input.Focus();
    }

    void DeleteSelected()
    {
        if (!ready || editing != null || list.SelectedItems.Count != 1) return;
        var row = list.SelectedItems[0];
        int index = row.Index;
        if (!SaveChange(index, null)) return;
        var previous = row.Group;
        row.Group = null;
        list.Items.RemoveAt(index);
        if (previous.Items.Count == 0) list.Groups.Remove(previous);
        UpdateCount();
        UpdateActions();
    }

    void OnItemCheck(object sender, ItemCheckEventArgs e)
    {
        if (fillingList || e.NewValue == e.CurrentValue || e.Index < 0 || e.Index >= entries.Count) return;
        bool done = e.NewValue == CheckState.Checked;
        if (entries[e.Index].Done == done) return;
        if (!ready || !SaveChange(e.Index, new Entry(entries[e.Index].Text, done, entries[e.Index].Due)))
        {
            e.NewValue = e.CurrentValue;
            return;
        }
        StyleRow(list.Items[e.Index], done);
        UpdateCount();
    }
}

// WinForms exposes groups for layout and accessibility but has no group-header paint event.
sealed class DueListView : IconListView
{
    internal Color DateTextColor { get; set; }
    internal Font HeadingFont { get; set; }
    int headingPadding;

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct GroupMetrics
    {
        public int Size, Mask, Left, Top, Right, Bottom;
        public uint LeftColor, TopColor, RightColor, BottomColor, HeaderColor, FooterColor;
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    static extern IntPtr SetGroupMetrics(IntPtr window, int message, IntPtr wParam, ref GroupMetrics metrics);

    internal void SetHeadingPadding(int padding)
    {
        headingPadding = Math.Max(0, padding);
        if (IsHandleCreated) ApplyHeadingPadding();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyHeadingPadding();
    }

    void ApplyHeadingPadding()
    {
        if (headingPadding <= 0 || !IsHandleCreated) return;
        var metrics = new GroupMetrics { Size = Marshal.SizeOf(typeof(GroupMetrics)), Mask = 1,
            Top = headingPadding, Bottom = headingPadding };
        SetGroupMetrics(Handle, 0x109B, IntPtr.Zero, ref metrics); // LVM_SETGROUPMETRICS
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Notification { public IntPtr Window, Id; public int Code; }
    [StructLayout(LayoutKind.Sequential)]
    struct CustomDraw
    {
        public Notification Header;
        public int Stage;
        public IntPtr DC;
        public int Left, Top, Right, Bottom;
        public IntPtr Item;
        public int State;
        public IntPtr Data;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ListDraw { public CustomDraw Draw; public int TextColor, BackColor, SubItem, ItemType; }
    [StructLayout(LayoutKind.Sequential)]
    struct GroupRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct GroupInfo
    {
        public int Size, Mask;
        public IntPtr Header;
        public int HeaderLength;
        public IntPtr Footer;
        public int FooterLength, GroupId, StateMask, State, Align;
    }
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    static extern IntPtr GetGroupInfo(IntPtr window, int message, IntPtr group, ref GroupInfo info);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    static extern IntPtr GetGroupRect(IntPtr window, int message, IntPtr group, ref GroupRect rect);

    protected override void WndProc(ref Message m)
    {
        const int reflectedNotify = 0x204E, customDraw = -12, prepaint = 1, postpaint = 2, groupItem = 1;
        if (m.Msg == reflectedNotify && m.LParam != IntPtr.Zero &&
            ((Notification)Marshal.PtrToStructure(m.LParam, typeof(Notification))).Code == customDraw)
        {
            var item = (ListDraw)Marshal.PtrToStructure(m.LParam, typeof(ListDraw));
            if (item.ItemType == groupItem)
            {
                base.WndProc(ref m);
                if (item.Draw.Stage == prepaint) m.Result = new IntPtr(m.Result.ToInt32() | 0x10); // CDRF_NOTIFYPOSTPAINT
                else if (item.Draw.Stage == postpaint) PaintHeading(item.Draw);
                return;
            }
        }
        base.WndProc(ref m);
    }

    void PaintHeading(CustomDraw draw)
    {
        var rect = new GroupRect { Top = 1 }; // LVGGR_HEADER
        if (GetGroupRect(Handle, 0x1062, draw.Item, ref rect) == IntPtr.Zero) return;
        var band = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
        if (band.Width < 1 || band.Height < 1 || !ClientRectangle.IntersectsWith(band)) return;
        var info = new GroupInfo { Size = Marshal.SizeOf(typeof(GroupInfo)), Mask = 1, HeaderLength = 64 };
        IntPtr buffer = Marshal.AllocHGlobal(info.HeaderLength * sizeof(char));
        string title;
        try
        {
            info.Header = buffer;
            if (GetGroupInfo(Handle, 0x1095, draw.Item, ref info) == new IntPtr(-1)) return; // LVM_GETGROUPINFO
            title = Marshal.PtrToStringUni(info.Header);
        }
        finally { Marshal.FreeHGlobal(buffer); }
        if (String.IsNullOrEmpty(title)) return;
        DateTime day;
        bool dated = DateTime.TryParseExact(title, "yyyy年M月d日", CultureInfo.InvariantCulture, DateTimeStyles.None, out day);
        string caption = dated ? day.ToString("M月d日", CultureInfo.InvariantCulture) : title;
        string detail = dated ? day.ToString(day.Year == DateTime.Today.Year ? "ddd" : "yyyy  ·  ddd",
            CultureInfo.GetCultureInfo("zh-CN")) : "";
        using (var canvas = Graphics.FromHdc(draw.DC))
            GlassMaterial.PaintLayer(canvas, band, g =>
            {
                if (!GlassBackground) g.Clear(BackColor);
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                using (var format = new StringFormat(StringFormat.GenericTypographic) {
                    LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap,
                    Trimming = StringTrimming.EllipsisCharacter })
                using (var ink = new SolidBrush(SystemInformation.HighContrast ? ForeColor :
                    !DateTextColor.IsEmpty ? DateTextColor :
                    dated ? Color.FromArgb(188, 226, 217) : Color.FromArgb(200, 211, 219)))
                using (var secondary = new SolidBrush(SystemInformation.HighContrast ? ForeColor :
                    DateTextColor.IsEmpty ? Color.FromArgb(194, 207, 218) : DateTextColor))
                using (var line = new Pen(Color.FromArgb(60, 200, 215, 222)))
                {
                    var font = HeadingFont ?? PanelTypography.Caption;
                    float right = band.Width - 3;
                    if (dated)
                    {
                        float width = (float)Math.Ceiling(g.MeasureString(detail, font, Int32.MaxValue, format).Width) + 2;
                        right -= width;
                        g.DrawString(detail, font, secondary, new RectangleF(right, 0, width, band.Height), format);
                        right -= 10;
                    }
                    var text = new RectangleF(11, 0, Math.Max(1, right - 11), band.Height);
                    using (var marker = GlassMaterial.Rounded(new RectangleF(2, band.Height / 2f - 5, 3, 10), 1.5f))
                        g.FillPath(ink, marker);
                    g.DrawString(caption, font, ink, text, format);
                    float start = 21 + g.MeasureString(caption, font, Int32.MaxValue, format).Width;
                    if (start < right) g.DrawLine(line, start, band.Height / 2, right, band.Height / 2);
                }
            });
    }
}

sealed class TodoEmptyLabel : Label
{
    protected override void OnPaint(PaintEventArgs e)
    {
        var panel = FindForm() as DesktopPanel;
        if (panel == null || Width < 1 || Height < 1) return;
        bool showMark = Height >= Font.Height + 52 && Text == "还没有待办事项";
        int height = Math.Min(Height, showMark ? Font.Height + 52 : Font.Height * 3);
        var band = new Rectangle(0, (Height - height) / 2, Width, height);
        GlassMaterial.PaintLayer(e.Graphics, band, g =>
        {
            if (!panel.CompositedSurface) g.Clear(BackColor);
            if (showMark)
            {
                float x = Width / 2f - 14;
                using (var outline = GlassMaterial.Rounded(new RectangleF(x, 3, 28, 30), 6))
                using (var pen = new Pen(Color.FromArgb(195, 195, 225, 219), 1.6f) {
                    StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    g.DrawPath(pen, outline);
                    g.DrawLines(pen, new[] { new PointF(x+5,13), new PointF(x+7,15), new PointF(x+11,10) });
                    g.DrawLine(pen, x+15, 13, x+22, 13);
                    g.DrawEllipse(pen, x+5, 20, 5, 5);
                    g.DrawLine(pen, x+15, 22, x+22, 22);
                }
            }
            int top = showMark ? 39 : 0;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using (var ink = new SolidBrush(ForeColor))
            using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(Text, Font, ink, new RectangleF(4, top, Math.Max(1, Width - 8), height - top), format);
        });
    }
}
