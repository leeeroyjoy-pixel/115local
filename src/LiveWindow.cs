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
        Send("feedState", new { state = store.Status(), busy = feedTask != null, fetchingArchive, phase });
    }
    DispatcherTimer? archiveTimer;
    DateTime retryArchive;
    bool fetchingArchive;
    void InitFeeds()
    {
        if (verify) return;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        Closing += (_, _) => { timer.Stop(); feedTask?.Cancel(); };
        bool initial = true;
        timer.Tick += async (_, _) =>
        {
            if (!ready || task != null || feedTask != null || watching) return;
            try
            {
                bool due, pending;
                using (var store = new LiveStore())
                {
                    due = store.State("auto") != "0" && (!DateTime.TryParse(store.State("attempt"), out var d) || d.Date < DateTime.Today);
                    pending = store.Pending;
                }
                timer.Interval = TimeSpan.FromSeconds(4);
                bool archive = pending && DateTime.UtcNow >= retryArchive && (initial || !due);
                bool firstSession = initial;
                initial = false;
                if (archive)
                {
                    if (firstSession) Send("toast", "正在从 avdanyu 获取历史资料，可在 Wiki 更新中心查看进度或暂停");
                    await Feed("archive", "", default);
                }
                else if (due) await Feed("auto", "", default);
                else if (!pending) timer.Interval = TimeSpan.FromMinutes(2);
            }
            catch (Exception ex) { Paths.Log("auto wiki " + ex.GetType().Name); }
        };
        archiveTimer = timer;
        timer.Start();
    }
    async Task Feed(string action, string arg, JsonElement req)
    {
        if (action == "status") { PushStatus(); return; }
        if (action == "pauseArchive" || action == "cancel" && fetchingArchive)
        {
            if (fetchingArchive) feedTask?.Cancel();
            using var store = new LiveStore();
            store.PauseArchive();
            PushStatus();
            return;
        }
        if (action == "cancel") { feedTask?.Cancel(); return; }
        if (action == "options")
        {
            using var opts = new LiveStore();
            opts.Put("auto", req.GetProperty("auto").GetBoolean() ? "1" : "0");
            opts.Put("translateAuto", req.GetProperty("translateAuto").GetBoolean() ? "1" : "0");
            PushStatus(); return;
        }
        if (action is not ("archive" or "all" or "works" or "pool" or "auto" or "translate" or "edit" or "one" or "avatars" or "person")) return;
        if (feedTask != null) { Send("toast", "资料更新中，请等待完成或停止更新"); PushStatus(); return; }
        int id = 0;
        if (action is "edit" or "one")
        {
            id = req.GetProperty("mid").GetInt32();
            if (!wikiImages.ContainsKey("wiki-" + id)) throw new Exception("请重新打开详情");
        }
        if (action == "archive")
        {
            using var store = new LiveStore();
            if (store.State("archiveMode") == "done") return;
            store.Put("archiveMode", "pending");
            store.Put("archiveError", "");
            if (archiveTimer != null) archiveTimer.Interval = TimeSpan.FromSeconds(4);
            retryArchive = default;
        }
        fetchingArchive = action == "archive";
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
                void Progress(string text) { phase = text; Send("feedProgress", text); }
                if (!fetchingArchive) return await store.Run(action, arg, Progress, ct, id);
                try
                {
                    await store.ArchiveBatch(Progress, ct);
                    return "";
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    var reason = ex is System.Net.Http.HttpRequestException { StatusCode: { } code }
                        ? $"HTTP {(int)code}" : ex.GetType() == typeof(Exception) ? ex.Message : "网络或资料格式异常";
                    store.Put("archiveError", reason + "，20 分钟后重试，也可手动继续");
                    Paths.Log("archive " + ex.GetType().Name);
                    return reason;
                }
            }, ct);
            if (fetchingArchive && message != "") retryArchive = DateTime.UtcNow.AddMinutes(20);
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
                feedTask.Dispose(); feedTask = null; phase = ""; fetchingArchive = false;
                if (ready) { PushStatus(); if (action is not ("auto" or "archive")) Send("toast", message); }
            }
        }
    }
}
