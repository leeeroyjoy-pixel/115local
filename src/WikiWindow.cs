using System.Text.Json;
namespace Local115;
partial class MainWindow
{
    readonly Wiki wiki = new();
    readonly Dictionary<string, Movie> wikiImages = [];
    readonly HashSet<(int, int)> wikiChoices = [];
    int wikiVersion;
    async Task WikiRead(JsonElement req, string token, string text)
    {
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
            Send("wikiPage", new { token, result, genres = Get("needGenres") == "1" ? wiki.GenreChoices : null });
        }
        catch (Exception ex)
        {
            Paths.Log("wiki read " + ex.GetType().Name);
            Send("wikiPage", new { token, error = "无法读取 Wiki，请核对 data 目录下的 wiki.db 和 catalog.db" });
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
