using System.Text.Json;
namespace Local115;
partial class MainWindow
{
    readonly Wiki wiki = new();
    readonly Dictionary<string, Movie> wikiImages = [];
    readonly HashSet<(int, int)> wikiChoices = [];
    int wikiVersion;
    (string token, WikiQuery query)? displayedFilter;
    async Task WikiRead(JsonElement req, string token, string text)
    {
        displayedFilter = null;
        int version = ++wikiVersion;
        string Get(string name) => req.TryGetProperty(name, out var field) ? field.ToString() : "";
        var q = new WikiQuery(text, Get("ownership"), Get("source"), Get("year"), Get("sort"),
            req.TryGetProperty("genres", out var tags) && tags.ValueKind == JsonValueKind.Array ? tags.GetRawText() : "[]", Get("join") == "all", req.TryGetProperty("preferences", out var pref) ? pref.GetRawText() : "{}");
        int.TryParse(Get("page"), out int number);
        try
        {
            var movies = library.all;
            var result = await Task.Run(() => version == wikiVersion ? wiki.Read(movies, q, number) : null);
            if (version != wikiVersion || result == null) return;
            wikiChoices.Clear(); visibleDrafts.Clear();
            if (wikiImages.Count > 500) wikiImages.Clear();
            foreach (var row in result.rows)
            {
                string key = "wiki-" + row.meta.mid;
                var movie = new Movie { key = key, code = row.code, meta = row.meta, covers = library.Covers(row.meta, row.code) };
                if (movies.TryGetValue(row.owned, out var local) && local.meta?.mid == row.meta.mid) movie = local;
                wikiImages[key] = movie;
                foreach (var x in row.links)
                {
                    var pair = (row.meta.mid, x.rid); wikiChoices.Add(pair);
                    visibleDrafts[pair] = new Draft(row.meta.mid, x.rid, x.digest, row.code, row.meta.zh != "" ? row.meta.zh : row.meta.title, x.name, x.type, x.size, x.source.StartsWith("LTX"));
                }
            }
            displayedFilter = (token, q);
            Send("wikiPage", new { token, result, genres = Get("needGenres") == "1" ? wiki.GenreChoices : null });
        }
        catch (Exception ex)
        {
            Paths.Log("wiki read " + ex.GetType().Name);
            Send("wikiPage", new { token, error = "无法读取 Wiki，请核对 data 目录下的 wiki.db 和 catalog.db" });
        }
    }
    async Task WikiBatchDownload(string token)
    {
        var batch = new WikiBatch();
        int accepted = 0, failed = 0, unknown = 0;
        string path = "", message = "";
        void Finish() => Send("wikiBatchDone", new {
            accepted, failed, unknown, path, message, skipped = batch.Rows.Count - accepted - failed - unknown,
            duplicates = batch.Duplicates, owned = batch.Owned, conflicts = batch.Conflicts
        });
        if (displayedFilter is not { } filter || filter.token != token)
        {
            message = "请等待筛选结果刷新后重试"; Finish(); return;
        }
        if (task != null || watching || reading)
        {
            message = "当前正在同步或读取任务，请稍后重试"; Finish(); return;
        }
        task = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var ct = task.Token;
        void Progress(string msg) => Send("progress", msg);
        try
        {
            var selection = wiki.Capture(filter.query, library.all);
            Destination dest;
            if (verify) dest = new("42", "/模拟目录");
            else
            {
                Progress("核对默认云下载目录…");
                var id = library.Get("cloud-dir");
                if (string.IsNullOrEmpty(id))
                {
                    dest = Wiki.Folder(await Drive.Folders(library, new("0", "/"), ct));
                    await Drive.CheckDestination(library, dest, ct);
                }
                else
                {
                    try { dest = await Drive.ResolveDestination(library, id, ct); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex)
                    {
                        message = (ex.GetType() == typeof(Exception) ? ex.Message : "无法核对默认目录") +
                            "。请检查 115 登录，并在云下载中重新选择目录";
                        return;
                    }
                }
                Progress("核对 115 任务记录…");
                await Pages(true, ct, Progress);
            }
            path = dest.path;
            Progress("正在筛选可下载的资源…");
            var blocked = new HashSet<string>(pending);
            blocked.UnionWith(recent.Where(x => DateTime.UtcNow - x.Value < TimeSpan.FromMinutes(10)).Select(x => x.Key));
            blocked.UnionWith(Queue.Items.Where(x => x.uncertain).Select(x => x.digest));
            var remote = taskCache.Values.ToArray();
            batch = await Task.Run(() => WikiBatch.Select(Wiki.ReadWorks(selection, ct), remote, blocked, ct), ct);
            if (batch.Rows.Count == 0) { message = "当前筛选中没有可新增的下载任务"; return; }
            int sent = 0;
            await CloudPlan.Run(batch.Rows, async row =>
            {
                Progress($"Wiki 云下载  {++sent} / {batch.Rows.Count} · 停止");
                if (verify) return new CloudReply(true, "", "");
                Incoming current;
                try { current = Wiki.Resolve(row.workId, row.id); }
                catch (Exception ex) when (ex.GetType() == typeof(Exception)) { return new(false, "", ex.Message); }
                if (current != row.input)
                    return new CloudReply(false, "", "资源已变更，未提交");
                return await SubmitCloudRow(row, dest);
            }, item =>
            {
                switch (item.state)
                {
                    case "ok": accepted++; break;
                    case "failed": failed++; message = item.message; break;
                    case "unknown": unknown++; message = item.message; break;
                }
            }, ct, verify ? 0 : 950);
            if (ct.IsCancellationRequested && unknown == 0) message = "已停止，已接收的任务会继续下载";
        }
        catch (OperationCanceledException) { message = "已停止，已接收的任务会继续下载"; }
        catch (Exception ex)
        {
            message = ex.GetType() == typeof(Exception) ? ex.Message : "批量提交中断，请核对登录、网络和默认目录";
        }
        finally
        {
            task.Dispose(); task = null;
            Progress(""); Finish();
        }
    }
    async Task WikiAdd(string key, string arg)
    {
        void Result(string message, bool ok = false, bool unknown = false) => Send("wikiResult", new { key, arg, message, ok, unknown });
        if (!int.TryParse(key, out var mid) || !int.TryParse(arg, out var rid) || !wikiChoices.Contains((mid, rid))) { Result("请重新打开作品详情后选择资源"); return; }
        if (task != null || watching || reading) { Result("当前正在同步或读取任务，请稍后重试"); return; }
        task = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var ct = task.Token;
        void Progress(string text) => Send("progress", text);
        try
        {
            var entry = Wiki.Resolve(mid, rid);
            var digest = CloudPlan.Digest(entry.identity);
            if (pending.Contains(digest) || recent.TryGetValue(digest, out var at) && DateTime.UtcNow - at < TimeSpan.FromMinutes(10))
            {
                Result("此资源已提交或等待核实，请先查看下载任务"); return;
            }
            Progress("核对 /云下载 目录…");
            var folder = Wiki.Folder(await Drive.Folders(library, new("0", "/"), ct));
            await Pages(true, ct, Progress);
            await Drive.CheckDestination(library, folder, ct);
            ct.ThrowIfCancellationRequested();
            Progress("提交到 /云下载…");
            var res = await Wiki.Submit(entry, folder, taskCache.Values, (url, id) => Drive.Enqueue(library, url, id, lifetime.Token));
            Reconcile(digest, res);
            if (res.ok || res.unknown)
            {
                recent[digest] = DateTime.UtcNow;
                pending.Add(res.hash != "" ? "h" + res.hash.ToLowerInvariant() : digest);
                try { RememberWatch(); } catch { Paths.Log("wiki watch persistence"); }
            }
            Result(res.ok ? "已提交到 /云下载，完成后将自动同步片库" : res.error, res.ok, res.unknown);
        }
        catch (OperationCanceledException) { Result("已取消核对，未提交"); }
        catch (Exception ex) { Result(ex.GetType() == typeof(Exception) ? ex.Message : "未提交，请检查网络和 115 授权"); }
        finally { task.Dispose(); task = null; Progress(""); }
    }
}
