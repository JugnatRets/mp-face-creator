#if DEBUG
using System.Net;
#endif
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace MpFaceCreator;

static class Program
{
    /// <summary>Debug builds take options: --game &lt;folder&gt;, --data &lt;folder&gt;, --outfits &lt;folder&gt;, --web &lt;folder&gt;, and --serve &lt;port&gt; to run without a window. Release builds have none of them.</summary>
    [STAThread]
    static void Main(string[] args)
    {
        var web = Path.Combine(AppContext.BaseDirectory, "web");
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MpFaceCreator");
        string? game = null, outfits = null;
#if DEBUG
        string? Option(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        web = Option("--web") ?? web; data = Option("--data") ?? data; game = Option("--game"); outfits = Option("--outfits");
        if (Option("--serve") is { } port) { Serve(new Backend(web, data, null, game, outfits), int.Parse(port)).GetAwaiter().GetResult(); return; }
#endif
        ApplicationConfiguration.Initialize();
        Application.Run(new MainWindow(web, data, game, outfits));
    }

#if DEBUG
    /// <summary>Development only: same pages and requests over http://localhost.</summary>
    static async Task Serve(Backend backend, int port)
    {
        using var http = new HttpListener();
        http.Prefixes.Add($"http://localhost:{port}/");
        http.Start();
        while (true)
        {
            var context = await http.GetContextAsync();
            _ = Task.Run(async () =>
            {
                // Other websites can reach localhost too: only answer pages served from here.
                var origin = context.Request.Headers["Origin"];
                var reply = origin != null && origin != $"http://localhost:{port}"
                    ? new Reply(403, "text/plain", []) : await backend.Handle(context.Request.HttpMethod, context.Request.RawUrl!, context.Request.InputStream);
                try
                {
                    context.Response.StatusCode = reply.Status; context.Response.ContentType = reply.ContentType;
                    context.Response.Headers["Cache-Control"] = "no-store";
                    await context.Response.OutputStream.WriteAsync(reply.Body); context.Response.Close();
                }
                catch (HttpListenerException) { }   // the page went away
            });
        }
    }
#endif
}

sealed class MainWindow : Form, IDialogs
{
    const string Host = "https://mpface.app";
    readonly WebView2 view = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(23, 24, 26), Visible = false };
    readonly Label starting = new() { Dock = DockStyle.Fill, Text = "Starting…", TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.FromArgb(169, 168, 164), Font = new Font("Segoe UI", 11) };
    readonly Backend backend;

    public MainWindow(string web, string data, string? game, string? outfits)
    {
        Text = "MP Face Creator"; BackColor = Color.FromArgb(23, 24, 26);
        using (var icon = typeof(MainWindow).Assembly.GetManifestResourceStream("app.ico")!) Icon = new Icon(icon);
        ClientSize = new Size(1360, 860); MinimumSize = new Size(960, 640); StartPosition = FormStartPosition.CenterScreen;
        backend = new Backend(web, data, this, game, outfits);
        Controls.Add(view); Controls.Add(starting);
        int dark = 1; _ = DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));   // dark title bar
        Load += async (_, _) => await Start(data);
        FormClosing += (_, e) =>
        {
            if (backend.Dirty && MessageBox.Show(this, "This face has changes you haven't saved. Close anyway?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) e.Cancel = true;
        };
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    async Task Start(string data)
    {
        try
        {
            await view.EnsureCoreWebView2Async(await CoreWebView2Environment.CreateAsync(null, Path.Combine(data, "webview")));
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(this, "This app needs Microsoft's WebView2 Runtime. Install it from Microsoft's site, then start the app again.", Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close(); return;
        }
        var core = view.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false; core.Settings.IsStatusBarEnabled = false; core.Settings.IsZoomControlEnabled = false;
#if !DEBUG
        core.Settings.AreDevToolsEnabled = false; core.Settings.AreBrowserAcceleratorKeysEnabled = false;   // no inspector, and no F5, which would drop an unsaved face
#endif
        core.AddWebResourceRequestedFilter(Host + "/*", CoreWebView2WebResourceContext.All);
        core.NavigationStarting += (_, e) => { if (!e.Uri.StartsWith(Host + "/")) e.Cancel = true; };
        core.WebResourceRequested += async (_, e) =>
        {
            using var wait = e.GetDeferral();
            await Task.Yield();   // leave the event handler first: file dialogs can't open from inside it
            var reply = await backend.Handle(e.Request.Method, e.Request.Uri[Host.Length..], e.Request.Content);
            e.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(reply.Body), reply.Status, reply.Status == 200 ? "OK" : "Error", $"Content-Type: {reply.ContentType}\nCache-Control: no-store");
        };
        core.NavigationCompleted += (_, _) => { view.Visible = true; starting.Visible = false; };
        core.Navigate(Host + "/");
    }

    public string? PickGameFolder(string? current)
    {
        using var d = new FolderBrowserDialog { Description = "Pick the folder GTA V (Legacy) is installed in", UseDescriptionForTitle = true, InitialDirectory = current ?? "" };
        return d.ShowDialog(this) == DialogResult.OK ? d.SelectedPath : null;
    }

    public string[] PickHeadPacks(string? folder)
    {
        using var d = new FolderBrowserDialog { Description = "Pick one or more dlcpacks that have MP heads", UseDescriptionForTitle = true, InitialDirectory = folder ?? "", Multiselect = true, ShowNewFolderButton = false };
        return d.ShowDialog(this) == DialogResult.OK ? d.SelectedPaths : [];
    }

    public string? OpenOutfit(string? folder)
    {
        using var d = new OpenFileDialog { Title = "Open a Menyoo outfit", Filter = "Menyoo outfits (*.xml)|*.xml", InitialDirectory = folder ?? "" };
        return d.ShowDialog(this) == DialogResult.OK ? d.FileName : null;
    }

    public string? SaveOutfit(string? folder, string name)
    {
        using var d = new SaveFileDialog { Title = "Save as a Menyoo outfit", Filter = "Menyoo outfits (*.xml)|*.xml", InitialDirectory = folder ?? "", FileName = name, OverwritePrompt = true };
        return d.ShowDialog(this) == DialogResult.OK ? d.FileName : null;
    }
}
