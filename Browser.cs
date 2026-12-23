using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

class Browser : Form
{
    const string HomeHost = "razzbaros.home";
    const string Home = "https://" + HomeHost + "/index.html";
    const string Passwords = "https://" + HomeHost + "/passwords.html";
    const string DownloadsPage = "https://" + HomeHost + "/downloads.html";
    const string HistoryPage = "https://" + HomeHost + "/history.html";
    const string VpnPage = "https://" + HomeHost + "/vpn.html";
    // Folder keeps its old name so existing logins and cookies survive the rename.
    static readonly string DataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
#if DEBUG
        "WachichaRazzbar-debug"); // test builds never share the real browser's engine, logins or passwords
    static readonly TimeSpan SleepAfter = TimeSpan.FromSeconds(15); // short so it can be tested
    readonly System.Windows.Forms.Timer sleepTimer = new() { Interval = 5000 };
#else
        "WachichaRazzbar");
    static readonly TimeSpan SleepAfter = TimeSpan.FromMinutes(10);
    readonly System.Windows.Forms.Timer sleepTimer = new() { Interval = 30000 };
#endif
    static readonly string UpdateDir = Path.Combine(DataDir, "update"), DarkFile = Path.Combine(DataDir, "dark.json");

    readonly List<Tab> tabs = new();
    readonly Stack<string> closed = new(); // for Ctrl+Shift+T
    Tab current;
    DateTime middleClick;

    readonly TabStrip strip;
    readonly Panel bar = new() { BackColor = Ui.Surface }, content = new() { BackColor = Ui.Back };
    readonly AddressBar address = new();
    readonly FlatButton back, forward, reload, home, keys, historyButton, blockButton, vpnButton;
    readonly DownloadRing ring = new();
    readonly ToolTip tip = new();
    readonly List<Notice> notices = new();
    ContextMenuStrip menu;
    bool full; // a page is showing a video or game in full screen
    (FormWindowState state, Rectangle bounds) beforeFull;

    readonly Task<CoreWebView2Environment> starting;
    CoreWebView2Environment env;
    Downloads downloads;
    History history;
    readonly Blocker blocker = new(DataDir);
    readonly HashSet<string> darkSites = LoadDarkSites();
    readonly System.Windows.Forms.Timer downloadTimer = new() { Interval = 500 };
    bool vpnBusy;

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    public Browser(string startUrl = null)
    {
        // The engine starts while the window is being built.
        starting = CoreWebView2Environment.CreateAsync(null, DataDir, new CoreWebView2EnvironmentOptions
        {
            AreBrowserExtensionsEnabled = true, // Blocker
            AdditionalBrowserArguments = "--process-per-site", // tabs of one site share a process: measured 14 % less memory
        });
        Text = "RazzbarOS";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        AutoScaleMode = AutoScaleMode.None;
        Size = new Size(this.S(1280), this.S(800));
        MinimumSize = new Size(this.S(520), this.S(320));
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Ui.Back;

        strip = new TabStrip(tabs);
        strip.Picked += Select;
        strip.Closed += CloseTab;
        strip.NewTab += () => _ = NewTab(Home);
        strip.ListTabs += ShowTabList;

        back = Btn(Ui.GoBack, "Atrás (Alt+←)", () => current?.View.GoBack());
        forward = Btn(Ui.GoForward, "Adelante (Alt+→)", () => current?.View.GoForward());
        reload = Btn(Ui.Refresh, "Recargar (F5)", () => { if (current?.Loading == true) current.View.CoreWebView2?.Stop(); else Reload(); });
        home = Btn(Ui.House, "Inicio", () => current?.View.CoreWebView2?.Navigate(Home));
        bar.Controls.Add(address);
        blockButton = Btn(Ui.Block, "Bloqueador de anuncios", ShowBlockerMenu);
        keys = Btn(Ui.Key, "Contraseñas", () => ShowPage(Passwords));
        historyButton = Btn(Ui.Clock, "Historial (Ctrl+H)", () => ShowPage(HistoryPage));
        tip.SetToolTip(ring, "Descargas");
        ring.Click += (_, _) => ShowPage(DownloadsPage);
        bar.Controls.Add(ring);
        vpnButton = Btn(Ui.Shield, "VPN", () => ShowPage(VpnPage));

        address.Box.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) { address.Show(ShownUrl(current?.View.CoreWebView2?.Source)); current?.View.Focus(); }
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            current?.View.CoreWebView2?.Navigate(ToUrl(address.Box.Text));
            current?.View.Focus();
        };

        Controls.Add(content);
        Controls.Add(bar);
        Controls.Add(strip);
        RefreshBlocker();

        Load += async (_, _) =>
        {
            Vault.FilePath = Path.Combine(DataDir, "vault.dat");
            history = new History(Path.Combine(DataDir, "history.json"));
            downloads = new Downloads(Path.Combine(DataDir, "downloads.json"));
            downloads.Changed += () => { if (downloads.AnyActive) downloadTimer.Start(); RefreshDownloads(); };
            downloadTimer.Tick += (_, _) =>
            {
                downloads.Tick();
                if (!downloads.AnyActive && !Flashing) downloadTimer.Stop(); // nothing runs while nothing downloads
                RefreshDownloads();
            };
            Vpn.ConfigPath = Path.Combine(DataDir, "vpn", Vpn.Tunnel + ".conf");
            sleepTimer.Tick += (_, _) => { SleepIdleTabs(); history.Save(); };
            sleepTimer.Start();
            env = await starting;
            await NewTab(startUrl ?? Home);
            if (IsDisposed) return;
            RefreshVpn();
            NetworkChange.NetworkAddressChanged += (_, _) => { try { BeginInvoke(() => RefreshVpn()); } catch (InvalidOperationException) { } }; // VPN can also be switched from the WireGuard app
            if (current?.View.CoreWebView2 is CoreWebView2 c) await blocker.Apply(c.Profile);
            if (await Updater.Check(UpdateDir) is Release release && !IsDisposed) ShowUpdate(release);
        };
        FormClosing += (_, _) => menu?.Close(); // the engine waits for the page menu's answer before it can shut down
        FormClosed += (_, _) => history?.Save();
    }

    FlatButton Btn(string glyph, string name, Action onClick)
    {
        var b = new FlatButton(glyph, name, onClick);
        tip.SetToolTip(b, name);
        bar.Controls.Add(b);
        return b;
    }

    // ---- Window -------------------------------------------------------------------------------------------------

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1;
        DwmSetWindowAttribute(Handle, 20, ref dark, 4); // dark border (Windows 10 20H1+)
        SetWindowPos(Handle, 0, 0, 0, 0, 0, 0x37); // apply the frame without title bar now
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (strip == null || vpnButton == null || ClientSize.Width == 0) return;
        int w = ClientSize.Width, top = full ? 0 : this.S(42), high = full ? 0 : this.S(48);
        strip.Visible = bar.Visible = !full;
        if (!full)
        {
            strip.SetBounds(0, 0, w, top);
            bar.SetBounds(0, top, w, high);
            int size = this.S(34), y = (high - size) / 2, step = size + this.S(3), x = this.S(8);
            foreach (var b in new Control[] { back, forward, reload, home }) { b.SetBounds(x, y, size, size); x += step; }
            int right = w - this.S(8) - size;
            foreach (var b in new Control[] { vpnButton, ring, historyButton, keys, blockButton }) { b.SetBounds(right, y, size, size); right -= step; }
            address.SetBounds(x + this.S(6), y, right + size - x - this.S(12), size);
        }
        content.SetBounds(0, top + high, w, ClientSize.Height - top - high);
        PlaceNotices();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        PerformLayout();
        strip.Arrange(current);
    }

    protected override void WndProc(ref Message m)
    {
        const int NcCalcSize = 0x83, NcHitTest = 0x84, ParentNotify = 0x210;
        // The tabs take the place of the title bar: the window keeps its other borders, shadow and snapping.
        if (m.Msg == NcCalcSize && m.WParam != 0 && !full)
        {
            int top = Marshal.ReadInt32(m.LParam, 4);
            base.WndProc(ref m);
            if (IsZoomed(Handle)) top += GetSystemMetricsForDpi(33, (uint)DeviceDpi) + GetSystemMetricsForDpi(92, (uint)DeviceDpi); // hidden off screen when maximized
            Marshal.WriteInt32(m.LParam, 4, top);
            return;
        }
        // Windows tells the parent window when a page is clicked; pages don't say which button opened a link.
        if (m.Msg == ParentNotify)
        {
            int click = (int)(m.WParam.ToInt64() & 0xffff);
            if (click == 0x207) middleClick = DateTime.Now; // wheel
            else if (click is 0x201 or 0x204) middleClick = default; // left, right
            if (click is 0x201 or 0x204 or 0x207) menu?.Close();
        }
        base.WndProc(ref m);
        if (m.Msg == NcHitTest && m.Result == 1 && !full) // inside the window
        {
            long l = m.LParam.ToInt64();
            var p = PointToClient(new Point((short)(l & 0xffff), (short)(l >> 16 & 0xffff)));
            if (p.Y < this.S(4) && !IsZoomed(Handle)) m.Result = p.X < this.S(12) ? 13 : p.X > ClientSize.Width - this.S(12) ? 14 : 12; // resize from the top
            else if (p.Y < strip.Height) m.Result = 2; // title bar
        }
    }

    void SetFull(bool on)
    {
        if (on == full) return;
        if (on)
        {
            beforeFull = (WindowState, WindowState == FormWindowState.Normal ? Bounds : RestoreBounds);
            full = true;
            WindowState = FormWindowState.Normal;
            FormBorderStyle = FormBorderStyle.None;
            Bounds = Screen.FromControl(this).Bounds;
        }
        else
        {
            full = false;
            FormBorderStyle = FormBorderStyle.Sizable;
            Bounds = beforeFull.bounds;
            WindowState = beforeFull.state;
        }
        PerformLayout();
    }

    void ShowMenu(ContextMenuStrip next, Control owner, Point at)
    {
        menu?.Close();
        menu = next;
        next.Closed += (_, _) => { if (menu == next) menu = null; BeginInvoke(next.Dispose); };
        next.Show(owner, at);
    }

    void ShowTabList()
    {
        var list = MenuLook.NewMenu();
        foreach (var t in tabs)
        {
            var name = t.Title.Length > 70 ? t.Title[..70] + "…" : t.Title;
            var item = MenuLook.Item(this, name.Replace("&", "&&"), () => Select(t));
            item.Checked = t == current;
            list.Items.Add(item);
        }
        ShowMenu(list, strip, strip.ListPoint);
    }

    void AddNotice(Notice n)
    {
        notices.Add(n);
        content.Controls.Add(n);
        n.Disposed += (_, _) => { notices.Remove(n); if (!content.IsDisposed) PlaceNotices(); };
        n.BringToFront();
        PlaceNotices();
    }

    void PlaceNotices()
    {
        int y = this.S(12);
        foreach (var n in notices)
        {
            n.Visible = n.Tag == null || n.Tag == current; // a page's question shows only on its tab
            if (n.Tag != null && n.Tag != current) continue;
            n.Fit();
            n.Location = new Point(content.Width - n.Width - this.S(24), y);
            y += n.Height + this.S(8);
        }
    }

    // The page that asked is gone.
    void CloseNotices(Tab tab) { foreach (var n in notices.FindAll(n => n.Tag == tab)) n.Dispose(); }

    // Shown each time the browser opens with an old version.
    void ShowUpdate(Release release)
    {
        Notice box = null;
        FlatButton update = null, later = null;
        bool failed = false;
        later = new FlatButton(null, "Ahora no", () => box.Dispose()) { Text = "Ahora no" };
        update = new FlatButton(null, "Actualizar", async () =>
        {
            if (failed) { box.Dispose(); await NewTab(Updater.DownloadPage); return; }
            if (downloads.AnyActive) { Say("Espera a que terminen tus descargas y vuelve a pulsar Actualizar."); return; }
            update.Enabled = later.Enabled = false;
            Say("Descargando la versión nueva. RazzbarOS se reiniciará al terminar.");
            try
            {
                await Updater.Install(release, UpdateDir, p => update.Text = $"Descargando… {p} %");
                Close();
            }
            catch (Exception ex)
            {
                if (box.IsDisposed) return;
                failed = update.Enabled = later.Enabled = true;
                update.Text = "Descargar a mano";
                Say("No se ha podido actualizar: " + ex.Message);
            }
        }) { Text = "Actualizar" };
        void Say(string text) { box.Message = text; PlaceNotices(); }
        box = new Notice($"Tienes una versión antigua ({Updater.Current.ToString(3)}).\nYa está disponible RazzbarOS {release.Version}.", update, later);
        AddNotice(box);
    }

    // ---- Tabs ---------------------------------------------------------------------------------------------------

    async Task<WebView2> AddTab(bool background = false, Tab opener = null)
    {
        var tab = new Tab { Opener = opener };
        tabs.Add(tab);
        var attach = AttachView(tab); // adds the view at once, finishes setting it up asynchronously
        if (background) strip.Arrange(); else Select(tab);
        await attach;
        return tab.View;
    }

    // Creates the tab's page view; used for new tabs and to wake a sleeping one.
    async Task AttachView(Tab tab)
    {
        tab.View = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Ui.Back, Visible = tab == current };
        tab.Dark = false; // a new view starts without it
        content.Controls.Add(tab.View);
        await tab.View.EnsureCoreWebView2Async(env);
        var core = tab.View.CoreWebView2;
        var settings = core.Settings;
        settings.IsPasswordAutosaveEnabled = true; // Chromium offers to save logins and fills them in
        settings.IsBuiltInErrorPageEnabled = false; // ErrorPage draws ours
        core.SetVirtualHostNameToFolderMapping(HomeHost, Path.Combine(AppContext.BaseDirectory, "home"), CoreWebView2HostResourceAccessKind.Deny);
        core.DocumentTitleChanged += (_, _) =>
        {
            tab.Title = core.DocumentTitle;
            history.SetTitle(core.Source, tab.Title);
            strip.Invalidate();
        };
        core.FaviconChanged += async (_, _) =>
        {
            try
            {
                using var png = core.FaviconUri == "" ? null : await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
                Image icon = null;
                if (png != null) { using var img = Image.FromStream(png); icon = new Bitmap(img, 32, 32); }
                tab.Icon?.Dispose();
                tab.Icon = icon;
                tab.DarkIcon = icon is Bitmap b && IsDark(b);
                strip.Invalidate();
            }
            catch (Exception) { } // no icon, or the tab was closed meanwhile
        };
        core.SourceChanged += (_, _) =>
        {
            if (tab == current) address.Show(ShownUrl(core.Source), !tab.Failed);
            if (!Ours(core.Source)) history.Add(core.Source);
            ApplyDark(tab);
        };
        // Sites that set no background expect white; ours stay dark, so a new tab doesn't flash.
        core.ContentLoading += (_, e) => tab.View.DefaultBackgroundColor = Ours(core.Source) || e.IsErrorPage ? Ui.Back : Color.White;
        core.HistoryChanged += (_, _) => RefreshBar();
        core.NavigationStarting += (_, _) => { tab.Loading = true; tab.Failed = false; CloseNotices(tab); RefreshBar(); };
        core.NavigationCompleted += (_, e) =>
        {
            tab.Loading = false;
            tab.Failed = !e.IsSuccess && e.HttpStatusCode == 0;
            RefreshBar();
            if (tab.Failed && tab == current) address.Show(ShownUrl(core.Source), false);
            if (!e.IsSuccess) _ = ErrorPage.Show(core, e.WebErrorStatus, e.HttpStatusCode);
        };
        core.ContextMenuRequested += (_, e) => ShowPageMenu(tab, e);
        core.PermissionRequested += (_, e) => AskPermission(tab, e);
        core.ContainsFullScreenElementChanged += (_, _) => { if (tab == current) SetFull(core.ContainsFullScreenElement); };
        // Popups (window.open, target=_blank) open as a tab but stay linked to the opener, so sign-in popups work.
        core.NewWindowRequested += async (_, e) =>
        {
            using var deferral = e.GetDeferral();
            bool background = DateTime.Now - middleClick < TimeSpan.FromSeconds(2); // wheel click: stay on this page
            e.NewWindow = (await AddTab(background, e.WindowFeatures.HasSize ? tab : null)).CoreWebView2;
        };
        core.WindowCloseRequested += (_, _) => CloseTab(tab);
        core.WebMessageReceived += (_, e) => { OnVaultMessage(core, e); OnDownloadMessage(core, e); OnHistoryMessage(core, e); OnVpnMessage(e); };
        // Downloads go to our own manager instead of the default download pop-up.
        core.DownloadStarting += (_, e) => { e.Handled = true; downloads.Add(e.DownloadOperation); };
    }

    // Black icons (GitHub, X…) can't be seen on our dark tabs.
    static bool IsDark(Bitmap icon)
    {
        double light = 0, solid = 0;
        for (int x = 0; x < icon.Width; x += 2)
            for (int y = 0; y < icon.Height; y += 2)
            {
                var c = icon.GetPixel(x, y);
                light += c.GetBrightness() * c.A;
                solid += c.A;
            }
        return solid > 0 && light / solid < 0.2;
    }

    // Tabs hidden for a while are unloaded. Never the one you're on, one playing sound, the browser's own pages, one
    // waiting for its sign-in popup, or any tab while a download runs (closing its page could stop it).
    void SleepIdleTabs()
    {
        if (downloads.AnyActive) return;
        foreach (var t in tabs)
        {
            var core = t.View.CoreWebView2;
            if (t == current || t.SleptUrl != null || core == null || Ours(core.Source)) continue;
            if (core.IsDocumentPlayingAudio || tabs.Exists(x => x.Opener == t)) { t.HiddenSince = DateTime.Now; continue; }
            if (DateTime.Now - t.HiddenSince < SleepAfter) continue;
            t.SleptUrl = core.Source;
            content.Controls.Remove(t.View);
            t.View.Dispose();
            t.View = new WebView2(); // empty placeholder: costs nothing until the tab wakes
            strip.Invalidate();
        }
    }

    async Task Wake(Tab tab, string url)
    {
        var placeholder = tab.View;
        var attach = AttachView(tab);
        placeholder.Dispose();
        await attach;
        if (tabs.Contains(tab)) tab.View.CoreWebView2.Navigate(url);
    }

    async Task NewTab(string url)
    {
        if (env == null) return;
        var view = await AddTab();
        view.CoreWebView2.Navigate(url);
        view.Focus();
    }

    void Select(Tab tab)
    {
        SetFull(false);
        if (current != null && current != tab) current.HiddenSince = DateTime.Now;
        current = strip.Current = tab;
        var shown = tab.SleptUrl;
        if (tab.SleptUrl is string url) { tab.SleptUrl = null; _ = Wake(tab, url); }
        foreach (var t in tabs)
        {
            bool visible = t == tab;
            if (t.View.Visible == visible) continue;
            t.View.Visible = visible;
            // Hidden tabs are asked to drop caches right away; the visible one gets full memory.
            if (t.View.CoreWebView2 is CoreWebView2 c)
                c.MemoryUsageTargetLevel = visible ? CoreWebView2MemoryUsageTargetLevel.Normal : CoreWebView2MemoryUsageTargetLevel.Low;
        }
        strip.Arrange(tab);
        PlaceNotices();
        address.Show(ShownUrl(shown ?? tab.View.Source?.ToString()), !tab.Failed);
        RefreshBar();
    }

    void CloseTab(Tab tab)
    {
        int i = tabs.IndexOf(tab);
        if (i < 0) return;
        if ((tab.SleptUrl ?? tab.View.CoreWebView2?.Source) is string url) closed.Push(url);
        tabs.RemoveAt(i);
        CloseNotices(tab);
        content.Controls.Remove(tab.View);
        tab.View.Dispose();
        tab.Icon?.Dispose();
        tab.Icon = null;
        if (tabs.Count == 0) { Close(); return; }
        if (tab == current) Select(tabs[Math.Min(i, tabs.Count - 1)]); else strip.Arrange();
    }

    void ShowPage(string page)
    {
        var open = tabs.Find(t => t.View.CoreWebView2?.Source.StartsWith(page) == true);
        if (open != null) Select(open); else _ = NewTab(page);
    }

    void Reload() => current?.View.CoreWebView2?.Reload();

    // Back, forward and reload/stop follow the page of the selected tab.
    void RefreshBar()
    {
        if (current == null) return;
        back.Set(Ui.GoBack, current.View.CanGoBack ? Ui.Text : Ui.Border);
        forward.Set(Ui.GoForward, current.View.CanGoForward ? Ui.Text : Ui.Border);
        reload.Set(current.Loading ? Ui.Cancel : Ui.Refresh, Ui.Text);
    }

    // ---- Pages --------------------------------------------------------------------------------------------------

    // Entries of the engine's menu that belong to Edge or make no sense here.
    static readonly HashSet<string> Unwanted = new() { "share", "webCapture", "webSelect", "createQrCode", "openLinkInNewWindow", "smartSelect", "copyLinkToHighlight", "moreTools", "other" };

    // The page's right click, drawn like the rest of the browser. The engine still carries out its own entries.
    void ShowPageMenu(Tab tab, CoreWebView2ContextMenuRequestedEventArgs e)
    {
        var deferral = e.GetDeferral();
        e.Handled = true;
        var next = MenuLook.NewMenu();
        if (e.ContextMenuTarget.HasLinkUri)
        {
            var link = e.ContextMenuTarget.LinkUri;
            next.Items.Add(MenuLook.Item(this, "Abrir en una pestaña nueva", () => _ = OpenBehind(link)));
        }
        AddEntries(next.Items, e.MenuItems, e);
        if (!Ours(tab.View.CoreWebView2.Source))
        {
            next.Items.Add(new ToolStripSeparator());
            var dark = MenuLook.Item(this, "Forzar página oscura", ToggleDark);
            dark.Checked = darkSites.Contains(HostOf(tab.View.CoreWebView2.Source));
            next.Items.Add(dark);
        }
        next.Closed += (_, _) => BeginInvoke(() => { try { deferral.Complete(); } catch (Exception) { } }); // after the click has set the command
        ShowMenu(next, tab.View, e.Location);
    }

    async Task OpenBehind(string url) => (await AddTab(true)).CoreWebView2.Navigate(url);

    void AddEntries(ToolStripItemCollection into, IList<CoreWebView2ContextMenuItem> from, CoreWebView2ContextMenuRequestedEventArgs e)
    {
        foreach (var entry in from)
        {
#if DEBUG
            Console.WriteLine("menu " + entry.Name + " | " + entry.Label);
#endif
            if (entry.Kind == CoreWebView2ContextMenuItemKind.Separator)
            {
                if (into.Count > 0 && into[^1] is not ToolStripSeparator) into.Add(new ToolStripSeparator());
                continue;
            }
            if (Unwanted.Contains(entry.Name)) continue;
            int id = entry.CommandId;
            bool submenu = entry.Kind == CoreWebView2ContextMenuItemKind.Submenu;
            var item = MenuLook.Item(this, entry.Label, submenu ? null : () => e.SelectedCommandId = id);
            item.ShortcutKeyDisplayString = entry.ShortcutKeyDescription;
            item.Enabled = entry.IsEnabled && (entry.Name != "forward" || current.View.CanGoForward);
            item.Checked = entry.IsChecked;
            if (submenu) AddEntries(item.DropDownItems, entry.Children, e);
            into.Add(item);
        }
        if (into.Count > 0 && into[^1] is ToolStripSeparator last) into.Remove(last);
    }

    void AskPermission(Tab tab, CoreWebView2PermissionRequestedEventArgs e)
    {
        var what = e.PermissionKind switch
        {
            CoreWebView2PermissionKind.Microphone => "usar tu micrófono",
            CoreWebView2PermissionKind.Camera => "usar tu cámara",
            CoreWebView2PermissionKind.Geolocation => "saber tu ubicación",
            CoreWebView2PermissionKind.Notifications => "enviarte notificaciones",
            CoreWebView2PermissionKind.ClipboardRead => "leer lo que has copiado",
            CoreWebView2PermissionKind.MultipleAutomaticDownloads => "descargar varios archivos",
            _ => null,
        };
        if (what == null) return; // rare ones keep the engine's own question
        var deferral = e.GetDeferral();
        e.Handled = true;
        bool answered = false;
        Notice box = null;
        void Answer(bool allow)
        {
            answered = true;
            e.State = allow ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
            box.Dispose();
        }
        box = new Notice($"{HostOf(e.Uri)} quiere {what}.",
            new FlatButton(null, "Permitir", () => Answer(true)) { Text = "Permitir" }, new FlatButton(null, "Bloquear", () => Answer(false)) { Text = "Bloquear" }) { Tag = tab };
        box.Disposed += (_, _) =>
        {
            try
            {
                if (!answered) { e.State = CoreWebView2PermissionState.Deny; e.SavesInProfile = false; } // closed without answering: ask again next time
                deferral.Complete();
            }
            catch (Exception) { } // the page is already gone
        };
        box.Neutral();
        AddNotice(box);
    }

    static HashSet<string> LoadDarkSites()
    {
        try { return System.Text.Json.JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(DarkFile)) ?? new(); }
        catch (Exception) { return new(); } // none saved yet, or damaged
    }

    public static string HostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : "";

    // Chromium's own automatic dark theme, remembered per site.
    async void ApplyDark(Tab tab)
    {
        var core = tab.View.CoreWebView2;
        if (core == null) return;
        bool dark = !Ours(core.Source) && darkSites.Contains(HostOf(core.Source));
        if (!dark && !tab.Dark) return;
        tab.Dark = dark;
        try { await core.CallDevToolsProtocolMethodAsync("Emulation.setAutoDarkModeOverride", dark ? "{\"enabled\":true}" : "{}"); }
        catch (Exception) { } // the tab was closed meanwhile
    }

    void ToggleDark()
    {
        if (current?.View.CoreWebView2 is not CoreWebView2 core) return;
        var site = HostOf(core.Source);
        if (!darkSites.Remove(site)) darkSites.Add(site);
        foreach (var t in tabs) ApplyDark(t);
        try { File.WriteAllText(DarkFile, System.Text.Json.JsonSerializer.Serialize(darkSites)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // still applies until the browser closes
    }

    void ShowBlockerMenu()
    {
        var next = MenuLook.NewMenu();
        var on = MenuLook.Item(this, "Bloquear anuncios y rastreadores", () => _ = ChangeBlocker(() => blocker.On = !blocker.On));
        on.Checked = blocker.On;
        next.Items.Add(on);
        var site = HostOf(current?.View.CoreWebView2?.Source ?? "");
        if (blocker.On && site != "" && site != HomeHost)
        {
            var allow = MenuLook.Item(this, "Permitirlos en " + site, () => _ = ChangeBlocker(() => blocker.Toggle(site)));
            allow.Checked = blocker.Allows(site);
            next.Items.Add(allow);
        }
        ShowMenu(next, blockButton, new Point(blockButton.Width - next.PreferredSize.Width, blockButton.Height + this.S(4)));
    }

    async Task ChangeBlocker(Action change)
    {
        if (current?.View.CoreWebView2 is not CoreWebView2 core) return;
        change();
        RefreshBlocker();
        try { await blocker.Apply(core.Profile); }
        catch (Exception ex) { MessageBox.Show(this, "No se ha podido cambiar el bloqueador.\n\n" + ex.Message, "RazzbarOS"); return; }
        if (!Ours(core.Source)) core.Reload();
    }

    void RefreshBlocker()
    {
        blockButton.Set(Ui.Block, blocker.On ? Ui.Accent : Ui.Text);
        tip.SetToolTip(blockButton, blocker.On ? "Bloqueador de anuncios: activado" : "Bloqueador de anuncios: desactivado");
    }

    // Only the browser's own pages may read or write the vault; any other site's messages are ignored.
    static bool Ours(string url) => url.StartsWith("https://" + HomeHost + "/");

    bool Flashing => !downloads.AnyActive && DateTime.Now - downloads.LastDone < TimeSpan.FromSeconds(1.5);

    string DownloadsJson() => "{\"type\":\"downloads\",\"items\":" + downloads.ToJson() + "}";

    // Sends new data to every open copy of one of our pages.
    void Post(string page, Func<string> json)
    {
        foreach (var t in tabs)
            if (t.View.CoreWebView2?.Source.StartsWith(page) == true) t.View.CoreWebView2.PostWebMessageAsJson(json());
    }

    void RefreshDownloads()
    {
        ring.Set(downloads.AnyActive, downloads.Progress, Flashing);
        Post(DownloadsPage, DownloadsJson);
    }

    // Toolbar shield turns green while the VPN is on; open VPN pages get the new state.
    void RefreshVpn(string error = null)
    {
        bool on = Vpn.Connected;
        vpnButton.Set(Ui.Shield, on ? Ui.Green : Ui.Text);
        tip.SetToolTip(vpnButton, on ? "VPN activada" : "VPN");
        Post(VpnPage, () => System.Text.Json.JsonSerializer.Serialize(new
        {
            type = "vpn", installed = Vpn.Installed, hasConfig = Vpn.HasConfig, connected = on, busy = vpnBusy, server = Vpn.Server, error,
        }));
    }

    // Only the browser's own VPN page may change the VPN.
    void OnVpnMessage(CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!e.Source.StartsWith(VpnPage)) return;
        string error = null;
        try
        {
            using var msg = System.Text.Json.JsonDocument.Parse(e.WebMessageAsJson);
            switch (msg.RootElement.GetProperty("type").GetString())
            {
                case "vpn-status": break;
                case "vpn-import":
                    var text = msg.RootElement.GetProperty("text").GetString() ?? "";
                    error = Vpn.Validate(text);
                    if (error == null) Vpn.Save(text);
                    break;
                case "vpn-remove":
                    if (Vpn.Connected) error = "Desactiva la VPN antes de quitar el archivo.";
                    else Vpn.Remove();
                    break;
                case "vpn-toggle": ToggleVpn(); return;
                default: return;
            }
        }
        catch (Exception ex) { error = ex.Message; }
        RefreshVpn(error);
    }

    void ToggleVpn()
    {
        if (vpnBusy || !Vpn.Installed || !Vpn.HasConfig) return;
        vpnBusy = true;
        bool turnOn = !Vpn.Connected;
        RefreshVpn();
        Task.Run(() =>
        {
            bool accepted = Vpn.Turn(turnOn);
            // The adapter takes a moment to come up or go away after the service changes.
            for (int i = 0; accepted && i < 20 && Vpn.Connected != turnOn; i++) Thread.Sleep(500);
            BeginInvoke(() =>
            {
                vpnBusy = false;
                RefreshVpn(!accepted ? "Has cancelado el permiso de Windows; la VPN no ha cambiado."
                    : Vpn.Connected != turnOn ? (turnOn ? "No se ha podido conectar. Prueba con otro archivo de Proton." : "No se ha podido desconectar.") : null);
            });
        });
    }

    // Only the browser's own pages may control downloads (open files, cancel…).
    void OnDownloadMessage(CoreWebView2 core, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!Ours(e.Source)) return;
        try
        {
            using var msg = System.Text.Json.JsonDocument.Parse(e.WebMessageAsJson);
            var type = msg.RootElement.GetProperty("type").GetString();
            if (type == null || !type.StartsWith("dl-")) return;
            int id = msg.RootElement.TryGetProperty("id", out var v) ? v.GetInt32() : 0;
            downloads.Act(type, id);
            if (type == "dl-list" && Ours(core.Source)) core.PostWebMessageAsJson(DownloadsJson());
        }
        catch (Exception) { } // a bad message from our page is ignored, never fatal
    }

    // Only the browser's own history page may read or change the history.
    async void OnHistoryMessage(CoreWebView2 core, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!e.Source.StartsWith(HistoryPage)) return;
        try
        {
            using var msg = System.Text.Json.JsonDocument.Parse(e.WebMessageAsJson);
            switch (msg.RootElement.GetProperty("type").GetString())
            {
                case "hist-list": break;
                case "hist-remove": history.Remove(msg.RootElement.GetProperty("id").GetInt32()); break;
                case "hist-clear":
                    history.Clear();
                    await core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.BrowsingHistory); // the engine keeps its own copy
                    break;
                default: return;
            }
            if (core.Source.StartsWith(HistoryPage)) core.PostWebMessageAsJson("{\"type\":\"history\",\"items\":" + history.ToJson() + "}");
        }
        catch (Exception) { } // a bad message from our page is ignored, never fatal
    }

    static void OnVaultMessage(CoreWebView2 core, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!Ours(e.Source)) return;
        string reply;
        try
        {
            using var msg = System.Text.Json.JsonDocument.Parse(e.WebMessageAsJson);
            var type = msg.RootElement.GetProperty("type").GetString();
            if (type == "vault-save") Vault.Save(msg.RootElement.GetProperty("items").GetRawText());
            else if (type != "vault-load") return;
            reply = "{\"type\":\"vault\",\"items\":" + Vault.Load() + "}";
        }
        catch (Exception ex)
        {
            reply = "{\"type\":\"vault-error\",\"message\":" + System.Text.Json.JsonSerializer.Serialize(ex.Message) + "}";
        }
        if (Ours(core.Source)) core.PostWebMessageAsJson(reply);
    }

    // ---- Keys and addresses -------------------------------------------------------------------------------------

    // The start page shows an empty address bar, like other browsers.
    static string ShownUrl(string url) => url == null || url == "about:blank" || Ours(url) ? "" : url;

    // WebView2 forwards keys it doesn't use to here, so these shortcuts also work while a page has focus.
    protected override bool ProcessCmdKey(ref Message msg, Keys keys) => RunShortcut(keys) || base.ProcessCmdKey(ref msg, keys);

    public bool RunShortcut(Keys keys)
    {
        switch (keys)
        {
            case Keys.Control | Keys.T: _ = NewTab(Home); return true;
            case Keys.Control | Keys.Shift | Keys.T: if (closed.Count > 0) _ = NewTab(closed.Pop()); return true;
            case Keys.Control | Keys.W: if (current != null) CloseTab(current); return true;
            case Keys.F5 or Keys.Control | Keys.R: Reload(); return true;
            case Keys.Control | Keys.H: ShowPage(HistoryPage); return true;
            case Keys.Control | Keys.L: address.Box.Focus(); address.Box.SelectAll(); return true;
            case Keys.Control | Keys.Tab:
                if (tabs.Count > 0) Select(tabs[(tabs.IndexOf(current) + 1) % tabs.Count]); return true;
        }
        return false;
    }

    // A link or file sent by Windows while the browser is open: new tab, window to the front.
    public async void OpenFromOutside(string url)
    {
        while (env == null) await Task.Delay(100); // still starting up
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        await NewTab(url ?? Home);
    }

    // Command-line argument → URL: a file on disk (e.g. a downloaded PDF) becomes file:///…
    public static string ArgToUrl(string arg) =>
        File.Exists(arg) ? new Uri(Path.GetFullPath(arg)).AbsoluteUri : ToUrl(arg);

    public static string ToUrl(string text)
    {
        var t = text.Trim();
        if (Uri.TryCreate(t, UriKind.Absolute, out var u) && (u.Scheme is "http" or "https" or "file")) return t;
        if (t.StartsWith("localhost")) return "http://" + t;
        if (!t.Contains(' ') && t.Contains('.')) return "https://" + t;
        return "https://www.google.com/search?q=" + Uri.EscapeDataString(t);
    }
}
