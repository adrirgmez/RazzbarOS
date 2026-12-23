using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

// Colours, sizes and shapes shared by every part of the window. home/theme.css holds the same palette for the pages.
static class Ui
{
    public static readonly Color
        Back = Color.FromArgb(0x12, 0x0f, 0x1a), Surface = Color.FromArgb(0x21, 0x1b, 0x33), Raised = Color.FromArgb(0x2d, 0x25, 0x45),
        Hover = Color.FromArgb(0x3a, 0x30, 0x59), Border = Color.FromArgb(0x45, 0x39, 0x69), Accent = Color.FromArgb(0xc1, 0x3c, 0xff),
        Text = Color.FromArgb(0xf1, 0xed, 0xfa), Dim = Color.FromArgb(0xa9, 0xa0, 0xc4), Green = Color.FromArgb(0x06, 0xd6, 0xa0), Red = Color.FromArgb(0xe8, 0x3a, 0x5f);

    // Glyphs of "Segoe MDL2 Assets", the icon font included in Windows 10 and 11.
    public const string GoBack = "\uE72B", GoForward = "\uE72A", Refresh = "\uE72C", Cancel = "\uE711", House = "\uE80F", Key = "\uE8D7", Clock = "\uE81C",
        Arrow = "\uE896", Shield = "\uEA18", Plus = "\uE710", Close = "\uE8BB", Minimize = "\uE921", Maximize = "\uE922", Restore = "\uE923",
        Chevron = "\uE70D", Lock = "\uE72E", Globe = "\uE774", Warning = "\uE7BA", Search = "\uE721", Block = "\uF140", Check = "\uE73E";

#if DEBUG
    static readonly float TestScale = float.TryParse(Environment.GetEnvironmentVariable("RAZZBAROS_SCALE"), out var f) ? f / 100 : 0; // other screen scales
#else
    const float TestScale = 0;
#endif
    // Pixels at 100 % → pixels on the screen the control is on.
    public static int S(this Control c, float px) => (int)Math.Round(px * (TestScale > 0 ? TestScale : c.DeviceDpi / 96f));

    static readonly Dictionary<(string, int, bool), Font> fonts = new();
    public static Font Font(this Control c, float px, string family = "Segoe UI", bool bold = false)
    {
        var key = (family, c.S(px), bold);
        if (!fonts.TryGetValue(key, out var font))
            fonts[key] = font = new Font(family, key.Item2, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        return font;
    }

    public static GraphicsPath Round(RectangleF r, float radius, bool topOnly = false)
    {
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        if (topOnly) { p.AddLine(r.Right, r.Bottom, r.X, r.Bottom); }
        else { p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); }
        p.CloseFigure();
        return p;
    }

    public static void Fill(Graphics g, RectangleF r, float radius, Color color, bool topOnly = false)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Round(r, radius, topOnly);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    public static void Icon(Graphics g, Control c, string glyph, Rectangle r, Color color, float px = 14)
    {
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var brush = new SolidBrush(color);
        using var center = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(glyph, c.Font(px, "Segoe MDL2 Assets"), brush, r, center);
    }
}

// Round toolbar button with an icon, or a pill with text.
class FlatButton : Button
{
    public string Glyph;
    public Color Fill = Color.Transparent, Ink = Ui.Text;
    public float GlyphSize = 14;
    bool hover, down;

    public FlatButton(string glyph, string name, Action onClick)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Glyph = glyph;
        AccessibleName = name;
        if (onClick != null) Click += (_, _) => onClick();
    }

    public void Set(string glyph, Color ink)
    {
        if (Glyph == glyph && Ink == ink) return;
        (Glyph, Ink) = (glyph, ink);
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = down = false; base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent.BackColor);
        var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        var fill = !Enabled || !hover ? Fill : Fill.A == 0 ? (down ? Ui.Border : Ui.Hover) : ControlPaint.Light(Fill, down ? 0.1f : 0.3f);
        if (fill.A > 0) Ui.Fill(g, r, this.S(8), fill);
        if (Focused && ShowFocusCues)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(Ui.Accent, this.S(1.5f));
            using var path = Ui.Round(RectangleF.Inflate(r, -1, -1), this.S(8));
            g.DrawPath(pen, path);
        }
        var ink = Enabled ? Ink : Ui.Dim;
        if (Glyph != null) Ui.Icon(g, this, Glyph, ClientRectangle, ink, GlyphSize);
        else TextRenderer.DrawText(g, Text, this.Font(13, bold: Fill.A > 0), ClientRectangle, ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
}

// Pill with the address inside; the icon tells whether the connection is encrypted.
class AddressBar : Control
{
    public readonly TextBox Box = new() { BorderStyle = BorderStyle.None, BackColor = Ui.Raised, ForeColor = Ui.Text, AccessibleName = "Dirección o búsqueda", PlaceholderText = "Busca en Google o escribe una dirección" };
    string glyph = Ui.Search;
    Color ink = Ui.Dim;

    public AddressBar()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.IBeam;
        Controls.Add(Box);
        Box.GotFocus += (_, _) => { Invalidate(); BeginInvoke(Box.SelectAll); };
        Box.LostFocus += (_, _) => Invalidate();
        Click += (_, _) => Box.Focus();
    }

    // safe: the page did open; an address that failed must not show a lock.
    public void Show(string url, bool safe = true)
    {
        Box.Text = url;
        Box.Select(0, 0);
        (glyph, ink) = url == "" ? (Ui.Search, Ui.Dim) : safe && url.StartsWith("https:") ? (Ui.Lock, Ui.Dim) : url.StartsWith("http") ? (Ui.Warning, Color.Orange) : (Ui.Globe, Ui.Dim);
        Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        Box.Font = this.Font(14);
        Box.SetBounds(this.S(38), (Height - Box.PreferredHeight) / 2, Math.Max(0, Width - this.S(54)), Box.PreferredHeight);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent.BackColor);
        var r = new RectangleF(0.75f, 0.75f, Width - 1.5f, Height - 1.5f);
        Ui.Fill(g, r, Height / 2f, Ui.Raised);
        if (Box.Focused)
        {
            using var pen = new Pen(Ui.Accent, 1.5f);
            using var path = Ui.Round(r, Height / 2f);
            g.DrawPath(pen, path);
        }
        Ui.Icon(g, this, glyph, new Rectangle(this.S(8), 0, this.S(28), Height), ink, 13);
    }
}

// Small notice over the page, top right: new version, permissions.
class Notice : Control
{
    readonly Label text = new() { ForeColor = Ui.Text, BackColor = Ui.Surface, UseMnemonic = false };
    readonly FlatButton[] buttons;

    public Notice(string message, params FlatButton[] buttons)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Ui.Surface;
        AccessibleRole = AccessibleRole.Alert;
        this.buttons = buttons;
        buttons[0].Fill = Ui.Accent;
        buttons[0].Ink = Color.White;
        foreach (var b in buttons[1..]) b.Fill = Ui.Raised;
        Controls.Add(text);
        Controls.AddRange(buttons);
        Message = message;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Message { get => text.Text; set { text.Text = AccessibleName = value; Parent?.PerformLayout(); } }

    // For questions where we don't push either answer.
    public void Neutral() { foreach (var b in buttons) (b.Fill, b.Ink) = (Ui.Raised, Ui.Text); }

    // Sets its own size; the browser places it.
    public void Fit()
    {
        int pad = this.S(16), width = this.S(350), gap = this.S(8), high = this.S(34);
        text.Font = this.Font(13.5f);
        int h = TextRenderer.MeasureText(text.Text, text.Font, new Size(width - pad * 2, 0), TextFormatFlags.WordBreak).Height + this.S(4);
        text.SetBounds(pad, pad, width - pad * 2, h);
        int w = (width - pad * 2 - gap * (buttons.Length - 1)) / buttons.Length, x = pad;
        foreach (var b in buttons) { b.SetBounds(x, pad + h + this.S(12), w, high); x += w + gap; }
        Size = new Size(width, pad * 2 + h + this.S(12) + high);
        using var shape = Ui.Round(new RectangleF(0, 0, Width, Height), this.S(12));
        var old = Region;
        Region = new Region(shape);
        old?.Dispose();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Ui.Surface);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(Ui.Border, 2);
        using var path = Ui.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), this.S(12));
        e.Graphics.DrawPath(pen, path);
    }
}

// Dark menus, used for the page's right click and the tab list.
class MenuLook : ToolStripProfessionalRenderer
{
    class Palette : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Ui.Surface;
        public override Color ImageMarginGradientBegin => Ui.Surface;
        public override Color ImageMarginGradientMiddle => Ui.Surface;
        public override Color ImageMarginGradientEnd => Ui.Surface;
        public override Color MenuBorder => Ui.Border;
    }

    public MenuLook() : base(new Palette()) { }

    public static ContextMenuStrip NewMenu() => new() { Renderer = new MenuLook(), ForeColor = Ui.Text, BackColor = Ui.Surface, ShowImageMargin = true };

    public static ToolStripMenuItem Item(Control owner, string label, Action onClick) =>
        new(label, null, onClick == null ? null : (_, _) => onClick()) { ForeColor = Ui.Text, Font = owner.Font(13), Padding = new Padding(0, owner.S(4), 0, owner.S(4)) };

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        Ui.Fill(e.Graphics, new RectangleF(4, 1, e.Item.Width - 8, e.Item.Height - 2), 6, Ui.Hover);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? Ui.Text : Color.FromArgb(0x6f, 0x67, 0x88);
        base.OnRenderItemText(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e) => Ui.Icon(e.Graphics, e.ToolStrip, Ui.Check, e.ImageRectangle, Ui.Accent, 12);
    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { e.ArrowColor = Ui.Dim; base.OnRenderArrow(e); }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Pen(Ui.Border);
        e.Graphics.DrawLine(pen, 10, e.Item.Height / 2, e.Item.Width - 10, e.Item.Height / 2);
    }
}
