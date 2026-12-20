using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
namespace Local115;
sealed partial class Relay : IDisposable
{
    readonly TcpListener socket = new(IPAddress.Loopback, 0);
    readonly CancellationTokenSource stop = new();
    readonly string secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    readonly Library lib;
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, StreamInfo> links = new();
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> children = new();
    public string Base { get; }
    readonly bool mosaic;
    public Relay(Library lib, bool mosaic = false)
    {
        this.lib = lib; this.mosaic = mosaic;
        socket.Start(); Base = "http://127.0.0.1:" + ((IPEndPoint)socket.LocalEndpoint).Port + "/" + secret + "/";
        _ = Loop();
    }
    public StreamInfo? Alternate { get; private set; }
    public async Task<string> Prepare(Video file, StreamInfo? alternate = null)
    {
        var token = stop.Token;
        var info = alternate ?? await resolve(lib, file, token);
        token.ThrowIfCancellationRequested();
        if (mosaic) { source = file; Alternate = info.Alternate; }
        links[file.id] = info;
        return Base + file.id + (info.Original ? "/movie.mp4" : "/video.m3u8");
    }
    async Task Loop()
    {
        try { while (!stop.IsCancellationRequested) { var c = await socket.AcceptTcpClientAsync(stop.Token); _ = Task.Run(() => Respond(c)); } } catch { }
    }
    async Task Respond(TcpClient tcp)
    {
        using var c = tcp;
        try
        {
            var token = stop.Token; using var s = c.GetStream(); using var reader = new StreamReader(s, Encoding.ASCII, false, 2048, true);
            var line = await reader.ReadLineAsync(token);
            if (line == null || line.Length > 256) return;
            var match = Regex.Match(line, @"^(GET|HEAD) /" + secret + @"/(\d+)/([a-zA-Z0-9.]+) HTTP/1\.");
            if (!match.Success) return;
            var id = match.Groups[2].Value; var leaf = match.Groups[3].Value;
            if (!links.TryGetValue(id, out var src)) return;
            string? range = null;
            for (int i = 0; i < 80; i++)
            {
                var h = await reader.ReadLineAsync(token); if (string.IsNullOrEmpty(h)) break;
                if (h.StartsWith("Range:", StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(h[6..].Trim(), @"^bytes=\d+-\d*$")) range = h[6..].Trim();
            }
            bool orig = src.Original;
            if (leaf != "movie.mp4" && leaf != "video.m3u8")
            {
                if (!children.TryGetValue(id + leaf, out var addr)) return;
                src = new(addr, "", false);
            }
            if (orig && mosaic)
            {
                await ServeRanges(s, id, range, match.Groups[1].Value == "HEAD", token);
                return;
            }
            if (mosaic) await slots.WaitAsync(token);
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                if (mosaic) timeout.CancelAfter(TimeSpan.FromSeconds(25));
                using var resp = await fetch(src, orig ? range : null, timeout.Token);
                if (((int)resp.StatusCode is 401 or 403 or 410) && orig)
                {
                    var v = lib.videos.First(x => x.id == id);
                    links[id] = await Drive.Stream(lib, v, token);
                    using var retry = await Drive.Request(links[id], range, token);
                    await Send(retry, token); return;
                }
                await Send(resp, timeout.Token);
            }
            finally { if (mosaic) slots.Release(); }
            async Task Send(System.Net.Http.HttpResponseMessage res, CancellationToken token)
            {
                var content = res.Content; var headers = content.Headers;
                if (!res.IsSuccessStatusCode) { Failure = "HTTP " + (int)res.StatusCode; await s.WriteAsync("HTTP/1.1 502 Bad Gateway\r\nConnection: close\r\n\r\n"u8.ToArray(), token); return; }
                var buf = new StringBuilder($"HTTP/1.1 {(int)res.StatusCode} OK\r\nConnection: close\r\n");
                if (orig) buf.Append("Accept-Ranges: bytes\r\n");
                if (headers.ContentRange != null) buf.Append($"Content-Range: {headers.ContentRange}\r\n");
                byte[]? playlist = null;
                if (!orig && (leaf.EndsWith(".m3u8") || headers.ContentType?.MediaType?.Contains("mpegurl", StringComparison.OrdinalIgnoreCase) == true))
                {
                    var body = await content.ReadAsStringAsync(token);
                    if (!body.StartsWith("#EXTM3U") || body.Length > 6000000) return;
                    string ReplaceUrl(string text)
                    {
                        var u = new Uri(new Uri(src.Url), text);
                        if (u.Scheme != "https" || !u.Host.EndsWith(".115.com")) throw new InvalidDataException();
                        var key = Pictures.Hash(u.AbsoluteUri) + (u.AbsolutePath.EndsWith("m3u8") ? ".m3u8" : ".ts");
                        children[id + key] = u.AbsoluteUri; return Base + id + "/" + key;
                    }
                    var body2 = string.Join("\n", body.Split('\n').Select(z => z.Trim()).Select(z => z == "" || z.StartsWith('#') ? Regex.Replace(z, "URI=\"([^\"]+)\"", a => "URI=\"" + ReplaceUrl(a.Groups[1].Value) + "\"") : ReplaceUrl(z)));
                    playlist = Encoding.UTF8.GetBytes(body2);
                }
                var length = playlist?.LongLength ?? headers.ContentLength;
                if (length != null) buf.Append($"Content-Length: {length}\r\n");
                buf.Append("Content-Type: " + (playlist != null ? "application/x-mpegURL" : headers.ContentType?.MediaType ?? "application/octet-stream") + "\r\n\r\n");
                await s.WriteAsync(Encoding.ASCII.GetBytes(buf.ToString()), token);
                if (match.Groups[1].Value == "HEAD") return;
                if (playlist != null) await s.WriteAsync(playlist, token); else await content.CopyToAsync(s, token);
            }
        }
        catch (Exception ex) when (stop.IsCancellationRequested || ex is IOException or SocketException or ObjectDisposedException) { }
        catch (Exception ex) { Paths.Log("relay " + ex.GetType().Name); }
    }
    public void Dispose() { stop.Cancel(); socket.Stop(); links.Clear(); children.Clear(); }
}
class ScreenHost : HwndHost
{
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(int ex, string cls, string title, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32")] static extern bool DestroyWindow(IntPtr hwnd);
    protected override HandleRef BuildWindowCore(HandleRef parent) => new(this, CreateWindowEx(0, "static", "", 0x50000000, 0, 0, 400, 300, parent.Handle, 0, 0, 0));
    protected override void DestroyWindowCore(HandleRef hwnd) => DestroyWindow(hwnd.Handle);
}
class Engine : IDisposable
{
    const string Dll = "libmpv-2.dll";
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern IntPtr mpv_create();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int mpv_initialize(IntPtr h);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int mpv_set_option_string(IntPtr h, string k, string v);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int mpv_get_property(IntPtr h, string k, int type, out double value);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int mpv_get_property(IntPtr h, string k, int type, out int value);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern int mpv_command(IntPtr h, IntPtr args);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] static extern void mpv_terminate_destroy(IntPtr h);
    IntPtr h;
    public Engine(IntPtr wid, bool test = false, bool mosaic = false)
    {
        h = mpv_create(); if (h == 0) throw new Exception("播放器未能初始化");
        void Opt(string k, string v) => mpv_set_option_string(h, k, v);
        Opt("config", "no"); Opt("load-scripts", "no"); Opt("ytdl", "no"); Opt("terminal", "no"); Opt("keep-open", "yes"); Opt("sub-auto", "no"); Opt("audio-file-auto", "no"); Opt("network-timeout", "30"); Opt("cache", "yes"); Opt("demuxer-max-bytes", "80MiB");
        if (mosaic)
        {
            Opt("mute", "yes"); Opt("loop-file", "inf"); Opt("vd-lavc-threads", "2");
            Opt("demuxer-max-bytes", "12MiB"); Opt("demuxer-max-back-bytes", "2MiB");
            Opt("demuxer-readahead-secs", "4"); Opt("cache-secs", "4"); Opt("osd-level", "0");
            Opt("input-vo-keyboard", "no"); Opt("input-cursor", "no");
        }
        if (!test) { Opt("wid", wid.ToString()); Opt("hwdec", "auto-safe"); Opt("input-default-bindings", "no"); }
        else { Opt("vo", "null"); Opt("ao", "null"); Opt("mute", "yes"); }
        if (mpv_initialize(h) < 0) { Dispose(); throw new Exception("初始化播放组件失败"); }
    }
    public void Do(params string[] args)
    {
        if (h == 0) return;
        var items = args.Select(x => Marshal.StringToCoTaskMemUTF8(x)).Append(IntPtr.Zero).ToArray();
        var pin = GCHandle.Alloc(items, GCHandleType.Pinned);
        try { mpv_command(h, pin.AddrOfPinnedObject()); } finally { pin.Free(); foreach (var p in items) if (p != 0) Marshal.FreeCoTaskMem(p); }
    }
    public double Val(string prop) => h != 0 && mpv_get_property(h, prop, 5, out double v) >= 0 ? v : 0;
    public bool Flag(string prop) => h != 0 && mpv_get_property(h, prop, 3, out int v) >= 0 && v != 0;
    public void Dispose() { if (h != 0) mpv_terminate_destroy(h); h = 0; }
}
sealed class ReactionButtons : StackPanel, IDisposable
{
    readonly Library library;
    readonly Button like, dislike;
    string key = "";
    public ReactionButtons(Library library)
    {
        this.library = library;
        Orientation = Orientation.Horizontal;
        Button Add(string caption, int choice)
        {
            var button = new Button {
                Content = caption, FontSize = 12, Padding = new Thickness(6, 2, 6, 2),
                BorderThickness = new Thickness(0), Cursor = Cursors.Hand,
                Focusable = false, Margin = new Thickness(2, 0, 2, 0)
            };
            button.Click += (_, _) => {
                try { library.ToggleReaction(key, choice); }
                catch (Microsoft.Data.Sqlite.SqliteException) {
                    MessageBox.Show("未能保存影片标记，请检查本地片库后重试。", "115 Local");
                }
            };
            Children.Add(button);
            return button;
        }
        like = Add("喜欢", 1);
        dislike = Add("不喜欢", -1);
        library.ReactionChanged += Refresh;
    }
    public void Bind(Movie movie)
    {
        key = movie.key;
        Refresh(key, library.Reactions.GetValueOrDefault(key));
    }
    void Refresh(string changed, int value)
    {
        if (key != changed) return;
        void Paint(Button button, bool selected, Brush accent)
        {
            button.Background = selected ? accent : new SolidColorBrush(Color.FromRgb(38, 51, 70));
            button.Foreground = selected ? Brushes.Black : Brushes.White;
            button.FontWeight = selected ? FontWeights.Bold : FontWeights.Normal;
            button.ToolTip = selected ? "再次点击取消标记" : "标记为" + button.Content;
        }
        Paint(like, value == 1, Brushes.Turquoise);
        Paint(dislike, value == -1, Brushes.SandyBrown);
    }
    public void Dispose() => library.ReactionChanged -= Refresh;
}

class Player : Window
{
    readonly bool selfTest;
    readonly Library lib; readonly Relay relay; readonly List<Video> seq; readonly Action<Video, double, double> remember;
    Engine? engine; int current = -1, ticks; bool advancing, hasStarted;
    readonly ScreenHost screen = new(); readonly Slider seek = new() { Minimum = 0, Maximum = 1, VerticalAlignment = VerticalAlignment.Center, IsMoveToPointEnabled = true };
    readonly TextBlock clock = new() { Margin = new Thickness(10), VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.White };
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(550) };
    Button pause = null!;
    static string Time(double v) => TimeSpan.FromSeconds(Math.Max(0, v)).ToString(@"hh\:mm\:ss");
    public Player(Library l, Movie m, string id, double seconds, Action<Video, double, double> save, bool testing = false)
    {
        selfTest = testing; if (testing) { Opacity = 0; ShowInTaskbar = false; ShowActivated = false; }
        lib = l; relay = new(l); seq = m.Lineup(id); remember = save;
        Title = "115 Local  ·  正在连接"; Width = 1120; Height = 712; MinWidth = 820; MinHeight = 420; Background = Brushes.Black; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var panel = new DockPanel(); Content = panel;
        var bar = new DockPanel { Height = 56, Background = new SolidColorBrush(Color.FromRgb(20, 25, 35)), LastChildFill = true };
        DockPanel.SetDock(bar, Dock.Bottom); panel.Children.Add(bar); panel.Children.Add(screen);
        Button Add(string txt, Action a, Dock dock = Dock.Left)
        {
            var b = new Button { Content = txt, Foreground = Brushes.White, BorderThickness = new Thickness(0), Background = new SolidColorBrush(Color.FromRgb(37, 45, 63)), Margin = new Thickness(2, 10, 2, 10), Padding = new Thickness(6, 2, 6, 2), Focusable = false, Cursor = Cursors.Hand };
            DockPanel.SetDock(b, dock); bar.Children.Add(b); b.Click += (_, _) => a(); return b;
        }
        pause = Add("暂停", () => { if (engine?.Flag("eof-reached") == true) { engine.Do("seek", "0", "absolute"); engine.Do("set", "pause", "no"); timer.Start(); } else engine?.Do("cycle", "pause"); });
        Add("−10s", () => engine?.Do("seek", "-10")); Add("+10s", () => engine?.Do("seek", "10"));
        if (seq.Count > 1) Add("下一片", () => { if (current + 1 < seq.Count) _ = Start(current + 1, 0); });
        var reactions = new ReactionButtons(l) { Margin = new Thickness(4, 10, 4, 10) };
        reactions.Bind(m);
        bar.Children.Add(reactions);
        Closed += (_, _) => reactions.Dispose();
        Add("全屏", Full, Dock.Right);
        Add("字幕", () => { var p = new Microsoft.Win32.OpenFileDialog { Filter = "字幕|*.srt;*.ass;*.vtt;*.ssa" }; if (p.ShowDialog() == true) engine?.Do("sub-add", p.FileName, "select"); }, Dock.Right);
        Add("音量 +", () => engine?.Do("add", "volume", "5"), Dock.Right); Add("音量 −", () => engine?.Do("add", "volume", "-5"), Dock.Right);
        var speed = Add("1×", () => { }, Dock.Right); int vi = 0; string[] speeds = ["1", "1.25", "1.5", "2", "0.75"];
        speed.Click += (_, _) => { vi = (vi + 1) % speeds.Length; speed.Content = speeds[vi] + "×"; engine?.Do("set", "speed", speeds[vi]); };
        DockPanel.SetDock(clock, Dock.Right); bar.Children.Add(clock); bar.Children.Add(seek);
        seek.PreviewMouseLeftButtonUp += (_, _) => engine?.Do("seek", ((int)seek.Value).ToString(), "absolute");
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Space) engine?.Do("cycle", "pause"); if (e.Key == Key.Right) engine?.Do("seek", "10"); if (e.Key == Key.Left) engine?.Do("seek", "-10"); if (e.Key == Key.F || e.Key == Key.Escape && WindowStyle == WindowStyle.None) Full(); };
        Loaded += async (_, _) => { try { engine = new Engine(screen.Handle); if (selfTest) engine.Do("set", "mute", "yes"); await Start(0, seconds); } catch { if (!selfTest) MessageBox.Show("播放组件无法载入，请检查 libmpv-2.dll。"); Close(); } };
        timer.Tick += (_, _) => Tick();
        Closing += (_, _) => { timer.Stop(); Save(); relay.Dispose(); engine?.Dispose(); engine = null; };
    }
    void Save() { if (engine != null && current >= 0 && engine.Val("duration") > 0 && hasStarted) remember(seq[current], engine.Val("time-pos"), engine.Val("duration")); }
    async Task Start(int i, double sec)
    {
        if (advancing) return; advancing = true; timer.Stop(); Save(); hasStarted = false; ticks = 0;
        try
        {
            var f = seq[i]; Title = "115 Local    ·    " + f.name; clock.Text = "连接中…";
            var url = selfTest ? "av://lavfi:color=c=black:s=160x90:r=10:d=2" : await relay.Prepare(f); if (engine == null) return;
            current = i; engine.Do("loadfile", url, "replace"); engine.Do("set", "pause", "no"); timer.Start();
            if (sec > 2) { for (int j = 0; j < 120 && engine != null && engine.Val("duration") < 1; j++) await Task.Delay(150); engine?.Do("seek", ((int)sec).ToString(), "absolute"); }
        }
        catch { clock.Text = "连接失败，请检查授权"; }
        finally { advancing = false; }
    }
    void Tick()
    {
        if (engine == null || advancing) return;
        var dur = engine.Val("duration"); var sec = engine.Val("time-pos"); ticks++;
        if (selfTest) File.AppendAllText(Paths.Data("player-test.txt"), $"part={current + 1} t={sec} duration={dur} eof={engine.Flag("eof-reached")}\n");
        if (selfTest && sec > 0)
        {
            var bar = (DockPanel)((DockPanel)Content).Children[0];
            var buttons = bar.Children.OfType<ReactionButtons>().Single();
            var like = (Button)buttons.Children[0];
            if (current == 0 && !hasStarted) like.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (current == 1)
            {
                bool ok = lib.Reactions.GetValueOrDefault("demo") == 1 &&
                    like.Background == Brushes.Turquoise && seek.ActualWidth > 60;
                File.AppendAllText(Paths.Data("player-test.txt"), $"reaction={lib.Reactions.GetValueOrDefault("demo")} seek={seek.ActualWidth} " + (ok ? "PASS" : "FAIL"));
                Close(); return;
            }
        }
        if (dur <= 0) { if (ticks > 60) clock.Text = "无法播放，请尝试重新登录"; return; }
        if (sec > 0) hasStarted = true;
        pause.Content = engine.Flag("pause") ? "播放" : "暂停";
        clock.Text = Time(sec) + " / " + Time(dur);
        if (!seek.IsMouseCaptureWithin) { seek.Maximum = dur; seek.Value = sec; }
        if (ticks % 10 == 0) Save();
        if (hasStarted && engine.Flag("eof-reached") && sec >= dur - 3) { Save(); if (current + 1 < seq.Count) _ = Start(current + 1, 0); else { timer.Stop(); pause.Content = "重播"; } }
    }
    void Full() { bool b = WindowStyle == WindowStyle.None; WindowState = WindowState.Normal; WindowStyle = b ? WindowStyle.SingleBorderWindow : WindowStyle.None; if (!b) WindowState = WindowState.Maximized; }
}
