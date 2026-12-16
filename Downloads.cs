using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

class Download
{
    public int Id { get; set; }
    public string Name { get; set; }
    public string Path { get; set; }
    public string Url { get; set; }
    public string State { get; set; } // progress, paused, done, cancelled, failed
    public long Received { get; set; }
    public long Total { get; set; }   // 0 = unknown size
    public double Speed { get; set; } // bytes per second
    public DateTime Started { get; set; }
    public DateTime? Finished { get; set; }
    public bool CanResume { get; set; }

    [JsonIgnore] public CoreWebView2DownloadOperation Op; // null once finished
    [JsonIgnore] public long LastBytes;
    [JsonIgnore] public DateTime LastTick;
}

// Keeps the downloads of this session plus the history of finished ones (downloads.json).
class Downloads
{
    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    readonly string historyFile;
    int nextId;

    public readonly List<Download> Items = new();
    public DateTime LastDone = DateTime.MinValue;
    public event Action Changed;

    public Downloads(string historyFile)
    {
        this.historyFile = historyFile;
        try
        {
            if (File.Exists(historyFile))
                Items.AddRange(JsonSerializer.Deserialize<List<Download>>(File.ReadAllText(historyFile), Json) ?? new());
        }
        catch (Exception) { } // a damaged history only costs the list, never the browser
        nextId = Items.Count == 0 ? 1 : Items.Max(d => d.Id) + 1;
    }

    public bool AnyActive => Items.Any(d => d.State == "progress");

    // Combined progress of running downloads (0..1); null when some size is unknown.
    public double? Progress
    {
        get
        {
            var running = Items.Where(d => d.State == "progress").ToList();
            if (running.Count == 0 || running.Any(d => d.Total <= 0)) return null;
            return (double)running.Sum(d => d.Received) / running.Sum(d => d.Total);
        }
    }

    public void Add(CoreWebView2DownloadOperation op)
    {
        var d = new Download
        {
            Id = nextId++, Name = System.IO.Path.GetFileName(op.ResultFilePath), Path = op.ResultFilePath, Url = op.Uri,
            Total = (long)(op.TotalBytesToReceive ?? 0), State = "progress", Started = DateTime.Now, Op = op, LastTick = DateTime.Now,
        };
        op.BytesReceivedChanged += (_, _) => d.Received = op.BytesReceived;
        op.StateChanged += (_, _) => { Update(d); Changed?.Invoke(); };
        Items.Insert(0, d);
        Changed?.Invoke();
    }

    void Update(Download d)
    {
        var op = d.Op;
        if (op == null) return;
        d.Received = op.BytesReceived;
        d.CanResume = op.CanResume;
        d.State = op.State switch
        {
            CoreWebView2DownloadState.Completed => "done",
            CoreWebView2DownloadState.InProgress => "progress",
            _ => op.InterruptReason switch
            {
                CoreWebView2DownloadInterruptReason.UserPaused => "paused",
                CoreWebView2DownloadInterruptReason.UserCanceled => "cancelled",
                _ => d.CanResume ? "paused" : "failed",
            },
        };
        if (d.State is "paused") d.Speed = 0;
        if (d.State is "done" or "cancelled" or "failed")
        {
            if (d.State == "done") { d.Total = d.Received; LastDone = DateTime.Now; }
            d.Finished = DateTime.Now;
            d.Speed = 0;
            d.Op = null;
            Save();
        }
    }

    // Called twice a second: smoothed download speed for the "time left" estimate.
    public void Tick()
    {
        var now = DateTime.Now;
        foreach (var d in Items.Where(d => d.State == "progress"))
        {
            double secs = (now - d.LastTick).TotalSeconds;
            if (secs <= 0) continue;
            double instant = (d.Received - d.LastBytes) / secs;
            d.Speed = d.Speed == 0 ? instant : d.Speed * 0.7 + instant * 0.3;
            d.LastBytes = d.Received;
            d.LastTick = now;
        }
    }

    public void Act(string action, int id)
    {
        if (action == "dl-clear") { Items.RemoveAll(d => d.Op == null); Save(); Changed?.Invoke(); return; }
        var d = Items.FirstOrDefault(x => x.Id == id);
        if (d == null) return;
        switch (action)
        {
            case "dl-pause": d.Op?.Pause(); break;
            case "dl-resume": if (d.Op?.CanResume == true) d.Op.Resume(); break;
            case "dl-cancel": d.Op?.Cancel(); break;
            case "dl-open":
                if (d.State == "done" && File.Exists(d.Path)) Process.Start(new ProcessStartInfo(d.Path) { UseShellExecute = true });
                break;
            case "dl-folder":
                if (File.Exists(d.Path)) Process.Start("explorer.exe", $"/select,\"{d.Path}\"");
                else if (Directory.Exists(System.IO.Path.GetDirectoryName(d.Path))) Process.Start("explorer.exe", $"\"{System.IO.Path.GetDirectoryName(d.Path)}\"");
                break;
            case "dl-remove": if (d.Op == null) { Items.Remove(d); Save(); } break;
        }
        Changed?.Invoke();
    }

    public string ToJson() => JsonSerializer.Serialize(Items, Json);

    void Save()
    {
        try
        {
            var tmp = historyFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Items.Where(d => d.Op == null).Take(200), Json));
            File.Move(tmp, historyFile, true);
        }
        catch (IOException) { } // history is a convenience; a failed write must not break downloading
    }
}

// Toolbar button: a ring that fills as downloads progress, spins when the size is unknown, flashes green when done.
class DownloadRing : Control
{
    public Color Track, Fill, Glyph;
    public bool Active, Flash;
    public double? Progress;
    float spin;
    readonly System.Windows.Forms.Timer anim = new() { Interval = 30 };
    static readonly Color Done = Color.FromArgb(0x06, 0xd6, 0xa0);
    static readonly Font GlyphFont = new("Segoe UI Symbol", 9, FontStyle.Bold);

    public DownloadRing()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        Size = new Size(36, 34);
        Margin = new Padding(1);
        Cursor = Cursors.Hand;
        anim.Tick += (_, _) => { spin = (spin + 9) % 360; Invalidate(); };
    }

    public void Set(bool active, double? progress, bool flash)
    {
        if (Active == active && Progress == progress && Flash == flash) return;
        (Active, Progress, Flash) = (active, progress, flash);
        anim.Enabled = active && progress == null;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        var r = new RectangleF(Width / 2f - 11, Height / 2f - 11, 22, 22);
        using var track = new Pen(Track, 3);
        g.DrawEllipse(track, r);
        using var fill = new Pen(Flash ? Done : Fill, 3) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        if (Flash) g.DrawEllipse(fill, r);
        else if (Active && Progress is double p) g.DrawArc(fill, r, -90, (float)Math.Max(p * 360, 6));
        else if (Active) g.DrawArc(fill, r, spin - 90, 100);
        TextRenderer.DrawText(g, Flash ? "✓" : "↓", GlyphFont, Rectangle.Round(r),
            Flash ? Done : Glyph, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    protected override void OnMouseEnter(EventArgs e) { BackColor = Track; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { BackColor = Parent.BackColor; Invalidate(); base.OnMouseLeave(e); }
}
