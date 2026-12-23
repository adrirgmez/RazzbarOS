using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

record Release(Version Version, string Url, string Digest);

// Finds new versions on GitHub and installs them. A running program can't replace its own files, so the
// downloaded copy is started with --update: it waits for this one to close, copies itself over it and opens it.
static class Updater
{
    public const string DownloadPage = "https://github.com/adrirgmez/RazzbarOS/releases/latest";
#if DEBUG
    static readonly string Feed = Environment.GetEnvironmentVariable("RAZZBAROS_FEED"); // test builds only check a test feed
#else
    static readonly string Feed = "https://api.github.com/repos/adrirgmez/RazzbarOS/releases/latest";
#endif
    public static readonly Version Current = Assembly.GetExecutingAssembly().GetName().Version;
    static readonly HttpClient http = new() { DefaultRequestHeaders = { { "User-Agent", "RazzbarOS" } } };

    // The newer release, or null when up to date or offline.
    public static async Task<Release> Check(string workDir)
    {
        try { if (Directory.Exists(workDir)) Directory.Delete(workDir, true); } catch (Exception) { } // left by the last update
        if (Feed == null) return null;
        try { return Parse(await http.GetStringAsync(Feed), Current); }
        catch (Exception) { return null; } // no connection: ask again next time the browser opens
    }

    public static Release Parse(string json, Version current)
    {
        using var doc = JsonDocument.Parse(json);
        if (!Version.TryParse(doc.RootElement.GetProperty("tag_name").GetString().TrimStart('v'), out var version) || version <= current) return null;
        foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
            if (a.GetProperty("name").GetString() == "RazzbarOS-windows.zip")
                return new Release(version, a.GetProperty("browser_download_url").GetString(), a.GetProperty("digest").GetString());
        return null; // published but its zip isn't uploaded yet
    }

    // Downloads and unpacks the release and starts it as updater; the caller must then close the browser.
    public static async Task Install(Release r, string workDir, Action<int> progress)
    {
        using (File.Create(Path.Combine(AppContext.BaseDirectory, "update.tmp"), 1, FileOptions.DeleteOnClose)) { } // fail now if the folder is read-only
        if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
        Directory.CreateDirectory(workDir);
        var zip = Path.Combine(workDir, "new.zip");

        using (var res = await http.GetAsync(r.Url, HttpCompletionOption.ResponseHeadersRead))
        {
            res.EnsureSuccessStatusCode();
            long total = res.Content.Headers.ContentLength ?? 0, done = 0;
            await using var from = await res.Content.ReadAsStreamAsync();
            await using var to = File.Create(zip);
            var buffer = new byte[1 << 17];
            for (int n; (n = await from.ReadAsync(buffer)) > 0;)
            {
                await to.WriteAsync(buffer.AsMemory(0, n));
                done += n;
                if (total > 0) progress((int)(done * 100 / total));
            }
        }

        var exe = Path.Combine(workDir, "RazzbarOS", "RazzbarOS.exe");
        await Task.Run(() =>
        {
            using (var f = File.OpenRead(zip))
                if (!("sha256:" + Convert.ToHexString(SHA256.HashData(f))).Equals(r.Digest, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("La descarga está dañada.");
            ZipFile.ExtractToDirectory(zip, workDir);
        });
        Process.Start(new ProcessStartInfo(exe) { ArgumentList = { "--update", AppContext.BaseDirectory, Environment.ProcessId.ToString() } }).Dispose();
    }

    // Runs in the downloaded copy.
    public static void Apply(string target, int oldProcess)
    {
        try
        {
            try { using var old = Process.GetProcessById(oldProcess); if (!old.WaitForExit(60000)) throw new IOException("RazzbarOS sigue abierto."); }
            catch (ArgumentException) { } // already closed
            CopyOver(AppContext.BaseDirectory, target);
        }
        catch (Exception e)
        {
            MessageBox.Show("No se ha podido actualizar; sigues con la versión anterior.\n\n" + e.Message, "RazzbarOS");
        }
        Process.Start(new ProcessStartInfo(Path.Combine(target, "RazzbarOS.exe")) { WorkingDirectory = target })?.Dispose();
    }

    // All or nothing: replaced files are kept as .old until every copy has worked, and put back if one fails.
    public static void CopyOver(string source, string target)
    {
        var moved = new List<string>();
        var added = new List<string>();
        try
        {
            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                var dest = Path.Combine(target, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                if (File.Exists(dest)) { Retry(() => File.Move(dest, dest + ".old", true)); moved.Add(dest); }
                else added.Add(dest);
                Retry(() => File.Copy(file, dest, true));
            }
        }
        catch (Exception)
        {
            // One file that can't be undone must not stop the rest from being restored.
            foreach (var f in moved) try { Retry(() => File.Move(f + ".old", f, true)); } catch (Exception) { }
            foreach (var f in added) try { File.Delete(f); } catch (Exception) { }
            throw;
        }
        foreach (var f in moved) try { File.Delete(f + ".old"); } catch (Exception) { } // harmless leftover
    }

    // An antivirus or the closing browser can hold a file for a moment.
    static int retries = 20;
    static void Retry(Action a)
    {
        for (int i = 0; ; i++)
            try { a(); return; }
            catch (Exception e) when (i < retries && (e is IOException or UnauthorizedAccessException)) { Thread.Sleep(250); }
    }

#if DEBUG
    public static void SelfCheck()
    {
        const string json = "{\"tag_name\":\"v1.10.0\",\"assets\":[{\"name\":\"RazzbarOS-windows.zip\",\"browser_download_url\":\"u\",\"digest\":\"d\"}]}";
        Debug.Assert(Parse(json, new Version(1, 9, 0, 0))?.Url == "u"); // 1.10 is newer than 1.9
        Debug.Assert(Parse(json, new Version(1, 10, 0, 0)) == null);

        var root = Directory.CreateTempSubdirectory().FullName;
        string src = Directory.CreateDirectory(Path.Combine(root, "src")).FullName, dst = Directory.CreateDirectory(Path.Combine(root, "dst")).FullName;
        File.WriteAllText(Path.Combine(src, "a"), "new"); File.WriteAllText(Path.Combine(src, "b"), "new");
        File.WriteAllText(Path.Combine(dst, "a"), "old");
        Directory.CreateDirectory(Path.Combine(dst, "b")); // a folder in the way makes the second copy fail
        retries = 0;
        try { CopyOver(src, dst); Debug.Fail("should have failed"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        retries = 20;
        Debug.Assert(File.ReadAllText(Path.Combine(dst, "a")) == "old"); // rolled back
        Directory.Delete(Path.Combine(dst, "b"));
        CopyOver(src, dst);
        Debug.Assert(File.ReadAllText(Path.Combine(dst, "a")) == "new" && Directory.GetFiles(dst).Length == 2);
        Directory.Delete(root, true);
    }
#endif
}
