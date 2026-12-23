using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

// Ad and tracker blocker. The list becomes a declarative rule set that the engine checks by itself while loading,
// so no code of ours runs per request and nothing stays in memory when it is off.
class Blocker
{
    const string Name = "RazzbarOS Bloqueador";
    class Saved { public bool On { get; set; } public SortedSet<string> Allowed { get; set; } = new(); public string Applied { get; set; } }

    readonly string folder, file;
    readonly Saved saved = new();

    public Blocker(string dataDir)
    {
        folder = Path.Combine(dataDir, "blocker");
        file = Path.Combine(dataDir, "blocker.json");
        try { if (File.Exists(file)) saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(file)) ?? new(); }
        catch (Exception) { } // damaged settings: back to off
    }

    public bool On { get => saved.On; set => saved.On = value; }
    public bool Allows(string site) => saved.Allowed.Contains(site);
    public void Toggle(string site) { if (!saved.Allowed.Remove(site)) saved.Allowed.Add(site); }

    // Brings the engine in line with the settings; does nothing when it already is.
    public async Task Apply(CoreWebView2Profile profile)
    {
        var wanted = saved.On ? Updater.Current + "|" + string.Join(",", saved.Allowed) : null;
        if (wanted == saved.Applied) return;
        foreach (var old in await profile.GetBrowserExtensionsAsync())
            if (old.Name == Name) await old.RemoveAsync();
        if (saved.On)
        {
            await Task.Run(() =>
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, "manifest.json"), JsonSerializer.Serialize(new
                {
                    manifest_version = 3, name = Name, version = Updater.Current.ToString(3), permissions = new[] { "declarativeNetRequest" },
                    declarative_net_request = new { rule_resources = new[] { new { id = "ads", enabled = true, path = "rules.json" } } },
                }));
                File.WriteAllText(Path.Combine(folder, "rules.json"), Rules(File.ReadLines(Path.Combine(AppContext.BaseDirectory, "blocklist.txt")), saved.Allowed));
            });
            await profile.AddBrowserExtensionAsync(folder);
        }
        saved.Applied = wanted;
        File.WriteAllText(file, JsonSerializer.Serialize(saved));
    }

    // Blocks the listed domains when another site loads them; allowed sites are left alone entirely.
    public static string Rules(IEnumerable<string> list, ICollection<string> allowed)
    {
        var rules = new List<object>
        {
            new { id = 1, priority = 1, action = new { type = "block" }, condition = new { domainType = "thirdParty", requestDomains = list.Where(l => l != "" && l[0] != '#') } },
        };
        if (allowed.Count > 0) // an empty list would be refused by the engine
            rules.Add(new { id = 2, priority = 2, action = new { type = "allowAllRequests" }, condition = new { requestDomains = allowed, resourceTypes = new[] { "main_frame" } } });
        return JsonSerializer.Serialize(rules);
    }

#if DEBUG
    public static void SelfCheck()
    {
        var list = new[] { "# note", "ads.com", "" };
        var all = JsonDocument.Parse(Rules(list, new List<string>())).RootElement;
        var some = JsonDocument.Parse(Rules(list, new List<string> { "good.com" })).RootElement;
        System.Diagnostics.Trace.Assert(all.GetArrayLength() == 1 && all[0].GetProperty("condition").GetProperty("requestDomains").GetArrayLength() == 1, "comments and blank lines are not domains");
        System.Diagnostics.Trace.Assert(some.GetArrayLength() == 2 && some[1].GetProperty("priority").GetInt32() > some[0].GetProperty("priority").GetInt32(), "an allowed site wins over the list");
    }
#endif
}
