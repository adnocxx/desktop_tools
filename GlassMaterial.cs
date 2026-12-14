using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

static class GlassMaterial
{
    [StructLayout(LayoutKind.Sequential)]
    struct Margins { public int Left, Right, Top, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct AccentPolicy { public int State, Flags; public uint Tint; public int Animation; }
    [StructLayout(LayoutKind.Sequential)]
    struct AttributeData { public int Attribute; public IntPtr Data; public UIntPtr Size; }
    [StructLayout(LayoutKind.Sequential)]
    struct BitmapHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitsPerPixel;
        public uint Compression, ImageSize;
        public int PixelsPerMeterX, PixelsPerMeterY;
        public uint ColorsUsed, ImportantColors;
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmIsCompositionEnabled(out bool enabled);
    [DllImport("dwmapi.dll")]
    static extern int DwmExtendFrameIntoClientArea(IntPtr window, ref Margins margins);
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    [DllImport("user32.dll", ExactSpelling = true)]
    static extern bool SetWindowCompositionAttribute(IntPtr window, ref AttributeData data);
    [DllImport("gdi32.dll")]
    static extern int SetDIBitsToDevice(IntPtr dc, int x, int y, uint width, uint height,
        int srcX, int srcY, uint start, uint lines, IntPtr bits, ref BitmapHeader header, uint usage);

    public static bool TransparencyAllowed()
    {
        return !SystemInformation.HighContrast && !Equals(Registry.GetValue(
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "EnableTransparency", 1), 0);
    }

    static bool SetAccent(IntPtr window, int state, uint tint)
    {
        // WCA_ACCENT_POLICY uses an ABGR tint. Only use the optional entry point if available.
        // Transparent gradients otherwise start with the system accent until the tint changes.
        const int useGradientColor = 2;
        var policy = new AccentPolicy { State = state, Flags = state == 2 ? useGradientColor : 0, Tint = tint };
        int size = Marshal.SizeOf(typeof(AccentPolicy));
        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(policy, buffer, false);
            var data = new AttributeData { Attribute = 19, Data = buffer, Size = (UIntPtr)(uint)size };
            return SetWindowCompositionAttribute(window, ref data);
        }
        catch (EntryPointNotFoundException) { return false; }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    static int SetDwmValue(IntPtr window, int attribute, int value)
    {
        return DwmSetWindowAttribute(window, attribute, ref value, sizeof(int));
    }

    public static bool SetTint(IntPtr window, bool blur, int opacity)
    {
        uint alpha = (uint)((opacity * 255 + 50) / 100);
        uint color = blur ? 0x00513C29u : 0x00271D19u;
        return SetAccent(window, blur ? 4 : 2, alpha << 24 | color);
    }

    public static bool Enable(IntPtr window, bool blur, int opacity)
    {
        bool composed;
        if (DwmIsCompositionEnabled(out composed) < 0 || !composed) return false;
        // The acrylic surface must share the compositor's actual window silhouette.
        // Older compositors use the rounded translucent fallback instead.
        if (SetDwmValue(window, 33, 2) < 0) return false; // DWMWCP_ROUND
        SetDwmValue(window, 34, 0x00685C51); // Same slate border for active and inactive panels (COLORREF).
        var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        if (DwmExtendFrameIntoClientArea(window, ref margins) < 0) return false;
        SetDwmValue(window, 20, 1); // DWMWA_USE_IMMERSIVE_DARK_MODE
        // Desktop widgets spend most of their time inactive. This acrylic policy keeps sampling
        // the windows behind them even after focus moves, entirely in the Windows compositor.
        if (SetTint(window, blur, opacity)) return true;
        // System transient backdrops can change tint on activation. Use the fixed translucent fallback.
        Disable(window);
        return false;
    }

    public static void Disable(IntPtr window)
    {
        SetAccent(window, 0, 0);
        SetDwmValue(window, 38, 1); // DWMSBT_NONE
        SetDwmValue(window, 34, -2); // DWMWA_COLOR_NONE; the fallback uses its own window region.
        var margins = new Margins();
        DwmExtendFrameIntoClientArea(window, ref margins);
    }

    public static GraphicsPath Rounded(RectangleF bounds, float radius)
    {
        float d = Math.Max(1, Math.Min(2 * radius, Math.Min(bounds.Width, bounds.Height)));
        var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    // A regular opaque GDI button leaves a black rectangle on an extended DWM frame.
    // Copy the premultiplied pixels intact so the backdrop remains visible through the lens.
    public static void PaintLayer(Graphics target, Size size, Action<Graphics> paint)
    {
        PaintLayer(target, new Rectangle(Point.Empty, size), paint);
    }

    public static void PaintLayer(Graphics target, Rectangle destination, Action<Graphics> paint)
    {
        Size size = destination.Size;
        if (size.Width < 1 || size.Height < 1) return;
        using (var pixels = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(pixels))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                paint(g);
            }
            var bounds = new Rectangle(Point.Empty, size);
            var bits = pixels.LockBits(bounds, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            try
            {
                var info = new BitmapHeader { Size = (uint)Marshal.SizeOf(typeof(BitmapHeader)),
                    Width = size.Width, Height = -size.Height, Planes = 1, BitsPerPixel = 32 };
                IntPtr dc = target.GetHdc();
                try
                {
                    SetDIBitsToDevice(dc, destination.X, destination.Y, (uint)size.Width, (uint)size.Height, 0, 0, 0,
                        (uint)size.Height, bits.Scan0, ref info, 0);
                }
                finally { target.ReleaseHdc(dc); }
            }
            finally { pixels.UnlockBits(bits); }
        }
    }
}

sealed class GlassHeader : Panel
{
    internal bool Glass;
    internal bool Specular;

    public GlassHeader()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw |
            ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, true);
    }
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        // PaintLayer replaces the whole glass header, including transparent pixels, in one blit.
        if (!Glass) base.OnPaintBackground(e);
    }
    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        AccessibleName = Text;
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        int right = Width;
        foreach (Control button in Controls)
            if (button.Visible) right = Math.Min(right, button.Left);
        var caption = new Rectangle(14, 0, Math.Max(1, right - 19), Height);
        if (!Glass)
        {
            TextRenderer.DrawText(e.Graphics, Text, Font, caption, ForeColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            return;
        }
        GlassMaterial.PaintLayer(e.Graphics, ClientSize, g =>
        {
            PaintSurface(g);
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (var format = new StringFormat { LineAlignment = StringAlignment.Center,
                Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            using (var ink = new SolidBrush(ForeColor))
                g.DrawString(Text, Font, ink, caption, format);
        });
    }

    internal void PaintSurface(Graphics g)
    {
        if (!Glass) { g.Clear(BackColor); return; }
        if (!Specular)
        {
            using (var tint = new SolidBrush(Color.FromArgb(12, 224, 239, 250))) g.FillRectangle(tint, ClientRectangle);
            return;
        }
        using (var wash = new LinearGradientBrush(ClientRectangle, Color.FromArgb(29, 224, 241, 255),
            Color.FromArgb(5, 62, 80, 107), 90f))
            g.FillRectangle(wash, ClientRectangle);
        float x = Width * 0.25f;
        float radius = Math.Min(200, Width * 0.46f);
        using (var arc = new GraphicsPath())
        {
            arc.AddEllipse(x - radius, -34, radius * 2, 65);
            using (var shine = new PathGradientBrush(arc))
            {
                shine.CenterColor = Color.FromArgb(57, 235, 247, 255);
                shine.SurroundColors = new[] { Color.Transparent };
                g.FillPath(shine, arc);
            }
        }
        using (var divider = new LinearGradientBrush(ClientRectangle, Color.FromArgb(60, 211, 233, 249),
            Color.FromArgb(9, 229, 234, 244), 0f))
            g.FillRectangle(divider, 12, Height - 1, Width - 24, 1);
    }
}

enum HeaderGlyph { Unlocked, Locked, Collapse, Expand, More }

sealed class HeaderIconButton : Button
{
    HeaderGlyph glyph;

    internal HeaderGlyph Glyph
    {
        get { return glyph; }
        set { if (glyph != value) { glyph = value; Invalidate(); } }
    }

    public HeaderIconButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        ForeColor = Color.FromArgb(225, 233, 241);
        AccessibleRole = AccessibleRole.PushButton;
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e)
    {
        var header = Parent as GlassHeader;
        if (header == null) return;
        GlassMaterial.PaintLayer(e.Graphics, ClientSize, g =>
        {
            // Continue the header wash across the whole clickable area.
            g.TranslateTransform(-Left, -Top);
            header.PaintSurface(g);
            g.ResetTransform();
            Color ink = SystemInformation.HighContrast ? Color.White
                : Glyph == HeaderGlyph.Locked ? Color.FromArgb(240, 214, 173) : ForeColor;
            if (Focused && ShowFocusCues)
            {
                using (var ring = GlassMaterial.Rounded(Rectangle.Inflate(ClientRectangle, -3, -3), 6))
                using (var pen = new Pen(ink))
                    g.DrawPath(pen, ring);
            }
            g.TranslateTransform(Width / 2f, Height / 2f);
            float scale = Math.Min(Width, Height) / 36f;
            g.ScaleTransform(scale, scale);
            using (var pen = new Pen(ink, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var brush = new SolidBrush(ink))
            {
                switch (Glyph)
                {
                    case HeaderGlyph.Locked:
                    case HeaderGlyph.Unlocked:
                        bool open = Glyph == HeaderGlyph.Unlocked;
                        using (var shackle = new GraphicsPath())
                        {
                            shackle.AddLine(-4, 0, -4, -4);
                            shackle.AddArc(-4, -8, 8, 8, 180, 180);
                            if (!open) shackle.AddLine(4, -4, 4, 0);
                            g.DrawPath(pen, shackle);
                        }
                        using (var body = GlassMaterial.Rounded(new RectangleF(-6.5f, 0, 13, 9), 2.4f))
                            g.DrawPath(pen, body);
                        g.FillEllipse(brush, -1, 3.5f, 2, 2);
                        break;
                    case HeaderGlyph.Collapse:
                    case HeaderGlyph.Expand:
                        float dy = Glyph == HeaderGlyph.Collapse ? 2.75f : -2.75f;
                        g.DrawLines(pen, new[] { new PointF(-6, dy), new PointF(0, -dy), new PointF(6, dy) });
                        break;
                    case HeaderGlyph.More:
                        for (int i = -1; i <= 1; i++)
                            g.FillEllipse(brush, i * 5.5f - 1.5f, -1.5f, 3, 3);
                        break;
                }
            }
        });
    }
}

sealed class GlassLabel : Label
{
    internal bool Glass;
    protected override void OnPaint(PaintEventArgs e)
    {
        if (!Glass) { base.OnPaint(e); return; }
        int height = Math.Min(Height, Font.Height * 3);
        var band = new Rectangle(0, (Height - height) / 2, Width, height);
        GlassMaterial.PaintLayer(e.Graphics, band, g =>
        {
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (var format = new StringFormat { LineAlignment = StringAlignment.Center,
                Alignment = TextAlign == ContentAlignment.MiddleCenter ? StringAlignment.Center : StringAlignment.Near,
                Trimming = StringTrimming.EllipsisCharacter })
            using (var ink = new SolidBrush(ForeColor))
                g.DrawString(Text, Font, ink, new Rectangle(Point.Empty, band.Size), format);
        });
    }
}

enum GlassButtonStyle { Text, Calendar, Primary }

sealed class GlassButton : Button
{
    internal GlassButtonStyle ButtonStyle { get; set; }
    internal bool CompactCalendar { get; set; }
    internal bool Glass { get; set; }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 4 || Height < 4) return;
        GlassMaterial.PaintLayer(e.Graphics, ClientSize, g =>
        {
            if (!Glass) g.Clear(Parent == null ? BackColor : Parent.BackColor);
            bool contrast = SystemInformation.HighContrast;
            Color ink = Enabled ? ForeColor : Color.FromArgb(160, 179, 189);
            var label = new RectangleF(1, 1, Width - 2, Height - 2);
            if (ButtonStyle == GlassButtonStyle.Primary)
            {
                Color fill = Enabled ? Color.FromArgb(185, 225, 214) : Color.FromArgb(85, 155, 181, 181);
                ink = Enabled ? Color.FromArgb(25, 57, 55) : Color.FromArgb(201, 215, 218);
                if (contrast) { fill = Enabled ? SystemColors.Highlight : SystemColors.Control; ink = Enabled ? SystemColors.HighlightText : SystemColors.GrayText; }
                using (var shape = GlassMaterial.Rounded(label, 10))
                using (var brush = new SolidBrush(fill))
                    g.FillPath(brush, shape);
            }
            else if (contrast) ink = Enabled ? Color.White : SystemColors.GrayText;

            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (var pen = new Pen(ink, 1.7f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var brush = new SolidBrush(ink))
            using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center,
                FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter })
            {
                float cy = Height * .5f;
                if (ButtonStyle == GlassButtonStyle.Primary && Text == "+")
                {
                    float cx = Width * .5f, arm = Math.Min(Width, Height) * .17f;
                    g.DrawLine(pen, cx - arm, cy, cx + arm, cy);
                    g.DrawLine(pen, cx, cy - arm, cx, cy + arm);
                }
                else
                {
                    bool drawText = true;
                    if (ButtonStyle == GlassButtonStyle.Calendar)
                    {
                        float x = 9, y = cy - 6;
                        using (var divider = new Pen(Color.FromArgb(80, ink)))
                            g.DrawLine(divider, 1, cy - 7, 1, cy + 7);
                        drawText = !CompactCalendar || Text != "日期";
                        if (!CompactCalendar || !drawText)
                        {
                            using (var outline = GlassMaterial.Rounded(new RectangleF(x, y, 14, 13), 2.5f))
                                g.DrawPath(pen, outline);
                            g.DrawLine(pen, x, y + 4, x + 14, y + 4);
                            g.DrawLine(pen, x + 4, y - 2, x + 4, y + 1);
                            g.DrawLine(pen, x + 10, y - 2, x + 10, y + 1);
                        }
                        label.X = CompactCalendar ? 5 : 26;
                        label.Width = Math.Max(1, Width - label.X - 2);
                    }
                    if (drawText) g.DrawString(Text, Font, brush, label, format);
                }

                if (Focused && ShowFocusCues)
                {
                    using (var focus = GlassMaterial.Rounded(Rectangle.Inflate(ClientRectangle, -3, -3), 7))
                    using (var ring = new Pen(ink) { DashStyle = DashStyle.Dot })
                        g.DrawPath(ring, focus);
                }
            }
        });
    }
}
