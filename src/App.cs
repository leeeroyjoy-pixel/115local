using System.Windows;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Web.WebView2.Core;
using System.Diagnostics;
namespace Local115;

partial class MainWindow : Window
{
    WebView2 view = new();
    Library library = null!;
    CoreWebView2 Core => view.CoreWebView2;
    CancellationTokenSource? task;
    readonly bool verify;
    readonly string origin = "https://wall.local115.invalid";
    readonly string report = Paths.Data("ui-test.txt");
    bool ready;
    bool argsTidyScreen => verify && Environment.GetCommandLineArgs().Contains("--tidy-screen");
    bool argsWikiScreen => verify && Environment.GetCommandLineArgs().Contains("--wiki-screen");
    bool argsCloudScreen => Environment.GetCommandLineArgs().Contains("--cloud-screen");
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    public MainWindow(bool test, Task<(Library, string)> loading)
    {
        SourceInitialized += (_, _) => { try { int on = 1; DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(this).Handle, 20, ref on, 4); } catch { } };
        verify = test;
        Title = "115 Local   ·   私人电影库   ·   1.9.3"; Width = 1480; Height = 945; MinWidth = 970; MinHeight = 650;
        var area = SystemParameters.WorkArea; Width = Math.Min(Width, area.Width * 0.94); Height = Math.Min(Height, area.Height * 0.94);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(Color.FromRgb(13, 16, 24)); Content = view;
        if (verify) { ShowInTaskbar = false; Opacity = 0; ShowActivated = false; }
        Loaded += OnLoaded;
        async void OnLoaded(object sender, RoutedEventArgs args)
        {
            Loaded -= OnLoaded;
            try { await Start(loading); } catch (Exception e) { Paths.Log("startup " + e.GetType().Name + " " + e.HResult); if (verify) File.WriteAllText(report, e.GetType().Name); else MessageBox.Show("启动失败，请检查 WebView2、数据目录及所需运行时。\n" + e.GetType().Name); Close(); }
        }
        Closing += (_, _) => { task?.Cancel(); ready = false; view.Dispose(); };
    }
    async Task Start(Task<(Library, string)> loading)
    {
        var env = await CoreWebView2Environment.CreateAsync(null, Paths.Cache(verify ? "ui-check" : "browser"));
        view.DefaultBackgroundColor = System.Drawing.Color.FromArgb(13, 16, 24);
        await view.EnsureCoreWebView2Async(env);
        Core.Settings.AreDevToolsEnabled = false; Core.Settings.AreDefaultContextMenusEnabled = false; Core.Settings.IsStatusBarEnabled = false;
        Core.Settings.IsZoomControlEnabled = false; Core.Settings.IsBuiltInErrorPageEnabled = false;
        Core.AddWebResourceRequestedFilter(origin + "/*", CoreWebView2WebResourceContext.All);
        Core.NavigationStarting += (_, e) => { if (!e.Uri.StartsWith(origin + "/index.html")) e.Cancel = true; };
        Core.NewWindowRequested += (_, e) => e.Handled = true;
        Core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        Core.DownloadStarting += (_, e) => e.Cancel = true;

        Core.WebResourceRequested += async (_, e) =>
        {
            var request = new Uri(e.Request.Uri);
            var page = request.AbsolutePath.TrimStart('/');
            if (page is "index.html" or "style.css" or "app.js" or "start.js" or "cloud.js" or "cloud.css" or "wiki.css" or "wiki.js" or "genres.js" or "genres.css" or "live.js" or "live.css" or "account.js" or "queue.css" or "tidy.css" or "tidy.js" or "tag-labels.js")
            {
                string type = page.EndsWith(".html") ? "text/html" : page.EndsWith(".css") ? "text/css" : "text/javascript";
                var file = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "ui", page));
                e.Response = env.CreateWebResourceResponse(new MemoryStream(file), 200, "OK", "Content-Type: " + type + "; charset=utf-8\r\nCache-Control: no-store"); return;
            }
            if (!page.StartsWith("pic/")) { e.Response = env.CreateWebResourceResponse(null, 404, "Missing", ""); return; }
            var hold = e.GetDeferral();
            try
            {
                var uri = new Uri(e.Request.Uri); var a = uri.AbsolutePath.Split('/');
                string key = Uri.UnescapeDataString(a[3]); byte[]? data = null; string mime = "image/jpeg";
                if (a[2] == "preview" && int.TryParse(key, out int idx) && plan?.rows.FirstOrDefault(p => p.id == idx)?.movie is Movie image) { data = await Task.Run(() => Pictures.Get(image)); }
                else if (a[2] == "actor") { data = await Task.Run(() => library.Avatar(key)); mime = data is [255, 216, ..] ? "image/jpeg" : data is [137, 80, ..] ? "image/png" : "image/webp"; }
                else if (wikiImages.TryGetValue(key, out var wikiMovie)) data = await Task.Run(() => Pictures.Get(wikiMovie, a[2] != "full"));
                else if (library.all.TryGetValue(key, out var movie)) data = await Task.Run(() => Pictures.Get(movie, a[2] != "full"));
                if (data != null && ready) e.Response = env.CreateWebResourceResponse(new MemoryStream(data), 200, "OK", "Content-Type: " + mime + "\r\nCache-Control: no-store");
                else if (ready) e.Response = env.CreateWebResourceResponse(null, 404, "Missing", "");
            }
            catch (Exception ex) { Paths.Log("image " + ex.GetType().Name); }
            finally { try { hold.Complete(); } catch { } }
        };
        (library, initialWall) = await loading; ready = true; InitCloud(); InitFeeds(); _ = Task.Run(LimitCache);
        library.ReactionChanged += (key, value) => Send("reaction", new { key, value });
        Core.WebMessageReceived += async (_, e) =>
        {
            if (!ready || !e.Source.StartsWith(origin + "/index.html")) return;
            try { using var json = JsonDocument.Parse(e.WebMessageAsJson); await Handle(json.RootElement.Clone()); }
            catch (Exception err) { Paths.Log("command " + err.GetType().Name); Send("error", err.GetType() == typeof(Exception) ? err.Message : "操作失败，请检查本地数据或网络后重试"); }
        };
        Core.Navigate(origin + "/index.html" + (verify ? (argsTidyScreen ? "?test=1&tidy=1" : argsWikiScreen ? "?test=1&wiki=1" : argsCloudScreen ? "?test=1&cloud=1" : "?test=1") : ""));
        if (verify) { await Task.Delay(30000); if (ready) { File.WriteAllText(report, "timeout"); Close(); } }
    }
    void Send(string op, object? data = null)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.InvokeAsync(() => Send(op, data)); return; }
        if (ready) Core.PostWebMessageAsJson(JsonSerializer.Serialize(new { op, data }));
    }
    // This JSON goes directly to WebView2's JSON API, never into script or HTML.
    static readonly JsonSerializerOptions wallJson = new() {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    static object Card(Movie m)
    {
        var t = m.meta;
        return new {
            m.key, m.code, m.manual, m.candidates, m.custom, m.aliases,
            meta = t == null ? null : new { t.mid, t.title, t.zh, t.duration, t.date, t.studio, t.director, t.series, t.label, t.cast, t.actors, t.tags },
            files = m.files.Select(f => new { f.id, f.name, f.path, f.bytes, f.part, f.ltx, f.marks })
        };
    }
    string? initialWall;
    internal static string WallMessage(Library library)
    {
        var list = library.all.Values.Select(Card);
        var data = new { list, reactions = library.Reactions, uiLanguage = System.Globalization.CultureInfo.CurrentUICulture.Name, profile = library.Get("wikiProfile") ?? "{}", settings = library.Get("settings") ?? "{}", user = library.Get("user") ?? "{}", history = library.Get("history") ?? "{}", signed = Drive.Signed, device = library.Get("login-device") ?? "linux", date = library.Status, total = library.videos.Count };
        return JsonSerializer.Serialize(new { op = "data", data }, wallJson);
    }
    void Snapshot()
    {
        if (ready) Core.PostWebMessageAsJson(WallMessage(library));
    }
    void RefreshCard(string key, bool coverOnly = false)
    {
        if (!library.all.TryGetValue(key, out var movie)) { Snapshot(); return; }
        wikiVersion++;
        displayedFilter = null;
        Send("card", new { movie = Card(movie), coverOnly });
    }
    static int CacheLimit(string json)
    {
        using var p = JsonDocument.Parse(json);
        return p.RootElement.TryGetProperty("limit", out var v) && v.TryGetInt32(out var i) && i >= 0 ? i : 5;
    }
    void LimitCache()
    {
        try { Pictures.Trim(CacheLimit(library.Get("settings") ?? "{}")); }
        catch (Exception e) { Paths.Log("cache " + e.GetType().Name); }
    }
    Dictionary<string,object>? history;
    void Save(Video f, double t, double d)
    {
        // Keep the existing on-disk format readable by 1.8 and its backup tools.
        history ??= JsonSerializer.Deserialize<Dictionary<string,object>>(library.Get("history") ?? "{}")!;
        var entry = new { time = t, duration = d, at = DateTimeOffset.Now.ToUnixTimeMilliseconds() };
        history[f.id] = entry;
        library.Set("history", JsonSerializer.Serialize(history));
        Send("progressEntry", new { f.id, entry });
    }
    async Task Handle(JsonElement req)
    {
        string V(string p) => req.TryGetProperty(p, out var value) ? value.ToString() : "";
        var op = V("op"); var key = V("key"); var arg = V("value");
        if (op == "init")
        {
            Core.PostWebMessageAsJson(initialWall ?? WallMessage(library));
            initialWall = null;
            DraftStatus(); return;
        }
        if (op is "draftAdd" or "draftRemove" or "draftList") { ChangeDraft(op, key, arg); return; }
        if (op == "tested" && verify)
        {
            await Task.Delay(500);
            using (var output = File.Create(Paths.Data(argsTidyScreen ? "tidy-screen.png" : argsWikiScreen ? "wiki-screen.png" : argsCloudScreen ? "cloud-screen.png" : "ui-test.png"))) await Core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, output);
            File.WriteAllText(report, arg); Close(); return;
        }
        if (op == "feed" && key == "status") { PushStatus(); return; }
        if (op == "wikiFacets") { var matches = await Task.Run(() => Wiki.Lookup(key, arg)); Send("facetOptions", new { key, arg, matches }); return; }
        if (op == "wikiRead") { await WikiRead(req, key, arg); return; }
        if (op == "wikiBatch") { await WikiBatchDownload(key); return; }
        if (verify)
        {
            if (op is "tidyBrowse" or "tidyScan" or "tidyPlan" or "tidyApply" or "tidyHistory" or "tidyUndo") { await Organize(op, key, arg); return; }
            if (op == "cloudPreview" && key == "drafts" && Queue.Items.Count > 0)
            {
                var stage = Queue.Items.ToList();
                plan = new CloudPlan(library, string.Join("\n", stage.Select(d => Drafts.Check(d)?.url ?? "invalid")), [], [], stage);
                Send("cloudDest", new { items = new[] { new Destination("42", "/云下载") }, id = "42" });
                Send("cloudPlan", new { plan.ticket, plan.rows, quota = 20, total = 20 }); Send("cloudEnd"); return;
            }
            if (op == "wikiAdd" && int.TryParse(key, out int work) && int.TryParse(arg, out int rid) && wikiChoices.Contains((work, rid)))
            {
                var entry = Wiki.Resolve(work, rid);
                var mock = await Wiki.Submit(entry, new("42", "/云下载"), [], (url, id) => Task.FromResult(new CloudReply(id == "42" && url == entry.url, "test", "")));
                Send("wikiResult", new { key, arg, message = "模拟提交", ok = mock.ok, unknown = false });
            }
            return;
        }
        if (op == "mosaic") { OpenMosaic(req); return; }
        if (op == "login") { await Login115(key, arg); return; }
        if (op.StartsWith("tidy")) { await Organize(op, key, arg); return; }
        if (op == "cancelLogin") { if (loginId == key) task?.Cancel(); return; }
        if (op == "wikiTool") { await Tools(key, arg, req); return; }
        if (op == "feed") { await Feed(key, arg, req); return; }
        if (op == "update") { await Feed("works", arg, req); return; }
        if (op == "wikiProfile") { if (arg.Length <= 5000000) library.Set("wikiProfile", arg); else Send("toast", "资料过长，未保存"); return; }
        if (op == "wikiAdd") { await WikiAdd(key, arg); return; }
        if (op.StartsWith("cloud"))
        {
            try { await CloudCommand(op, key, arg, req); }
            catch (Exception err) { Send("cloudFail", err.GetType() == typeof(Exception) ? err.Message : "请求未成功，请检查网络、登录或稍后重试"); }
            return;
        }
        if (op == "cancel") { task?.Cancel(); return; }
        if (op == "user" || op == "settings")
        {
            if (arg.Length >= 5000000) return;
            bool trim = op == "settings" && CacheLimit(library.Get(op) ?? "{}") != CacheLimit(arg);
            library.Set(op, arg);
            if (trim) _ = Task.Run(LimitCache);
            return;
        }
        if (op == "clearHistory") { library.Set("history", "{}"); history = null; Send("history", new { }); return; }
        if (op == "lookup") { Send("results", library.Find(arg)); return; }
        if (op == "retry") { Pictures.Retry(); Send("refresh"); return; }
        if (op == "openCache") { Process.Start(new ProcessStartInfo(Paths.Cache("full")) { UseShellExecute = true }); return; }
        if (op == "backup") { library.Backup(); Send("toast", "本地片库已备份到 backups 目录"); return; }
        if (op is "sync" or "deep" or "cache")
        {
            if (task != null) { Send("toast", "已有任务进行中"); return; }
            task = new(); var ct = task.Token;
            void Report(string t) => Send("progress", t);
            try
            {
                Report("正在连接…");
                if (op == "sync" || op == "deep")
                {
                    var next = await Drive.Scan(library, Report, ct, op == "deep"); ct.ThrowIfCancellationRequested();
                    await Task.Run(() => { library.Backup(); library.Set("snapshot", JsonSerializer.Serialize(next)); library.Set("synced", DateTime.Now.ToString("yyyy-MM-dd HH:mm")); library.Load(); }); Send("toast", "已完成只读同步");
                }
                if (op == "cache")
                {
                    Pictures.Retry(); var list = library.all.Values.Where(m => m.meta != null && m.covers.Length > 0 && !m.custom).ToArray();
                    int n = 0, ok = 0;
                    await Parallel.ForEachAsync(list, new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = ct }, async (m, t) =>
                    {
                        if (await Pictures.Get(m) != null) Interlocked.Increment(ref ok);
                        var i = Interlocked.Increment(ref n); if (i % 5 == 0 || i == list.Length) Report($"缓存封面 {i} / {list.Length}"); await Task.Delay(350, t);
                    });
                    await Task.Run(LimitCache); Send("refresh"); Send("toast", $"可用 {ok} 张，未取到 {list.Length - ok} 张");
                }
                if (op != "cache") Snapshot();
            }
            catch (OperationCanceledException) { Send("toast", ct.IsCancellationRequested ? "已取消" : "连接超时"); }
            finally { task.Dispose(); task = null; Send("progress", ""); }
            return;
        }
        if (!library.all.TryGetValue(key, out var m)) return;
        if (op == "assign" && task == null) { await Task.Run(() => library.Assign(key, arg)); RefreshCard(key); return; }
        if (op == "nfo" && task == null)
        {
            var p = new Microsoft.Win32.OpenFileDialog { Filter = "本地影片资料|*.nfo;*.xml" };
            if (p.ShowDialog() == true) { await Task.Run(() => library.ImportNfo(key, p.FileName)); RefreshCard(key); }
            return;
        }
        if (op == "cover")
        {
            var p = new Microsoft.Win32.OpenFileDialog { Filter = "图片|*.jpg;*.jpeg;*.png;*.bmp" };
            if (p.ShowDialog() == true) { if (new FileInfo(p.FileName).Length > 20 * 1024 * 1024) throw new Exception("封面文件请小于 20 MB"); File.WriteAllBytes(Pictures.Custom(key), Pictures.Shrink(File.ReadAllBytes(p.FileName), 1200)); m.custom = true; RefreshCard(key, true); }
            return;
        }
        if (op == "resetCover") { if (m.custom) File.Delete(Pictures.Custom(key)); m.custom = false; RefreshCard(key, true); return; }
        if (op == "folder")
        {
            var f = m.files.FirstOrDefault(x => x.id == arg) ?? m.files.First();
            if (f.parent_id.All(char.IsDigit)) Process.Start(new ProcessStartInfo("https://115.com/?cid=" + f.parent_id + "&offset=0&mode=wangpan") { UseShellExecute = true }); return;
        }
        if (op == "play")
        {
            if (!m.files.Any(f => f.id == arg)) return;
            double seconds = req.TryGetProperty("seconds", out var v) && v.TryGetDouble(out double t) ? Math.Clamp(t, 0, 86400) : 0;
            new Player(library, m, arg, seconds, Save) { Owner = this }.Show();
        }
    }
}
class App : Application
{
    [STAThread]
    public static int Main(string[] args)
    {
        foreach (var dir in new[] { "cache/thumb", "cache/full", "logs", "backups" }) Directory.CreateDirectory(Path.Combine(Paths.Root, dir));
        // File parsing and cover generation share more than the default 15 regex slots.
        System.Text.RegularExpressions.Regex.CacheSize = 64;
        SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
        if (args is ["--install-base", var folder]) return FirstRun.Initialize(folder);
        if (args.Contains("--init-empty")) return FirstRun.Initialize();
        Directory.CreateDirectory(Paths.Data("covers"));
        if (args.Contains("--tidy-test") || args.Contains("--tidy-read-test")) return TidyTest.Run(args.Contains("--tidy-read-test")).GetAwaiter().GetResult();
        if (args.Contains("--mosaic-test")) return Mosaic.Test(args.Contains("--render-grid"), args.Contains("--small-pool"));
        if (args.Contains("--offline-feed-test")) return LiveStore.OfflineTest();
        if (args.Contains("--fill-translations")) return LiveStore.Fill().GetAwaiter().GetResult();
        if (args.Contains("--feed-first")) return LiveStore.First().GetAwaiter().GetResult();
        if (args.Contains("--qr-test"))
        {
            string path = Paths.Data("qr-test.txt"); File.WriteAllText(path, "");
            try { Drive.CheckQr().GetAwaiter().GetResult(); return 0; }
            catch (Exception ex) { File.AppendAllText(path, "FAIL " + ex.GetType().Name); return 1; }
        }
        if (args.Contains("--wiki-test"))
        {
            try { var lib = new Library(); lib.Load(); Wiki.Test(lib).GetAwaiter().GetResult(); return 0; }
            catch (Exception ex) { File.WriteAllText(Paths.Data("wiki-test.txt"), "FAIL " + ex.Message + " " + ex.StackTrace); return 1; }
        }
        if (args.Contains("--cloud-test"))
        {
            try { var l = new Library(); l.Load(); CloudPlan.Test(l).GetAwaiter().GetResult(); return 0; }
            catch (Exception e) { File.WriteAllText(Paths.Data("cloud-test.txt"), "FAIL " + e.Message + " " + e.StackTrace); return 1; }
        }
        if (args.Contains("--cloud-read-test"))
        {
            try
            {
                var lib = new Library(); lib.Load();
                string report = Paths.Data("cloud-read.txt");
                File.WriteAllText(report, "");
                var folders = Drive.Folders(lib, new("0", "/"), default).GetAwaiter().GetResult();
                File.AppendAllText(report, $"folders={folders.Count}, download={folders.Any(f => f.path == "/云下载")}\n");
                var page = Drive.CloudPage(lib, 1, default).GetAwaiter().GetResult();
                File.AppendAllText(report, $"rows={page.rows.Count}, pages={page.pages}, failed={page.rows.Count(z => z.status == "failed")}\n");
                File.AppendAllText(report, Drive.CheckPacket(lib).GetAwaiter().GetResult() + "\n");
                var dest = folders.Single(f => f.path == "/云下载");
                Drive.CheckDestination(lib, dest, default).GetAwaiter().GetResult();
                List<CloudItem> history = new(page.rows);
                for (int n = 2; n <= page.pages; n++) { Thread.Sleep(550); history.AddRange(Drive.CloudPage(lib, n, default).GetAwaiter().GetResult().rows); }
                var testPlan = new CloudPlan(lib, "https://example.org/MIRD-270-CD1.mp4\nhttps://example.org/DEMO-209-4K.mp4", history, []);
                File.AppendAllText(report, $"all={history.Count} unique={history.Select(t => t.hash).Distinct().Count()} containsUrl={history.Count(t => t.canCopy)} plan={testPlan.rows.Count(r => r.chosen)} directory=ok");
                if (testPlan.rows.Count(r => r.chosen) != 1 || history.Count != page.count) return 1;
                return 0;
            }
            catch (Exception ex) { File.AppendAllText(Paths.Data("cloud-read.txt"), ex.GetType().Name + " " + ex.StackTrace); return 1; }
        }
        if (args.Contains("--warm")) { try { Warm().GetAwaiter().GetResult(); return 0; } catch (Exception ex) { Paths.Log("warm " + ex.GetType().Name); return 1; } }
        if (args.Contains("--test") || args.Contains("--probe"))
        {
            try { Test(args.Contains("--probe")).GetAwaiter().GetResult(); return 0; } catch (Exception e) { File.AppendAllText(Paths.Data("test.txt"), "FAIL " + e.GetType().Name + " " + e.StackTrace); return 1; }
        }
        using var mutex = new Mutex(true, args.Contains("--ui-test") || args.Contains("--player-test") || args.Contains("--cloud-screen") ? "Local\\View115LocalTesting" : "Local\\View115LocalDesktop", out var first);
        if (!first) { if (!args.Contains("--ui-test")) MessageBox.Show("115 Local 已在运行。"); return 2; }
        // Overlap matching and JSON encoding with WPF and WebView2 initialization.
        var loading = args.Contains("--player-test") ? null : Task.Run(() => {
            var library = new Library();
            library.Load();
            return (library, Local115.MainWindow.WallMessage(library));
        });
        var a = new App(); a.DispatcherUnhandledException += (_, e) => { Paths.Log("ui " + e.Exception.GetType().Name); e.Handled = true; };
        if (args.Contains("--player-test"))
        {
            var lib = new Library(); lib.Load();
            lib.Exec("CREATE TEMP TABLE prefs(k text primary key,v text)");
            var movie = new Movie { key = "demo", code = "DEMO-001", files = [
                new Video { id = "1", name = "DEMO-001-CD1.mp4", part = "1" },
                new Video { id = "2", name = "DEMO-001-CD2.mp4", part = "2" }
            ] };
            File.WriteAllText(Paths.Data("player-test.txt"), "");
            var window = new Player(lib, movie, movie.files[0].id, 0, (_, _, _) => { }, true);
            window.Width = window.MinWidth;
            var timeout = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
            timeout.Tick += (_, _) => window.Close(); timeout.Start();
            return a.Run(window);
        }
        return a.Run(new MainWindow(args.Contains("--ui-test") || args.Contains("--cloud-screen"), loading!));
    }
    static async Task Warm()
    {
        var lib = new Library(); lib.Load();
        var items = lib.all.Values.Where(z => z.meta != null).OrderByDescending(z => z.files.Max(f => f.id)).Take(75).ToList();
        var unknown = lib.all.Values.Where(z => z.meta == null).Take(3).ToArray();
        int n = 0, previews = 0;
        var report = Paths.Data("warm.txt");
        await Parallel.ForEachAsync(items.Concat(unknown), new ParallelOptions { MaxDegreeOfParallelism = 3 }, async (m, ct) =>
        {
            if (await Pictures.Get(m) != null) { if (m.meta == null) Interlocked.Increment(ref previews); else Interlocked.Increment(ref n); }
            await Task.Delay(380, ct);
        });
        File.WriteAllText(report, $"initial artwork {n}/{items.Count} previews {previews}/{unknown.Length}");
    }
    static async Task Test(bool online)
    {
        var sw = Stopwatch.StartNew(); var l = new Library(); l.Load();
        var list = l.all.Values;
        var report = Paths.Data("test.txt"); File.WriteAllText(report, "");
        void Print(string s) => File.AppendAllText(report, s + "\n");
        Print($"video {l.videos.Count}, cards {list.Count}, coded {list.Count(x => x.code.Length > 0)}, matched {list.Count(x => x.meta != null)}, translated {list.Count(x => x.meta?.zh.Length > 0)}, LTX {list.Count(x => x.files.Any(y => y.ltx > 0))}, time {sw.ElapsedMilliseconds}");
        var wall = list.Where(x => x.meta != null || x.custom).ToArray();
        Print($"wall={wall.Length} files={wall.Sum(x => x.files.Count)}");
        var m = l.all["MIRD-270"]; Print("split=" + string.Join(",", m.Lineup(m.files[0].id).Select(x => x.part)));
        if (m.Lineup(m.files[0].id).Count != 2 || l.all["TEK-073"].files[0].ltx == 0 || l.videos.Count != list.Sum(x => x.files.Count)) throw new InvalidDataException();
        if (!online) return;
        int ok = 0;
        var sample = list.Where(x => x.meta != null).OrderByDescending(x => x.files.Max(v => v.added)).Take(12).Concat([l.all["ABF-376"], m, l.all["SSIS-816"]]).ToArray();
        var warm = Parallel.ForEachAsync(sample, new ParallelOptions { MaxDegreeOfParallelism = 3 }, async (m, t) => { if (await Pictures.Get(m) != null) Interlocked.Increment(ref ok); });
        var check = await Drive.Scan(l, s => { }, default, false); Print("sync " + check.Count + " same=" + check.Select(v => v.id).ToHashSet().SetEquals(l.videos.Select(v => v.id)));
        await warm; Print($"covers {ok}/{sample.Length}");
        var f = l.all["TEK-073"].files.First();
        using var relay = new Relay(l); var url = await relay.Prepare(f);
        using var mp = new Engine(IntPtr.Zero, true);
        mp.Do("loadfile", url, "replace");
        for (int i = 0; i < 90 && mp.Val("time-pos") < 0.2; i++) await Task.Delay(400);
        Print("play=" + mp.Val("time-pos") + " duration=" + mp.Val("duration"));
        mp.Do("seek", "65", "absolute");
        for (int i = 0; i < 60 && mp.Val("time-pos") < 64; i++) await Task.Delay(400);
        Print("seek=" + mp.Val("time-pos")); Print("complete");
    }
}
