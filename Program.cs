using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

static class Program
{
#if DEBUG
    static readonly string PipeName = "RazzbarOS-debug-" + Environment.UserName; // test builds never hijack the installed browser
#else
    static readonly string PipeName = "RazzbarOS-" + Environment.UserName;
#endif

    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int processId);

    [STAThread]
    static void Main(string[] args)
    {
        Debug.Assert(Browser.ArgToUrl("https://x.com/a") == "https://x.com/a");
        Debug.Assert(Browser.ArgToUrl(Environment.ProcessPath).StartsWith("file:///"));
        Debug.Assert(Browser.ToUrl("youtube.com") == "https://youtube.com");
        Debug.Assert(Browser.ToUrl("https://x.com/a") == "https://x.com/a");
        Debug.Assert(Browser.ToUrl("gatos graciosos") == "https://www.google.com/search?q=gatos%20graciosos");
        Debug.Assert(Browser.ToUrl("localhost:3000") == "http://localhost:3000");
#if DEBUG
        const string conf = "[Interface]\nPrivateKey = x\nAddress = 10.2.0.2/32\n[Peer]\nPublicKey = y\nEndpoint = 1.2.3.4:51820\n";
        Debug.Assert(Vpn.Validate(conf) == null);
        Debug.Assert(Vpn.Validate("hola") != null);
        Debug.Assert(Vpn.Validate(conf + "PostUp = calc.exe\n") != null); // configs that run commands are refused
        Vault.FilePath = Path.GetTempFileName();
        Vault.Save("[{\"site\":\"a\",\"pass\":\"secreto\"}]");
        Debug.Assert(Vault.Load() == "[{\"site\":\"a\",\"pass\":\"secreto\"}]");
        Debug.Assert(!File.ReadAllText(Vault.FilePath).Contains("secreto")); // stored encrypted, not as plain text
        File.Delete(Vault.FilePath);
#endif

        // Windows passes the link or file to open as the first argument.
        string target = args.Length > 0 ? Browser.ArgToUrl(args[0]) : null;

        // One window: if RazzbarOS is already open, hand it the link and exit.
        using var mutex = new Mutex(true, PipeName, out bool first);
        if (!first && SendToRunning(target)) return;

        ApplicationConfiguration.Initialize();
        var browser = new Browser(target);
        browser.Load += (_, _) => _ = ListenForLinks(browser);
        Application.Run(browser);
    }

    static bool SendToRunning(string url)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            pipe.Connect(5000);
            AllowSetForegroundWindow(-1); // let the running window come to the front
            using var writer = new StreamWriter(pipe);
            writer.Write(url ?? "");
            return true;
        }
        catch (Exception) { return false; } // running copy not answering: open a window of our own
    }

    static async Task ListenForLinks(Browser browser)
    {
        while (!browser.IsDisposed)
        {
            try
            {
                using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync();
                var url = await new StreamReader(server).ReadToEndAsync();
#if DEBUG
                // Test hook: "key:Control, Shift, T" runs that shortcut, since tests can't always send real keystrokes.
                if (url.StartsWith("key:")) { browser.BeginInvoke(() => browser.RunShortcut(Enum.Parse<Keys>(url[4..]))); continue; }
#endif
                browser.BeginInvoke(() => browser.OpenFromOutside(url == "" ? null : url));
            }
            catch (Exception) { await Task.Delay(500); }
        }
    }
}

class Browser : Form
{
    const string HomeHost = "razzbaros.home";
    const string Home = "https://" + HomeHost + "/index.html";
    const string Passwords = "https://" + HomeHost + "/passwords.html";
    const string DownloadsPage = "https://" + HomeHost + "/downloads.html";
    const string VpnPage = "https://" + HomeHost + "/vpn.html";
    static readonly Color VpnOn = Color.FromArgb(0x0b, 0x4d, 0x3a);
    Button vpnButton;
    readonly ToolTip vpnTip = new();
    bool vpnBusy;
    // Folder keeps its old name so existing logins and cookies survive the rename.
    static readonly string DataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
#if DEBUG
        "WachichaRazzbar-debug"); // test builds never share the real browser's engine, logins or passwords
#else
        "WachichaRazzbar");
#endif

    // Theme
    static readonly Color Bg = Color.FromArgb(0x16, 0x13, 0x1f);
    static readonly Color Bar = Color.FromArgb(0x1f, 0x1a, 0x2e);
    static readonly Color Raised = Color.FromArgb(0x2c, 0x24, 0x42);
    static readonly Color Accent = Color.FromArgb(0xc1, 0x3c, 0xff);
    static readonly Color Text1 = Color.FromArgb(0xe8, 0xe3, 0xf5);
    static readonly Color Text2 = Color.FromArgb(0x9b, 0x93, 0xb3);

    // SleptUrl != null: the tab is asleep, its page was unloaded to free memory and reloads when selected.
    class Tab { public WebView2 View; public Panel Header; public Label Title; public string SleptUrl; public DateTime HiddenSince; }

#if DEBUG
    static readonly TimeSpan SleepAfter = TimeSpan.FromSeconds(15); // short so it can be tested
#else
    static readonly TimeSpan SleepAfter = TimeSpan.FromMinutes(10);
#endif
    readonly System.Windows.Forms.Timer sleepTimer = new() { Interval = 5000 };
    readonly Stack<string> closed = new(); // for Ctrl+Shift+T

    readonly List<Tab> tabs = new();
    Tab current;
    readonly FlowLayoutPanel strip = new() { Dock = DockStyle.Top, Height = 38, BackColor = Bg, WrapContents = false, Padding = new Padding(6, 6, 0, 0) };
    readonly Panel content = new() { Dock = DockStyle.Fill, BackColor = Bg };
    readonly TextBox address = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = Raised, ForeColor = Text1, Font = new Font("Segoe UI", 11) };
    CoreWebView2Environment env;
    Downloads downloads;
    readonly DownloadRing ring = new() { Track = Raised, Fill = Accent, Glyph = Text1, BackColor = Bar };
    readonly System.Windows.Forms.Timer downloadTimer = new() { Interval = 500 };

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public Browser(string startUrl = null)
    {
        Text = "RazzbarOS";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Size = new Size(1280, 800);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Bg;

        var newTab = Btn("+", "Nueva pestaña (Ctrl+T)", () => _ = NewTab(Home));
        newTab.Height = 30;
        strip.Controls.Add(newTab);

        var addressBox = new Panel { Dock = DockStyle.Fill, BackColor = Raised, Padding = new Padding(14, 7, 14, 0), Margin = new Padding(6, 5, 10, 5) };
        addressBox.Controls.Add(address);
        var bar = new TableLayoutPanel { Dock = DockStyle.Top, Height = 44, ColumnCount = 8, BackColor = Bar, Padding = new Padding(6, 4, 8, 4) };
        bar.Controls.Add(Btn("←", "Atrás (Alt+←)", () => current?.View.GoBack()));
        bar.Controls.Add(Btn("→", "Adelante (Alt+→)", () => current?.View.GoForward()));
        bar.Controls.Add(Btn("⟳", "Recargar (F5)", () => current?.View.Reload()));
        bar.Controls.Add(Btn("⌂", "Inicio", () => current?.View.CoreWebView2?.Navigate(Home)));
        bar.Controls.Add(addressBox);
        bar.Controls.Add(Btn("🔑", "Contraseñas", () => _ = NewTab(Passwords)));
        new ToolTip().SetToolTip(ring, "Descargas");
        ring.Click += (_, _) => ShowDownloads();
        bar.Controls.Add(ring);
        vpnButton = Btn("🛡", "VPN", () => ShowPage(VpnPage));
        bar.Controls.Add(vpnButton);
        for (int i = 0; i < 8; i++)
            bar.ColumnStyles.Add(i == 4 ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.AutoSize));

        address.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            current?.View.CoreWebView2?.Navigate(ToUrl(address.Text));
            current?.View.Focus();
        };

        Controls.Add(content);
        Controls.Add(bar);
        Controls.Add(strip);

        Load += async (_, _) =>
        {
            env = await CoreWebView2Environment.CreateAsync(null, DataDir);
            Vault.FilePath = Path.Combine(DataDir, "vault.dat");
            downloads = new Downloads(Path.Combine(DataDir, "downloads.json"));
            downloads.Changed += RefreshDownloads;
            downloadTimer.Tick += (_, _) =>
            {
                downloads.Tick();
                if (downloads.AnyActive || ring.Flash != Flashing) RefreshDownloads();
            };
            downloadTimer.Start();
            Vpn.ConfigPath = Path.Combine(DataDir, "vpn", Vpn.Tunnel + ".conf");
            RefreshVpn();
            sleepTimer.Tick += (_, _) => { SleepIdleTabs(); RefreshVpn(); }; // VPN can also be switched from the WireGuard app
            sleepTimer.Start();
            await NewTab(startUrl ?? Home);
        };
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1;
        DwmSetWindowAttribute(Handle, 20, ref dark, 4); // dark title bar (Windows 10 20H1+)
    }

    Button Btn(string text, string tip, Action onClick)
    {
        var b = new Button
        {
            Text = text, Width = 36, Height = 34, FlatStyle = FlatStyle.Flat, ForeColor = Text1, BackColor = Color.Transparent,
            Font = new Font("Segoe UI Symbol", 12), Margin = new Padding(1), Cursor = Cursors.Hand,
        };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = Raised;
        new ToolTip().SetToolTip(b, tip);
        b.Click += (_, _) => onClick();
        return b;
    }

    async Task<WebView2> AddTab()
    {
        var tab = new Tab();
        tab.Title = new Label { Text = "Nueva pestaña", Dock = DockStyle.Fill, ForeColor = Text1, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, Padding = new Padding(10, 0, 0, 0), Cursor = Cursors.Hand };
        var close = new Label { Text = "✕", Dock = DockStyle.Right, Width = 26, ForeColor = Text2, TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand };
        tab.Header = new Panel { Width = 210, Height = 32, Margin = new Padding(0, 0, 4, 0), Padding = new Padding(0, 2, 0, 0), BackColor = Bg };
        tab.Header.Controls.Add(tab.Title);
        tab.Header.Controls.Add(close);
        tab.Header.Paint += (_, e) => { if (tab == current) e.Graphics.FillRectangle(new SolidBrush(Accent), 0, 0, tab.Header.Width, 2); };
        tab.Title.MouseUp += (_, e) => { if (e.Button == MouseButtons.Middle) CloseTab(tab); else Select(tab); };
        close.Click += (_, _) => CloseTab(tab);
        close.MouseEnter += (_, _) => close.ForeColor = Color.White;
        close.MouseLeave += (_, _) => close.ForeColor = Text2;

        tabs.Add(tab);
        strip.Controls.Add(tab.Header);
        strip.Controls.SetChildIndex(tab.Header, strip.Controls.Count - 2); // keep "+" last
        var attach = AttachView(tab); // adds the view at once, finishes setting it up asynchronously
        Select(tab);
        await attach;
        return tab.View;
    }

    // Creates the tab's page view; used for new tabs and to wake a sleeping one.
    async Task AttachView(Tab tab)
    {
        tab.View = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = Bg, Visible = tab == current };
        content.Controls.Add(tab.View);
        await tab.View.EnsureCoreWebView2Async(env);
        var core = tab.View.CoreWebView2;
        core.SetVirtualHostNameToFolderMapping(HomeHost, Path.Combine(AppContext.BaseDirectory, "home"), CoreWebView2HostResourceAccessKind.Deny);
        core.DocumentTitleChanged += (_, _) => tab.Title.Text = core.DocumentTitle;
        core.SourceChanged += (_, _) => { if (tab == current) address.Text = ShownUrl(core.Source); };
        // Popups (window.open, target=_blank) open as a tab but stay linked to the opener, so sign-in popups work.
        core.NewWindowRequested += async (_, e) =>
        {
            using var deferral = e.GetDeferral();
            e.NewWindow = (await AddTab()).CoreWebView2;
        };
        core.WindowCloseRequested += (_, _) => CloseTab(tab);
        core.Settings.IsPasswordAutosaveEnabled = true; // Chromium offers to save logins and fills them in
        core.WebMessageReceived += (_, e) => { OnVaultMessage(core, e); OnDownloadMessage(core, e); OnVpnMessage(e); };
        // Downloads go to our own manager instead of the default download pop-up.
        core.DownloadStarting += (_, e) => { e.Handled = true; downloads.Add(e.DownloadOperation); };
    }

    // Tabs hidden for a while are unloaded, like Chrome's memory saver. Never the one you're on, one playing
    // sound, the browser's own pages, or any tab while a download runs (closing its page could stop it).
    void SleepIdleTabs()
    {
        if (downloads.AnyActive) return;
        foreach (var t in tabs)
        {
            var core = t.View.CoreWebView2;
            if (t == current || t.SleptUrl != null || core == null || Ours(core.Source)) continue;
            if (core.IsDocumentPlayingAudio) { t.HiddenSince = DateTime.Now; continue; }
            if (DateTime.Now - t.HiddenSince < SleepAfter) continue;
            t.SleptUrl = core.Source;
            content.Controls.Remove(t.View);
            t.View.Dispose();
            t.View = new WebView2(); // empty placeholder: costs nothing until the tab wakes
            t.Title.ForeColor = Text2;
        }
    }

    async Task Wake(Tab tab, string url)
    {
        tab.Title.ForeColor = Text1;
        var placeholder = tab.View;
        var attach = AttachView(tab);
        placeholder.Dispose();
        await attach;
        if (tabs.Contains(tab)) tab.View.CoreWebView2.Navigate(url);
    }

    // Only the browser's own pages may read or write the vault; any other site's messages are ignored.
    static bool Ours(string url) => url.StartsWith("https://" + HomeHost + "/");

    bool Flashing => !downloads.AnyActive && DateTime.Now - downloads.LastDone < TimeSpan.FromSeconds(1.5);

    string DownloadsJson() => "{\"type\":\"downloads\",\"items\":" + downloads.ToJson() + "}";

    // Updates the toolbar ring and every open Downloads page.
    void RefreshDownloads()
    {
        ring.Set(downloads.AnyActive, downloads.Progress, Flashing);
        var json = DownloadsJson();
        foreach (var t in tabs)
            if (t.View.CoreWebView2?.Source.StartsWith(DownloadsPage) == true) t.View.CoreWebView2.PostWebMessageAsJson(json);
    }

    void ShowDownloads() => ShowPage(DownloadsPage);

    void ShowPage(string page)
    {
        var open = tabs.Find(t => t.View.CoreWebView2?.Source.StartsWith(page) == true);
        if (open != null) Select(open); else _ = NewTab(page);
    }

    // Toolbar shield turns green while the VPN is on; open VPN pages get the new state.
    void RefreshVpn(string error = null)
    {
        bool on = Vpn.Connected;
        vpnButton.BackColor = on ? VpnOn : Color.Transparent;
        vpnTip.SetToolTip(vpnButton, on ? "VPN activada" : "VPN");
        var json = System.Text.Json.JsonSerializer.Serialize(new
        {
            type = "vpn", installed = Vpn.Installed, hasConfig = Vpn.HasConfig, connected = on, busy = vpnBusy, server = Vpn.Server, error,
        });
        foreach (var t in tabs)
            if (t.View.CoreWebView2?.Source.StartsWith(VpnPage) == true) t.View.CoreWebView2.PostWebMessageAsJson(json);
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

    async Task NewTab(string url)
    {
        if (env == null) return;
        var view = await AddTab();
        view.CoreWebView2.Navigate(url);
        view.Focus();
    }

    void Select(Tab tab)
    {
        if (current != null && current != tab) current.HiddenSince = DateTime.Now;
        current = tab;
        if (tab.SleptUrl is string url) { tab.SleptUrl = null; _ = Wake(tab, url); }
        foreach (var t in tabs)
        {
            t.View.Visible = t == tab;
            // Hidden tabs are asked to drop caches right away; the visible one gets full memory.
            if (t.View.CoreWebView2 is CoreWebView2 c)
                c.MemoryUsageTargetLevel = t == tab ? CoreWebView2MemoryUsageTargetLevel.Normal : CoreWebView2MemoryUsageTargetLevel.Low;
            t.Header.BackColor = t == tab ? Raised : Bg;
            t.Header.Invalidate();
        }
        address.Text = ShownUrl(tab.View.Source?.ToString());
    }

    void CloseTab(Tab tab)
    {
        int i = tabs.IndexOf(tab);
        if (i < 0) return;
        if ((tab.SleptUrl ?? tab.View.CoreWebView2?.Source) is string url) closed.Push(url);
        tabs.RemoveAt(i);
        strip.Controls.Remove(tab.Header);
        content.Controls.Remove(tab.View);
        tab.Header.Dispose();
        tab.View.Dispose();
        if (tabs.Count == 0) { Close(); return; }
        if (tab == current) Select(tabs[Math.Min(i, tabs.Count - 1)]);
    }

    // The start page shows an empty address bar, like other browsers.
    static string ShownUrl(string url) => url == null || url.StartsWith("https://" + HomeHost) ? "" : url;

    // WebView2 forwards keys it doesn't use to here, so these shortcuts also work while a page has focus.
    protected override bool ProcessCmdKey(ref Message msg, Keys keys) => RunShortcut(keys) || base.ProcessCmdKey(ref msg, keys);

    public bool RunShortcut(Keys keys)
    {
        switch (keys)
        {
            case Keys.Control | Keys.T: _ = NewTab(Home); return true;
            case Keys.Control | Keys.Shift | Keys.T: if (closed.Count > 0) _ = NewTab(closed.Pop()); return true;
            case Keys.Control | Keys.W: if (current != null) CloseTab(current); return true;
            case Keys.Control | Keys.L: address.Focus(); address.SelectAll(); return true;
            case Keys.Control | Keys.Tab:
                if (tabs.Count > 0) Select(tabs[(tabs.IndexOf(current) + 1) % tabs.Count]); return true;
        }
        return false;
    }

    // Text from the address bar → URL; anything that isn't an address goes to Google.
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
