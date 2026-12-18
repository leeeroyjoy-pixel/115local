using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;

namespace Local115;

partial class MainWindow
{
    readonly Dictionary<string, Destination> folders = new();
    readonly Dictionary<string, CloudItem> taskCache = new();
    readonly Dictionary<string, DateTime> recent = new();
    readonly HashSet<string> pending = [];
    readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromSeconds(32) };
    readonly CancellationTokenSource lifetime = new();
    bool reading, watching, importDue;
    CloudPlan? plan;
    DateTime lastCheck;
    string FolderKey(Destination f) { folders[f.id] = f; return f.id; }
    void InitCloud()
    {
        if (verify) return;
        RestoreWatch();
        watch.Tick += async (_, _) => await CheckFinished();
        watch.Start(); Closing += (_, _) => { watch.Stop(); lifetime.Cancel(); };
    }
    void RestoreWatch()
    {
        foreach (var item in JsonSerializer.Deserialize<string[]>(library.Get("cloud-watch") ?? "[]")!) pending.Add(item);
        importDue = library.Get("cloud-import") == "1";
    }
    void RememberWatch()
    {
        library.Set("cloud-watch", JsonSerializer.Serialize(pending));
        library.Set("cloud-import", importDue ? "1" : "0");
    }
    static string Identity(CloudItem t)
    {
        var u = CloudPlan.Parse(t.url);
        return u == null ? "" : CloudPlan.Digest(u.identity);
    }
    void RecordPage(TaskPage page)
    {
        foreach (var t in page.rows)
        {
            taskCache[t.hash] = t;
            var id = Identity(t);
            bool related = id != "" && pending.Contains(id) || pending.Contains("h" + t.hash.ToLowerInvariant());
            if (!related) continue;
            if (t.status == "done" || t.status == "failed")
            {
                pending.Remove(id); pending.Remove("h" + t.hash.ToLowerInvariant()); recent.Remove(id);
                if (t.status == "done") importDue = true;
            }
        }
    }
    async Task<TaskPage> Pages(bool all, CancellationToken ct, Action<string>? message = null)
    {
        var first = await Drive.CloudPage(library, 1, ct);
        taskCache.Clear(); RecordPage(first);
        if (all)
        {
            for (int n = 2; n <= first.pages; n++)
            {
                if (n > 100) throw new Exception("任务历史过长，请在 115 中整理后重试");
                message?.Invoke($"正在核对云端任务  {n} / {first.pages}");
                await Task.Delay(420, ct);
                var page = await Drive.CloudPage(library, n, ct);
                if (page.page != n || page.count != first.count) throw new Exception("任务列表发生变化，请重新预览");
                RecordPage(page);
            }
        }
        RememberWatch(); return first;
    }
    async Task CheckFinished()
    {
        if (!ready || verify || task != null || reading || watching || (!importDue && pending.Count == 0)) return;
        watching = true;
        try
        {
            if (pending.Count != 0)
            {
                bool full = DateTime.UtcNow - lastCheck > TimeSpan.FromMinutes(pending.Count > 80 ? 2 : 10);
                var first = await Pages(full, lifetime.Token);
                if (full) lastCheck = DateTime.UtcNow;
                Send("cloudStatus", first);
            }
            if (importDue && task == null && ready)
            {
                task = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                try
                {
                    Send("progress", "下载完成，正在同步片库");
                    var next = await Drive.Scan(library, t => Send("progress", t), task.Token, false);
                    var old = library.videos.Select(f => f.id).ToHashSet();
                    var added = next.Count(f => !old.Contains(f.id));
                    if (added == 0 && library.Get("cloud-wait") != "1")
                    {
                        library.Set("cloud-wait", "1"); return;
                    }
                    library.Set("cloud-wait", "0");
                    if (added > 0 || !next.Select(x => x.id).ToHashSet().SetEquals(old))
                    {
                        await Task.Run(() => { library.Backup(); library.Set("snapshot", JsonSerializer.Serialize(next)); library.Set("synced", DateTime.Now.ToString("yyyy-MM-dd HH:mm")); library.Load(); });
                        Snapshot();
                        var images = library.all.Values.Where(m => m.meta != null && m.files.Any(v => !old.Contains(v.id))).ToList();
                        foreach (var m in images) { task.Token.ThrowIfCancellationRequested(); await Pictures.Get(m); }
                    }
                    importDue = false; RememberWatch(); Send("toast", "云下载已同步，新增 " + added + " 个视频");
                }
                finally { task.Dispose(); task = null; Send("progress", ""); }
            }
        }
        catch { Paths.Log("cloud sync pending"); }
        finally { watching = false; }
    }
    void ListFolders(string id)
    {
        var local = library.videos.GroupBy(v => v.parent_id).Select(g => new Destination(g.Key, g.First().path)).ToList();
        foreach (var f in local) folders.TryAdd(f.id, f);
        FolderKey(new("0", "/"));
        Send("cloudDest", new { items = folders.Values.OrderBy(f => f.path).ToList(), id = id != "" ? id : library.Get("cloud-dir") ?? "" });
    }
    async Task<CloudReply> SubmitCloudRow(PlanRow row, Destination dest)
    {
        var link = row.input!;
        var digest = CloudPlan.Digest(link.identity);
        var retry = row.retry != "" && taskCache.TryGetValue(row.retry, out var source) && source.folder == dest.id;
        var res = retry ? await Drive.Restart(library, row.retry, lifetime.Token) : await Drive.Enqueue(library, link.url, dest.id, lifetime.Token);
        Reconcile(digest, res);
        if (res.ok || res.unknown)
        {
            recent[digest] = DateTime.UtcNow;
            if (res.hash != "") pending.Add("h" + res.hash.ToLowerInvariant());
            else if (retry) pending.Add("h" + row.retry.ToLowerInvariant());
            else pending.Add(digest);
            try { RememberWatch(); } catch { Paths.Log("cloud watch persistence"); }
        }
        return res;
    }
    async Task CloudCommand(string op, string key, string arg, JsonElement req)
    {
        if (op == "cloudInit") { ListFolders(""); return; }
        if (op == "cloudFile")
        {
            var p = new Microsoft.Win32.OpenFileDialog { Filter = "链接清单|*.txt", Multiselect = false };
            if (p.ShowDialog() != true) return;
            if (new FileInfo(p.FileName).Length > 4194304) throw new Exception("TXT 超过 4 MB，请分批导入");
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            string txt;
            try { txt = await File.ReadAllTextAsync(p.FileName, new UTF8Encoding(false, true)); }
            catch (DecoderFallbackException) { txt = await File.ReadAllTextAsync(p.FileName, Encoding.GetEncoding(936)); }
            Send("cloudText", txt); return;
        }
        if (op == "cloudRetry")
        {
            var keys = req.GetProperty("ids").EnumerateArray().Select(x => x.GetString() ?? "").ToHashSet();
            var links = taskCache.Values.Where(x => x.status == "failed" && keys.Contains(x.hash) && x.url != "" && !x.url.Contains('\n') && !x.url.Contains('\r')).Select(x => x.url).Distinct().ToArray();
            if (links.Length == 0) throw new Exception("没有可用的失败任务原链接，请刷新列表");
            Send("cloudText", string.Join("\n", links)); return;
        }
        if (op == "cloudPage")
        {
            if (reading || watching || task != null) { Send("cloudIdle"); return; }
            reading = true;
            try
            {
                var page = await Drive.CloudPage(library, int.TryParse(key, out int n) ? Math.Clamp(n, 1, 10000) : 1, lifetime.Token);
                RecordPage(page); RememberWatch(); Send("cloudPage", page);
            }
            finally { reading = false; Send("cloudIdle"); }
            return;
        }
        if (op == "cloudFolders")
        {
            if (!folders.TryGetValue(key, out var dir)) throw new Exception("请重新选择目录");
            var children = await Drive.Folders(library, dir, lifetime.Token);
            foreach (var f in children) FolderKey(f);
            ListFolders(dir.id); Send("cloudChildren", new { dir, children }); return;
        }
        if (task != null || watching || reading) throw new Exception("当前正在同步，请稍候重试");
        task = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        try
        {
            void Progress(string msg) => Send("progress", msg);
            if (op == "cloudPreview")
            {
                plan = null; queuePreview = null;
                List<Draft>? staged = null;
                if (key == "drafts")
                {
                    var picked = arg;
                    staged = Queue.Items.ToList();
                    if (staged.Count == 0) throw new Exception("暂存清单为空");
                    string[] urls = await Task.Run(() => staged.Select(d => Drafts.Check(d)?.url ?? "invalid").ToArray(), task.Token);
                    arg = string.Join("\n", urls);
                    Progress("读取云下载目录…");
                    var roots = await Drive.Folders(library, new("0", "/"), task.Token);
                    foreach (var dir in roots) FolderKey(dir);
                    ListFolders(folders.ContainsKey(picked) ? picked : roots.FirstOrDefault(x => x.path == "/云下载")?.id ?? "");
                }
                Progress("核对 115 任务记录…");
                var first = await Pages(true, task.Token, Progress);
                if (library.Get("account") == null)
                {
                    Progress("首次使用，核对账号与片库…");
                    var snapshot = await Drive.Scan(library, Progress, task.Token, false);
                    library.Backup(); library.Set("snapshot", JsonSerializer.Serialize(snapshot)); library.Set("synced", DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
                    await Task.Run(library.Load); Snapshot();
                }
                var hashes = recent.Where(x => DateTime.UtcNow - x.Value < TimeSpan.FromMinutes(10)).Select(x => x.Key).ToHashSet();
                if (staged != null) foreach (var d in staged) if (pending.Contains(d.digest)) hashes.Add(d.digest);
                plan = await Task.Run(() => new CloudPlan(library, arg, taskCache.Values, hashes, staged), task.Token);
                queuePreview = staged;
                Send("cloudPlan", new { plan.ticket, plan.rows, first.quota, first.total });
                return;
            }
            if (op != "cloudSubmit") return;
            if (plan == null || key != plan.ticket || !folders.TryGetValue(arg, out var dest)) throw new Exception("预览已失效，请重新检查");
            var ids = req.GetProperty("ids").EnumerateArray().Select(x => x.GetInt32()).ToHashSet();
            var chosen = plan.rows.Where(x => !x.locked && x.input != null && ids.Contains(x.id)).ToList();
            if (chosen.Count == 0 || chosen.Count != ids.Count) throw new Exception("请重新选择有效的任务");
            Progress("核对目标目录…");
            await Drive.CheckDestination(library, dest, task.Token);
            var ticket = plan.ticket; plan = null;
            var originals = queuePreview; queuePreview = null; submittingDrafts = originals != null;
            library.Set("cloud-dir", dest.id);
            int sent = 0, accepted = 0;
            await CloudPlan.Run(chosen, async row =>
            {
                var link = row.input!;
                var digest = CloudPlan.Digest(link.identity);
                if (originals != null)
                {
                    var d = originals[row.id - 1];
                    if (d.digest != digest || !Queue.Items.Contains(d) || Drafts.Check(d) == null) return new(false, "", "已移除或来源变化，未提交");
                }
                if (recent.TryGetValue(digest, out var time) && DateTime.UtcNow - time < TimeSpan.FromMinutes(10)) return new(false, "", "本次已提交");
                Progress($"正在提交 {++sent} / {chosen.Count}");
                var res = await SubmitCloudRow(row, dest);
                if (res.ok) accepted++;
                return res;
            }, item => Send("cloudResult", new { ticket, item }), task.Token);
            Send("cloudDone", new { accepted, count = chosen.Count });
        }
        catch (OperationCanceledException) { Send("toast", "已停止，已提交的任务会继续下载"); }
        finally { submittingDrafts = false; task.Dispose(); task = null; Send("progress", ""); Send("cloudEnd"); }
    }
}
