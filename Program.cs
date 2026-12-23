using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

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
        if (args.Length == 3 && args[0] == "--update") { Updater.Apply(args[1], int.Parse(args[2])); return; }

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
        Updater.SelfCheck();
        Blocker.SelfCheck();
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
