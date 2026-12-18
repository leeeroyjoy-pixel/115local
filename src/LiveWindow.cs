using System.Text.Json;
using System.Windows.Threading;
namespace Local115;
partial class MainWindow
{
    CancellationTokenSource? feedTask;
    string phase = "";
    void PushStatus()
    {
        using var store = new LiveStore();
        Send("feedState", new { state = store.Status(), busy = feedTask != null, phase });
    }
    void InitFeeds()
    {
        if (verify) return;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(22) };
        Closing += (_, _) => { timer.Stop(); feedTask?.Cancel(); };
        timer.Tick += async (_, _) =>
        {
            if (!ready || task != null || feedTask != null || watching) return;
            try
            {
                bool due;
                using (var store = new LiveStore())
                {
                    due = store.State("auto") != "0" && (!DateTime.TryParse(store.State("attempt"), out var d) || d.Date < DateTime.Today);
                }
                timer.Interval = TimeSpan.FromMinutes(20);
                if (due) await Feed("auto", "", default);
            }
            catch (Exception ex) { Paths.Log("auto wiki " + ex.GetType().Name); }
        };
        timer.Start();
    }
    async Task Feed(string action, string arg, JsonElement req)
    {
        if (action == "status") { PushStatus(); return; }
        if (action == "cancel") { feedTask?.Cancel(); return; }
        if (action == "options")
        {
            using var opts = new LiveStore();
            opts.Put("auto", req.GetProperty("auto").GetBoolean() ? "1" : "0");
            opts.Put("translateAuto", req.GetProperty("translateAuto").GetBoolean() ? "1" : "0");
            PushStatus(); return;
        }
        if (action is not ("all" or "works" or "pool" or "auto" or "translate" or "edit" or "one" or "avatars" or "person")) return;
        if (feedTask != null) { Send("toast", "资料更新中，请等待完成或停止更新"); PushStatus(); return; }
        int id = 0;
        if (action is "edit" or "one")
        {
            id = req.GetProperty("mid").GetInt32();
            if (!wikiImages.ContainsKey("wiki-" + id)) throw new Exception("请重新打开详情");
        }
        feedTask = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var ct = feedTask.Token;
        phase = "准备获取资料…"; PushStatus();
        string message = "";
        try
        {
            message = await Task.Run(async () =>
            {
                using var store = new LiveStore();
                if (action == "edit") { store.Edit(id, arg); return "中文标题已保存"; }
                return await store.Run(action, arg, t => { phase = t; Send("feedProgress", t); }, ct, id);
            }, ct);
        }
        catch (OperationCanceledException) { message = "已停止，已完成的批次保留"; }
        catch (Exception e) { message = e.GetType() == typeof(Exception) ? e.Message : "资料更新未完成，请查看更新中心"; Paths.Log("feed " + e.GetType().Name); }
        finally
        {
            try
            {
                while (ready && (task != null || watching)) await Task.Delay(250);
                if (ready)
                {
                    task = new();
                    try
                    {
                        await Task.Run(() => { wiki.Invalidate(); library.Load(); });
                        wikiVersion++; wikiChoices.Clear(); Send("wikiChanged"); Snapshot();
                    }
                    finally { task.Dispose(); task = null; }
                }
            }
            finally
            {
                feedTask.Dispose(); feedTask = null; phase = "";
                if (ready) { PushStatus(); if (action != "auto") Send("toast", message); }
            }
        }
    }
}
