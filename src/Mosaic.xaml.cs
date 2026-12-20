using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Globalization;
namespace Local115;

partial class MainWindow
{
    Mosaic? mosaic;
    void OpenMosaic(JsonElement request)
    {
        if (mosaic != null)
        {
            if (mosaic.WindowState == WindowState.Minimized) mosaic.WindowState = WindowState.Normal;
            mosaic.Activate();
            Send("toast", "已返回正在播放的多宫格。关闭后可重新选择范围。");
            return;
        }
        if (!Drive.Signed) { Send("toast", "请先登录 115"); return; }
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "libmpv-2.dll")))
        {
            Send("toast", "缺少播放组件，请重新运行安装包并勾选 libmpv"); return;
        }
        int columns = request.GetProperty("columns").GetInt32();
        if (columns is not (2 or 3 or 4)) return;
        bool filtered = request.GetProperty("filtered").GetBoolean();
        IEnumerable<Movie> source = library.all.Values;
        if (filtered)
        {
            var keys = request.GetProperty("keys").EnumerateArray().Select(k => k.GetString()).ToHashSet();
            source = source.Where(m => keys.Contains(m.key));
        }
        var movies = source.Where(m => m.files.Count > 0).ToArray();
        if (movies.Length == 0) { Send("toast", "范围内没有可播放的视频，请同步片库或调整筛选"); return; }
        mosaic = new Mosaic(library, movies, columns, filtered) { Owner = this };
        mosaic.Closed += (_, _) => mosaic = null;
        mosaic.Show();
    }
}

partial class Mosaic : Window
{
    static SolidColorBrush Paint(string color)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        b.Freeze(); return b;
    }
    static readonly Brush Base = Paint("#151E2C"), Inactive = Paint("#263346"), Muted = Paint("#98ABC5"),
        Cyan = Paint("#77DDD0"), Blue = Paint("#9ACBFF"), Selected = Paint("#25466C"), Pinned = Paint("#174B48"),
        Alert = Paint("#FFC08A"), Frame = Paint("#263143");
    const string DefaultHint = "固定后换一批会保留该格的进度  ·  R 换一批    空格 暂停    M 静音    F 全屏";
    readonly Library lib;
    readonly Movie[] pool;
    readonly bool testing, render;
    readonly List<Tile> tiles = [];
    readonly Queue<Movie> bag = new();
    readonly SemaphoreSlim connect = new(2, 2);
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    readonly DispatcherTimer hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(75) };
    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out System.Drawing.Point position);
    Tile? audible;
    bool disposed, pauseAll, muted;
    int cols;
    WindowState priorState;
    DateTime hintUntil;
    internal Mosaic(Library lib, Movie[] movies, int columns, bool filtered, bool testing=false, bool render=false)
    {
        this.lib = lib; pool = movies; this.testing = testing; this.render = render;
        InitializeComponent();
        var work = SystemParameters.WorkArea;
        Width = Math.Min(1640, work.Width * .95); Height = Math.Min(1040, work.Height * .94);
        MinWidth = Math.Min(MinWidth, work.Width); MinHeight = Math.Min(MinHeight, work.Height);
        if (testing) { Opacity=0; ShowInTaskbar=false; ShowActivated=false; }
        Scope.Text = (filtered ? "当前筛选" : "全部影片") + $"  ·  {pool.Length:N0} 部";
        Hint.Text = DefaultHint;
        Loaded += (_, _) => {
            ChangeLayout(columns); timer.Start();
            if (testing) _ = CheckPlayback();
            else if (IsActive) hoverTimer.Start();
        };
        // mpv owns a child HWND, so WPF MouseEnter/Leave miss moves over the video.
        hoverTimer.Tick += (_, _) => {
            if (IsActive && GetCursorPos(out var p))
                UpdateHover(Viewport.PointFromScreen(new Point(p.X, p.Y)));
            else HideControls();
        };
        if (!testing)
        {
            Activated += (_, _) => hoverTimer.Start();
            Deactivated += (_, _) => { hoverTimer.Stop(); HideControls(); };
            LocationChanged += (_, _) => HideControls();
            SizeChanged += (_, _) => HideControls();
        }
        timer.Tick += (_, _) => {
            foreach (var t in tiles) t.Tick();
            if (hintUntil < DateTime.UtcNow && Hint.Text!=DefaultHint) Hint.Text=DefaultHint;
            Status();
        };
        Closing += (_, _) => {
            disposed = true; timer.Stop(); hoverTimer.Stop(); HideControls();
            foreach (var t in tiles) t.Dispose();
        };
        PreviewKeyDown += (_, e) => {
            if (e.IsRepeat) return;
            switch (e.Key) {
                case Key.R: Replace(); break;
                case Key.Space: TogglePause(this,e); break;
                case Key.M: ToggleSound(this,e); break;
                case Key.F: ToggleFull(this,e); break;
                case Key.Escape when WindowStyle==WindowStyle.None: ToggleFull(this,e); break;
                default: return;
            }
            e.Handled=true;
        };
    }
    void HideControls()
    {
        Toolbar.IsOpen = false;
        foreach (var tile in tiles) tile.ShowControls(false);
    }
    void UpdateHover(Point cursor)
    {
        if (tiles.Any(t => t.Seeking)) return;
        if (!new Rect(Viewport.RenderSize).Contains(cursor)) { HideControls(); return; }
        bool top = cursor.Y < 24 || Toolbar.IsOpen && cursor.Y <= Toolbar.Child.RenderSize.Height;
        Toolbar.IsOpen = top;
        foreach (var tile in tiles)
        {
            var bounds = new Rect(tile.Box.TranslatePoint(new Point(), Viewport), tile.Box.RenderSize);
            tile.ShowControls(!top && tile.Item != null && bounds.Contains(cursor));
        }
    }
    void Tell(string text)
    {
        Hint.Text=text; hintUntil=DateTime.UtcNow.AddSeconds(5);
    }
    (int,int,int,bool,int,bool)? lastStatus;
    void Status()
    {
        int count=tiles.Count(t=>t.Locked), n=tiles.Count(t=>t.Item!=null);
        int playing=tiles.Count(t=>t.Ready&&!t.Paused);
        var state=(playing,n,count,muted,audible == null ? -1 : tiles.IndexOf(audible),pauseAll);
        if (lastStatus==state) return;
        lastStatus=state;
        Stats.Text=$"正在播放 {playing} / {n}    ·    已固定 {count}    ·    "+(muted||audible==null?"已静音":$"声音  {tiles.IndexOf(audible)+1:00}");
        Shuffle.IsEnabled=tiles.Any(t=>!t.Locked&&t.Item!=null)&&pool.Length>n;
        if (count==n && n>0) Shuffle.ToolTip="请先解除至少一格固定";
        else Shuffle.ToolTip=pool.Length<=n?"已展示范围内的全部作品":"R · 只换未固定的格子";
        PauseAll.Content=pauseAll?"全部继续":"全部暂停";
        Sound.Content=muted?"取消静音":"静音";
    }
    void LayoutClick(object sender, RoutedEventArgs e) => ChangeLayout(int.Parse((string)((Button)sender).Tag));
    void ChangeLayout(int columns)
    {
        if(columns==cols||columns is not(2 or 3 or 4))return;
        int capacity=columns*2;
        if(tiles.Count(t=>t.Locked)>capacity) { Tell("固定的影片超过目标格数，请先解除部分固定。");return; }
        foreach (var tile in tiles) tile.ShowControls(false);
        // Keep hosts alive and only move their grid coordinates. Never reload a pinned stream.
        for(int i=capacity;i<tiles.Count;i++){
            if(!tiles[i].Locked)continue;
            int replace=tiles.FindLastIndex(capacity-1,capacity,t=>!t.Locked);
            (tiles[replace],tiles[i])=(tiles[i],tiles[replace]);
        }
        while(tiles.Count>capacity){
            var t=tiles[^1];tiles.RemoveAt(tiles.Count-1);
            t.Dispose();Wall.Children.Remove(t.Box);
        }
        if(audible!=null&&!tiles.Contains(audible))audible=null;
        cols=columns;
        Wall.ColumnDefinitions.Clear();
        for(int i=0;i<cols;i++)Wall.ColumnDefinitions.Add(new ColumnDefinition());
        while(tiles.Count<capacity) {
            var t=new Tile(this);tiles.Add(t);Wall.Children.Add(t.Box);
        }
        for(int i=0;i<tiles.Count;i++){
            Grid.SetRow(tiles[i].Box,i/cols);Grid.SetColumn(tiles[i].Box,i%cols);
            tiles[i].Number.Text=$"{i+1:00}";
        }
        foreach(var b in new[]{Two,Three,Four}) {
            bool active=(string)b.Tag==columns.ToString();
            b.Background=active?Selected:Inactive;b.Foreground=active?Blue:Brushes.White;
        }
        Fill(tiles.Where(t=>t.Item==null).ToArray());
        if(pool.Length<capacity)Tell("范围内只有 "+pool.Length+" 部作品，空格不重复播放同一部。");
    }
    void ShuffleClick(object sender,RoutedEventArgs e)=>Replace();
    void Replace(Tile? single=null)
    {
        var eligible=tiles.Where(t=>!t.Locked&&t.Item!=null&&(single==null||t==single)).ToArray();
        if(eligible.Length==0){Tell("请先解除固定。");return;}
        Random.Shared.Shuffle(eligible);
        int n=Fill(eligible);
        Tell(n==0?"范围内没有其他作品，试试减少宫格或扩大范围。":
            n==eligible.Length?$"已换 {n} 部 · 固定格保持播放":$"已换 {n} 部，范围内没有更多不同作品。");
    }
    int Fill(Tile[] targets)
    {
        var used=tiles.Where(t=>t.Item!=null).Select(t=>t.Item!.key).ToHashSet();
        int changed=0;
        foreach(var tile in targets){
            if(used.Count>=pool.Length)break;
            Movie candidate;
            do{
                if(bag.Count==0) {
                    var round=pool.ToArray(); Random.Shared.Shuffle(round);
                    foreach(var m in round)bag.Enqueue(m);
                }
                candidate=bag.Dequeue();
            }while(!used.Add(candidate.key));
            tile.Load(candidate);changed++;
        }
        audible??=tiles.FirstOrDefault(t=>t.Item!=null);
        ApplyAudio();Status();return changed;
    }
    void ApplyAudio()
    {
        // Mute previous output first, even when the new source is earlier in the grid.
        foreach(var t in tiles) if(t!=audible||muted)t.Audio(false);
        if(!muted)audible?.Audio(true);
    }
    void Listen(Tile t)
    {
        muted=t==audible&&!muted;audible=t;ApplyAudio();Status();
    }
    void ToggleSound(object sender,RoutedEventArgs e){muted=!muted;ApplyAudio();Status();}
    void TogglePause(object sender,RoutedEventArgs e)
    {
        pauseAll=!pauseAll;
        foreach(var t in tiles)t.Pause(pauseAll);
        Status();
    }
    void ToggleFull(object sender,RoutedEventArgs e)
    {
        if(WindowStyle!=WindowStyle.None){
            priorState=WindowState;WindowState=WindowState.Normal;
            WindowStyle=WindowStyle.None;WindowState=WindowState.Maximized;Full.Content="退出全屏";
        }else{
            WindowState=WindowState.Normal;WindowStyle=WindowStyle.SingleBorderWindow;
            WindowState=priorState;Full.Content="全屏";
        }
    }
    sealed class Tile : IDisposable
    {
        readonly Mosaic host;
        public readonly Border Box;
        readonly ScreenHost surface = new();
        readonly TextBlock message = new(){Text="暂无其他作品",HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Foreground=Muted};
        public readonly TextBlock Number = new(){Foreground=Blue,Margin=new Thickness(0,0,7,0),VerticalAlignment=VerticalAlignment.Center,FontSize=12};
        readonly TextBlock title = new(){Foreground=Brushes.White,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center,FontSize=12};
        readonly TextBlock time = new(){Foreground=Muted,VerticalAlignment=VerticalAlignment.Center,FontSize=11,Margin=new Thickness(6,0,0,0)};
        readonly Slider slider = new(){Minimum=0,Maximum=1,Height=19,IsMoveToPointEnabled=true,Focusable=false,IsEnabled=false};
        readonly Button pause, sound, pin, next, retry;
        readonly ReactionButtons reactions;
        readonly Popup controls;
        public bool Seeking => slider.IsMouseCaptureWithin || (frozen && Mouse.LeftButton == MouseButtonState.Pressed);
        Engine? player;
        Relay? relay;
        CancellationTokenSource? request;
        DateTime started;
        bool loaded, activeAudio, frozen;
        public Movie? Item {get;private set;}
        public bool Locked {get;private set;}
        public bool Paused {get;private set;}
        public bool Ready {get;private set;}
        public int Generation {get;private set;}
        public double Position=>player?.Val("time-pos")??0;
        public bool IsMuted=>player?.Flag("mute")??true;
        public bool IsPaused=>player?.Flag("pause")??false;
        public Tile(Mosaic w)
        {
            host=w;
            var screen=new Grid{Background=Brushes.Black};
            Box=new Border{Child=screen,Margin=new Thickness(4),BorderThickness=new Thickness(1),BorderBrush=Frame,Background=Base,CornerRadius=new CornerRadius(7),Padding=new Thickness(1)};
            screen.Children.Add(surface);screen.Children.Add(message);
            surface.Visibility=Visibility.Hidden;
            // Popup has its own HWND. Showing it neither resizes nor reloads the video.
            var footer=new StackPanel();
            controls=new Popup {
                PlacementTarget=screen, Placement=PlacementMode.Relative, StaysOpen=true,
                Child=new Border { Background=Base, Padding=new Thickness(5,4,5,5), Child=footer }
            };
            screen.Children.Add(controls);
            var header=new DockPanel{Margin=new Thickness(3,0,0,0),Height=26};
            footer.Children.Add(header);
            reactions=new ReactionButtons(w.lib);
            DockPanel.SetDock(reactions,Dock.Right);header.Children.Add(reactions);
            header.Children.Add(Number);header.Children.Add(title);
            var progress=new DockPanel{Margin=new Thickness(2,3,3,3)};
            DockPanel.SetDock(time,Dock.Right);progress.Children.Add(time);progress.Children.Add(slider);
            footer.Children.Add(progress);
            WireSeek();
            var actions=new System.Windows.Controls.Primitives.UniformGrid{Rows=1,Columns=4};
            footer.Children.Add(actions);
            Button Action(string caption,string tooltip,Action click){
                var b=new Button{Content=caption,FontSize=12,Margin=new Thickness(2,0,2,0),Padding=new Thickness(1,5,1,5),ToolTip=tooltip,IsEnabled=false};
                b.Click+=(_,_)=>click();actions.Children.Add(b);return b;
            }
            pause=Action("暂停","暂停或继续这一格",()=>Pause(!Paused));
            sound=Action("听音","只播放这一格的声音",()=>host.Listen(this));
            pin=Action("固定","换片时保留这一格",TogglePin);
            next=Action("换片","只更换这一格",()=>host.Replace(this));
            retry=new Button{Content="重试",HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,68,0,96),Visibility=Visibility.Collapsed};
            retry.Click+=(_,_)=>{if(Item!=null)Load(Item);};screen.Children.Add(retry);
        }
        public void ShowControls(bool show)
        {
            if (show == controls.IsOpen) return;
            if (show)
            {
                var size = controls.PlacementTarget.RenderSize;
                controls.Width = size.Width;
                controls.Child.Measure(new Size(size.Width, double.PositiveInfinity));
                controls.VerticalOffset = Math.Max(0, size.Height - controls.Child.DesiredSize.Height);
            }
            else frozen = false;
            controls.IsOpen = show;
            if (show && Ready) Tick();
        }
        public void TogglePin()
        {
            if(Item==null)return;
            Locked=!Locked;
            pin.Content=Locked?"已固定":"固定";pin.ToolTip=Locked?"解除固定":"换片时保留这一格";
            pin.Background=Locked?Pinned:Inactive;pin.Foreground=Locked?Cyan:Brushes.White;
            Mark();host.Status();
        }
        void Mark()
        {
            Box.BorderBrush=Locked?Cyan:activeAudio?Blue:Frame;
            Number.Foreground=Locked?Cyan:Blue;
            next.IsEnabled=Item!=null&&!Locked&&host.pool.Length>host.tiles.Count;
        }
        public void Audio(bool enabled)
        {
            if(activeAudio!=enabled)player?.Do("set","mute",enabled?"no":"yes");
            activeAudio=enabled;sound.Content=enabled?"有声":"听音";sound.Background=enabled?Selected:Inactive;
            sound.Foreground=enabled?Blue:Brushes.White;
            Mark();
        }
        public void Pause(bool value)
        {
            Paused=value;pause.Content=value?"继续":"暂停";
            if(loaded)player?.Do("set","pause",value?"yes":"no");
            if(!value)host.pauseAll=false;
        }
        void Cancel()
        {
            request?.Cancel(); request?.Dispose(); request=null;
            relay?.Dispose();relay=null;
            if(loaded)player?.Do("stop");
            loaded=false;Ready=false;
        }
        void Show(string text,bool failed=false)
        {
            surface.Visibility=Visibility.Hidden;
            message.Margin=failed?new Thickness(0,0,0,96):new Thickness(0);
            message.Text=text;message.Foreground=failed?Alert:Muted;
            message.Visibility=Visibility.Visible;retry.Visibility=failed?Visibility.Visible:Visibility.Collapsed;
        }
        public void Load(Movie m, StreamInfo? alternate = null)
        {
            bool pauseOnStart=Item==null?host.pauseAll:Paused;
            Cancel();Generation++;
            Item=m;var f=m.files[0];
            reactions.Bind(m);
            title.Text=m.code!=""?m.code:f.name;title.ToolTip=f.name;
            time.Text="";slider.Value=0;slider.IsEnabled=false;pin.IsEnabled=pause.IsEnabled=sound.IsEnabled=true;
            Show("准备播放…");Pause(pauseOnStart);
            request=new();_ = Start(f,request.Token,alternate);
        }
        async Task Start(Video f,CancellationToken ct,StreamInfo? alternate)
        {
            bool entered=false;
            try{
                await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Loaded);
                await host.connect.WaitAsync(ct);entered=true;
                ct.ThrowIfCancellationRequested();
                Show("连接中…");
                string link;
                if(host.testing && host.fixture == null)link=$"av://lavfi:color=c=0x{(int.Parse(f.id)*356789%0xffffff):X6}:s=320x180:r=15:d=60";
                else{
                    relay=host.fixture?.Create(host.lib) ?? new Relay(host.lib, mosaic:true);
                    link=await relay.Prepare(f,alternate);
                }
                ct.ThrowIfCancellationRequested();
                if(surface.Handle==IntPtr.Zero)throw new InvalidOperationException();
                player??=new Engine(surface.Handle,host.testing&&!host.render,true);
                player.Do("set","mute",activeAudio?"no":"yes");
                player.Do("loadfile",link,"replace");
                player.Do("set","pause",Paused?"yes":"no");
                started=DateTime.UtcNow;loaded=true;
                // Do not start all the remaining streams while mpv is still probing the first pair.
                if (!host.testing || host.fixture != null)
                    for (int i=0; i<20 && !Ready; i++) await Task.Delay(200,ct);
            }
            catch(Exception ex){
                if(!ct.IsCancellationRequested&&!host.disposed){
                    Cancel();
                    Show(ex.GetType()==typeof(Exception) ? ex.Message : "连接失败，请重试或换片",true);
                    Paths.Log("mosaic start "+ex.GetType().Name);
                    if(host.testing)host.testError=ex.ToString();
                }
            }
            finally{if(entered)host.connect.Release();}
        }
        bool software;
        void Failed(string reason)
        {
            string error = relay?.Failure ?? "";
            Paths.Log($"mosaic tile={Number.Text} {reason} {error}");
            if (!Ready && relay?.Alternate is StreamInfo stream && Item!=null)
            {
                Load(Item,stream); Show("正在切换到 115 在线播放…");
                return;
            }
            if(!Ready && !software && error=="" && player!=null && Item!=null && !host.testing){
                software=true;
                player.Do("set","hwdec","no");
                Load(Item); Show("正在改用软件解码…");
                return;
            }
            Cancel(); Show(reason + (error=="" ? "，请重试或换片" : " · " + error),true);
        }
        static string Clock(double n)=>TimeSpan.FromSeconds(Math.Clamp(n,0,359999)).ToString(@"hh\:mm\:ss");
        public void Tick()
        {
            if(!loaded||player==null)return;
            if(Ready && player.Flag("idle-active")){
                Failed("播放中断");return;
            }
            if(!Ready){
                if(player.Val("video-params/w")<=0&&player.Val("width")<=0){
                    if((DateTime.UtcNow-started).TotalSeconds>35 || ((DateTime.UtcNow-started).TotalSeconds>3&&player.Flag("idle-active"))){
                        Failed("无法播放");
                    }
                    return;
                }
                Ready=true;message.Visibility=Visibility.Collapsed;surface.Visibility=Visibility.Visible;
            }
            if (!controls.IsOpen) return;
            var duration=player.Val("duration");var pos=Position;
            slider.IsEnabled=duration>0;
            if(!slider.IsMouseCaptureWithin&&!frozen){
                slider.Maximum=Math.Max(1,duration);slider.Value=Math.Max(0,pos);
            }
            time.Text=player.Flag("paused-for-cache")?"缓冲中":Clock(pos);
            time.ToolTip=Clock(pos)+" / "+Clock(duration);
        }
        void WireSeek()
        {
            slider.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent,new MouseButtonEventHandler((_,_)=>frozen=true),true);
            slider.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent,new MouseButtonEventHandler((_,_)=>{
                if(!frozen)return;
                frozen=false;
                if(Ready)player?.Do("seek",slider.Value.ToString("F2",CultureInfo.InvariantCulture),"absolute");
            }),true);
            slider.LostMouseCapture+=(_,_)=>frozen=false;
        }
        public void Dispose(){ShowControls(false);reactions.Dispose();Cancel();player?.Dispose();player=null;}
    }
}
