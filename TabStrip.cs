using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;

// SleptUrl != null: the tab is asleep, its page was unloaded to free memory and reloads when selected.
class Tab
{
    public WebView2 View;
    public string Title = "Nueva pestaña", SleptUrl;
    public Image Icon;
    public DateTime HiddenSince = DateTime.Now;
    public Tab Opener;   // a sign-in popup talks to the page that opened it
    public bool Dark, Loading, DarkIcon, Failed;
}

// The title bar: tabs, "+", the list of all tabs and the window buttons, drawn on a single control.
class TabStrip : Control
{
    const int TabMax = 230, TabMin = 60, Buttons = 46;
    enum Part { None, Tab, Close, New, List, Minimize, Maximize, Exit }

    readonly List<Tab> tabs;
    readonly ToolTip tip = new();
    public Tab Current;
    public event Action<Tab> Picked, Closed;
    public event Action NewTab, ListTabs;
    int first;      // first tab shown when not all fit
    int fit = 1, tabWidth;
    (Part part, int index) hover, pressed;

    public TabStrip(List<Tab> tabs)
    {
        this.tabs = tabs;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        BackColor = Ui.Back;
        AccessibleName = "Pestañas";
        AccessibleRole = AccessibleRole.PageTabList;
    }

    bool Overflow => tabs.Count > fit;
    bool Maximized => FindForm().WindowState == FormWindowState.Maximized;
    int Left0 => this.S(8);
    int WindowButtons => Width - this.S(Buttons) * 3;

    // Tabs shrink so they all fit; past the minimum width the strip shows a window of them, moved with the wheel.
    public void Arrange(Tab show = null)
    {
        int free = WindowButtons - Left0 - this.S(34) * 2 - this.S(40); // "+", "▾" and some bar to drag the window by
        if (tabs.Count == 0 || free <= 0) return; // minimized
        tabWidth = Math.Clamp(free / tabs.Count, this.S(TabMin), this.S(TabMax));
        fit = Math.Max(1, free / tabWidth);
        if (show != null) { int i = tabs.IndexOf(show); first = Math.Clamp(first, i - fit + 1, i); }
        first = Math.Clamp(first, 0, Math.Max(0, tabs.Count - fit));
        Invalidate();
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); if (Current != null) Arrange(Current); }

    Rectangle TabRect(int i) => new(Left0 + (i - first) * tabWidth, this.S(6), tabWidth, Height - this.S(6));
    int AfterTabs => Left0 + Math.Min(tabs.Count, fit) * tabWidth;
    Rectangle SmallButton(int n) => new(AfterTabs + this.S(4) + n * this.S(34), this.S(9), this.S(30), Height - this.S(13));
    Rectangle CloseRect(Rectangle t) => new(t.Right - this.S(28), t.Y + (t.Height - this.S(20)) / 2, this.S(20), this.S(20));
    // Narrow tabs: room for the name, and no closing by accident.
    bool HasClose(int i) => tabWidth >= this.S(110) || tabs[i] == Current;
    public Point ListPoint => new(SmallButton(1).X, Height);

    (Part, int) At(Point p)
    {
        if (!ClientRectangle.Contains(p)) return (Part.None, 0);
        if (p.X >= WindowButtons) return (Part.Minimize + Math.Min(2, (p.X - WindowButtons) / this.S(Buttons)), 0);
        if (SmallButton(0).Contains(p)) return (Part.New, 0);
        if (Overflow && SmallButton(1).Contains(p)) return (Part.List, 0);
        int i = tabWidth == 0 || p.X < Left0 ? -1 : first + (p.X - Left0) / tabWidth;
        if (i < first || i >= Math.Min(tabs.Count, first + fit) || p.Y < this.S(6)) return (Part.None, 0);
        return (HasClose(i) && CloseRect(TabRect(i)).Contains(p) ? Part.Close : Part.Tab, i);
    }

    // Empty space belongs to the window, so Windows handles dragging, double click and snapping.
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg != 0x84) return; // WM_NCHITTEST
        long l = m.LParam.ToInt64();
        var p = PointToClient(new Point((short)(l & 0xffff), (short)(l >> 16 & 0xffff)));
        if (At(p).Item1 == Part.None || (p.Y < this.S(4) && !Maximized)) m.Result = -1; // HTTRANSPARENT
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var now = At(e.Location);
        if (now == hover) return;
        hover = now;
        tip.SetToolTip(this, hover.part switch
        {
            Part.Tab => tabs[hover.index].Title, Part.Close => "Cerrar (Ctrl+W)", Part.New => "Nueva pestaña (Ctrl+T)", Part.List => "Todas las pestañas", _ => null,
        });
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e) { hover = default; Invalidate(); }
    protected override void OnMouseWheel(MouseEventArgs e) { first -= Math.Sign(e.Delta) * Math.Max(1, Math.Abs(e.Delta) / 120); Arrange(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        pressed = At(e.Location);
        if (e.Button == MouseButtons.Left && pressed.part == Part.Tab) Picked(tabs[pressed.index]);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        var at = At(e.Location);
        bool same = at == pressed;
        pressed = default;
        if (!same) return;
        if (e.Button == MouseButtons.Middle) { if (at.Item1 is Part.Tab or Part.Close) Closed(tabs[at.Item2]); }
        else if (e.Button == MouseButtons.Left) Do(at.Item1, at.Item2);
    }

    void Do(Part part, int i)
    {
        var form = FindForm();
        switch (part)
        {
            case Part.Close: Closed(tabs[i]); break;
            case Part.New: NewTab(); break;
            case Part.List: ListTabs(); break;
            case Part.Minimize: form.WindowState = FormWindowState.Minimized; break;
            case Part.Maximize: form.WindowState = Maximized ? FormWindowState.Normal : FormWindowState.Maximized; break;
            case Part.Exit: form.Close(); break;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        for (int i = first; i < Math.Min(tabs.Count, first + fit); i++) PaintTab(g, i);

        for (int n = 0; n < (Overflow ? 2 : 1); n++)
        {
            var r = SmallButton(n);
            if (hover.part == (n == 0 ? Part.New : Part.List)) Ui.Fill(g, r, this.S(8), Ui.Hover);
            Ui.Icon(g, this, n == 0 ? Ui.Plus : Ui.Chevron, r, Ui.Text, n == 0 ? 12 : 10);
        }

        string[] glyphs = { Ui.Minimize, Maximized ? Ui.Restore : Ui.Maximize, Ui.Close };
        g.SmoothingMode = SmoothingMode.None;
        for (int n = 0; n < 3; n++)
        {
            var r = new Rectangle(WindowButtons + n * this.S(Buttons), 0, this.S(Buttons), this.S(32));
            bool over = hover.part == Part.Minimize + n;
            if (over) { using var b = new SolidBrush(n == 2 ? Ui.Red : Ui.Hover); g.FillRectangle(b, r); }
            Ui.Icon(g, this, glyphs[n], r, over && n == 2 ? Color.White : Ui.Text, 10);
        }
    }

    void PaintTab(Graphics g, int i)
    {
        var tab = tabs[i];
        var r = TabRect(i);
        bool on = tab == Current, over = hover.index == i && hover.part is Part.Tab or Part.Close;
        if (on) PaintSelected(g, r);
        else
        {
            if (over) Ui.Fill(g, new RectangleF(r.X + this.S(2), r.Y + this.S(1), r.Width - this.S(4), r.Height - this.S(5)), this.S(8), Ui.Surface);
            // A thin line between tabs, except beside the selected one or the one under the mouse.
            bool next = i + 1 < tabs.Count && (tabs[i + 1] == Current || (hover.index == i + 1 && hover.part is Part.Tab or Part.Close));
            if (!over && !next) { using var pen = new Pen(Ui.Hover); g.DrawLine(pen, r.Right, r.Y + this.S(9), r.Right, r.Bottom - this.S(11)); }
        }

        int x = r.X + this.S(12), size = this.S(16);
        bool narrowCurrent = on && tabWidth < this.S(76); // only the close button fits beside the icon
        var box = new Rectangle(x, r.Y + (r.Height - size) / 2, size, size);
        if (tab.Icon != null)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            if (tab.DarkIcon) Ui.Fill(g, RectangleF.Inflate(box, this.S(1), this.S(1)), this.S(4), tab.SleptUrl == null ? Ui.Text : Ui.Dim);
            if (tab.SleptUrl == null) g.DrawImage(tab.Icon, box);
            else using (var faded = new System.Drawing.Imaging.ImageAttributes())
            {
                faded.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix { Matrix33 = 0.4f });
                g.DrawImage(tab.Icon, box, 0, 0, tab.Icon.Width, tab.Icon.Height, GraphicsUnit.Pixel, faded);
            }
        }
        else Ui.Icon(g, this, Ui.Globe, box, Ui.Dim, 14);

        if (HasClose(i))
        {
            var c = CloseRect(r);
            if (hover == (Part.Close, i)) Ui.Fill(g, c, this.S(6), Ui.Hover);
            Ui.Icon(g, this, Ui.Close, c, hover == (Part.Close, i) ? Ui.Text : Ui.Dim, 8);
        }
        if (narrowCurrent) return;
        int left = box.Right + this.S(8), right = HasClose(i) ? CloseRect(r).X - this.S(2) : r.Right - this.S(8);
        TextRenderer.DrawText(g, tab.Title, this.Font(12.5f), Rectangle.FromLTRB(left, r.Y, Math.Max(left, right), r.Bottom),
            tab.SleptUrl != null ? Color.FromArgb(0x74, 0x6b, 0x90) : on ? Ui.Text : Ui.Dim,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
    }

    // Joined to the toolbar, with the small outward curves at its feet.
    void PaintSelected(Graphics g, Rectangle r)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float d = this.S(9) * 2, x = r.X, y = r.Y, right = r.Right, bottom = r.Bottom + 1;
        using var p = new GraphicsPath();
        p.AddArc(x - d, bottom - d, d, d, 90, -90);
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(right - d, y, d, d, 270, 90);
        p.AddArc(right, bottom - d, d, d, 180, -90);
        p.CloseFigure();
        using var b = new SolidBrush(Ui.Surface);
        g.FillPath(b, p);
    }

    // The strip is one window, so screen readers get each tab and button from here.
    protected override AccessibleObject CreateAccessibilityInstance() => new Reader(this);

    class Reader : ControlAccessibleObject
    {
        readonly TabStrip s;
        public Reader(TabStrip s) : base(s) => this.s = s;
        public override int GetChildCount() => s.tabs.Count + 5;
        public override AccessibleObject GetChild(int i) => new Piece(s, i < s.tabs.Count ? Part.Tab : Part.New + (i - s.tabs.Count), i);
    }

    class Piece : AccessibleObject
    {
        readonly TabStrip s;
        readonly Part part;
        readonly Tab tab;
        public Piece(TabStrip s, Part part, int i) { this.s = s; this.part = part; if (part == Part.Tab) tab = s.tabs[i]; }
        public override string Name => part switch
        {
            Part.Tab => tab.Title, Part.New => "Nueva pestaña", Part.List => "Todas las pestañas", Part.Minimize => "Minimizar", Part.Maximize => "Maximizar", _ => "Cerrar",
        };
        public override AccessibleRole Role => part == Part.Tab ? AccessibleRole.PageTab : AccessibleRole.PushButton;
        public override AccessibleStates State => tab != null && tab == s.Current ? AccessibleStates.Selected | AccessibleStates.Selectable : AccessibleStates.Selectable;
        public override AccessibleObject Parent => s.AccessibilityObject;
        public override string DefaultAction => "Pulsar";
        public override Rectangle Bounds => s.RectangleToScreen(part switch
        {
            Part.Tab => s.TabRect(s.tabs.IndexOf(tab)), Part.New => s.SmallButton(0), Part.List => s.SmallButton(1),
            _ => new Rectangle(s.WindowButtons + (part - Part.Minimize) * s.S(Buttons), 0, s.S(Buttons), s.S(32)),
        });
        public override void DoDefaultAction() { if (tab != null) { if (s.tabs.Contains(tab)) s.Picked(tab); } else s.Do(part, 0); }
    }
}
