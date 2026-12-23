using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

class Visit
{
    public int Id { get; set; }
    public string Url { get; set; }
    public string Title { get; set; } = "";
    public DateTime At { get; set; }
}

// Pages visited, newest first (history.json).
class History
{
    const int Max = 5000;
    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    readonly string file;
    readonly List<Visit> items = new();
    int nextId;
    bool dirty;

    public History(string file)
    {
        this.file = file;
        try
        {
            if (File.Exists(file)) items.AddRange(JsonSerializer.Deserialize<List<Visit>>(File.ReadAllText(file), Json) ?? new());
        }
        catch (Exception) { } // a damaged history only costs the list, never the browser
        nextId = items.Count == 0 ? 1 : items.Max(v => v.Id) + 1;
    }

    public void Add(string url)
    {
        if (!url.StartsWith("http://") && !url.StartsWith("https://")) return;
        dirty = true;
        if (items.Count > 0 && items[0].Url == url) { items[0].At = DateTime.Now; return; }
        items.Insert(0, new Visit { Id = nextId++, Url = url, At = DateTime.Now });
        if (items.Count > Max) items.RemoveAt(Max);
    }

    // The title arrives after the address.
    public void SetTitle(string url, string title)
    {
        var v = items.Find(x => x.Url == url);
        if (v == null || v.Title == title) return;
        v.Title = title;
        dirty = true;
    }

    public void Remove(int id) { items.RemoveAll(v => v.Id == id); dirty = true; Save(); }
    public void Clear() { items.Clear(); dirty = true; Save(); }

    public string ToJson() => JsonSerializer.Serialize(items, Json);

    // Called every few seconds and on exit, so browsing doesn't write the file on every click.
    public void Save()
    {
        if (!dirty) return;
        try
        {
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, ToJson());
            File.Move(tmp, file, true);
            dirty = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // retried on the next save
    }
}
