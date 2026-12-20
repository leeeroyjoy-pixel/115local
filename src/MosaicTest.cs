using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Local115;
partial class Mosaic
{
    string? testError;
    GridSource? fixture;
    string Report=>Paths.Data(pool.Length<4?"mosaic-small.txt":render?"mosaic-render.txt":"mosaic-test.txt");
    public static int Test(bool render,bool small)
    {
        var log=Paths.Data(small?"mosaic-small.txt":render?"mosaic-render.txt":"mosaic-test.txt");
        try{
            var app=new Application();
            var sample=Enumerable.Range(1,small?3:42).Select(i=>new Movie { code=$"DEMO-{i:000}",key=i.ToString(), files=[new Video { id=i.ToString(),name="Demo.mp4" }] }).ToArray();
            var library = new Library();
            // Keep writes local to this test connection, including on assertion failures.
            library.Exec("CREATE TEMP TABLE prefs(k text primary key,v text)");
            var win=new Mosaic(library,sample,2,false,true,render);
            if(Environment.GetCommandLineArgs().Contains("--relay-grid"))win.fixture=new GridSource();
            File.WriteAllText(log,"START\n");
            app.Run(win);
            return File.ReadAllText(log).Contains("PASS")?0:1;
        }catch(Exception ex){File.WriteAllText(log,ex.ToString());return 1;}
    }
    async Task CheckPlayback()
    {
        void Log(string s)=>File.AppendAllText(Report,s+"\n");
        void Check(bool condition,string s){if(!condition) throw new Exception(s);}
        async Task Wait(int expected){
            for(int i=0;i<140;i++){
                await Task.Delay(100);
                if(testError!=null)throw new Exception(testError);
                if(tiles.Count(t=>t.Ready&&t.Position>0)==expected){
                    Check(tiles.Where(t=>t.Item!=null).Select(t=>t.Item!.key).Distinct().Count()==expected,"duplicate movie");
                    Log($"playing={expected} columns={cols}");return;
                }
            }
            throw new Exception("Playback timeout "+string.Join(",",tiles.Select(t=>$"{t.Ready}/{t.Position}")));
        }
        try{
            if(pool.Length<4){
                await Wait(3);
                Check(!Shuffle.IsEnabled && tiles[3].Item==null,"small selection");
                tiles[2].TogglePin();ChangeLayout(4);Replace();
                Check(tiles.Count==8 && tiles.Count(t=>t.Item==null)==5 && tiles[2].Generation==1,"empty slots");
                ChangeLayout(2);await Wait(3);
                Log("PASS limited pool: no repeated works and pin kept");return;
            }
            await Wait(4);
            var first=tiles[0];var pinned=first.Item;var a=first.Position;
            Popup Controls(Tile t) => ((Grid)t.Box.Child).Children.OfType<Popup>().Single();
            Point Center(Tile t) => t.Box.TranslatePoint(new Point(t.Box.ActualWidth/2,t.Box.ActualHeight/2),Viewport);
            void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!Toolbar.IsOpen && !tiles.Any(t=>Controls(t).IsOpen),"initial hover");
            UpdateHover(Center(first));await Task.Delay(150);
            var popup=Controls(first);
            Check(popup.IsOpen && tiles.Count(t=>Controls(t).IsOpen)==1,"one hovered tile");
            var body = (StackPanel)((Border)popup.Child).Child;
            var pair = ((DockPanel)body.Children[0]).Children.OfType<ReactionButtons>().Single();
            Button Like() => (Button)pair.Children[0];
            Button Dislike() => (Button)pair.Children[1];
            var key=pinned!.key;
            Click(Like());
            Check(lib.Reactions[key]==1 && Like().Background==Brushes.Turquoise,"like");
            Click(Dislike());
            Check(lib.Reactions[key]==-1 && Like().Background!=Brushes.Turquoise && Dislike().Background==Brushes.SandyBrown,"dislike");
            Click(Dislike());Check(!lib.Reactions.ContainsKey(key),"clear reaction");
            Click(Like());
            Check(JsonSerializer.Deserialize<Dictionary<string,int>>(lib.Get("reactions")!)![key]==1,"saved reaction");
            UpdateHover(Center(tiles[1]));Check(!popup.IsOpen&&Controls(tiles[1]).IsOpen,"transfer hover");
            UpdateHover(new Point(100,5));await Task.Delay(100);
            Check(Toolbar.IsOpen && !tiles.Any(t=>Controls(t).IsOpen) && Math.Abs(Toolbar.Child.RenderSize.Width-Viewport.ActualWidth)<2,"global toolbar");
            UpdateHover(new Point(100,45));Check(Toolbar.IsOpen,"keep toolbar open");
            UpdateHover(new Point(-1,0));Check(!Toolbar.IsOpen,"hide toolbar");
            Log("Checked hover, toolbar, like/dislike, clear, local save");
            first.TogglePin();
            lib.ToggleReaction(tiles[1].Item!.key,-1);
            var before=tiles.Select(t=>t.Item).ToHashSet();
            Replace();await Wait(4);
            Check(lib.Reactions[key]==1 && !lib.Reactions.ContainsKey(tiles[1].Item!.key),"reaction belongs to movie");
            Check(tiles.Skip(1).All(t=>!before.Contains(t.Item))&&first.Item==pinned&&first.Generation==1&&first.Position>a,"pin continuity");
            ChangeLayout(3);await Wait(6);
            var second=tiles[5];second.TogglePin();var b=second.Item;
            ChangeLayout(4);await Wait(8);
            if (fixture != null)
            {
                var positions = tiles.Select(t=>t.Position).ToArray();
                await Task.Delay(1250);
                Check(tiles.Select((t,i)=>t.Position>positions[i]+.3).All(x=>x),"eight clocks");
                await fixture.CheckRanges(lib);
                Log($"8 HTTP streams advancing, seek/HEAD/429 verified, peak upstream={fixture.Peak}");
            }
            Listen(second);
            Check(!second.IsMuted&&tiles.Count(t=>!t.IsMuted)==1,"audio focus");
            ToggleSound(this,new RoutedEventArgs());Check(tiles.All(t=>t.IsMuted),"mute");
            TogglePause(this,new RoutedEventArgs());
            Check(tiles.All(t=>t.IsPaused),"pause all");
            TogglePause(this,new RoutedEventArgs());
            Check(tiles.All(t=>!t.IsPaused),"resume all");
            first.Pause(true);Replace();await Wait(8);
            Check(first.IsPaused&&first.Generation==1&&second.Item==b&&second.Generation==1,"pin pause");
            first.Pause(false);
            var test=tiles[2];var old=test.Item;
            Replace(test);await Wait(8);Check(test.Item!=old,"single replacement");
            foreach(var tile in tiles.Where(t=>!t.Locked))tile.TogglePin();
            ChangeLayout(2);Check(tiles.Count==8,"shrink guard");
            var unchanged=tiles.Select(t=>t.Generation).ToArray();Replace();
            Check(unchanged.SequenceEqual(tiles.Select(t=>t.Generation)),"all locked");
            foreach(var t in tiles.Where(t=>t!=first&&t!=second))t.TogglePin();
            if(render){
                Width=MinWidth;Height=MinHeight;
                await Task.Delay(150);
                UpdateHover(Center(first));await Task.Delay(150);
                Check(Math.Abs(popup.VerticalOffset + popup.Child.RenderSize.Height - popup.PlacementTarget.RenderSize.Height)<3,
                    $"panel height {popup.VerticalOffset} + {popup.Child.RenderSize.Height} vs {popup.PlacementTarget.RenderSize.Height}");
                var panelBitmap=new RenderTargetBitmap((int)popup.Child.RenderSize.Width,(int)popup.Child.RenderSize.Height,96,96,PixelFormats.Pbgra32);
                panelBitmap.Render(popup.Child);
                var panelEncoder=new PngBitmapEncoder();panelEncoder.Frames.Add(BitmapFrame.Create(panelBitmap));
                using(var panelStream=File.Create(Paths.Data("mosaic-controls.png")))panelEncoder.Save(panelStream);
                HideControls();
                var bitmap=new RenderTargetBitmap((int)ActualWidth,(int)ActualHeight,96,96,PixelFormats.Pbgra32);
                bitmap.Render((Visual)Content);
                var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream=File.Create(Paths.Data("mosaic-ui.png"));encoder.Save(stream);
            }
            ChangeLayout(2);await Wait(4);
            Check(tiles.Contains(second)&&second.Item==b&&second.Generation==1&&first.Generation==1,"shrink keep pin");
            var last=tiles[1];Replace(last);Replace(last);Replace(last);await Wait(4);
            Check(first.Item==pinned&&first.Generation==1,"rapid replacement");
            Log("PASS 4/6/8 streams, locks, shuffle, audio, pause, layout, rapid change");
        }catch(Exception ex){Log(ex.ToString());}
        finally{Close();}
    }
}
