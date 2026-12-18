using System.Net.Http;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace Local115;
partial class LiveStore
{
    static string Now => DateTime.Now.ToString("yyyy-MM-dd HH:mm");
    async Task<string> Translate(int max, int only, Action<string> status, CancellationToken ct)
    {
        List<int> jobs = [];
        if (only > 0) jobs.Add(only);
        else
        {
            using var cmd = Q("select p.id from pending p join listing l on p.id=l.id order by p.attempts,l.published desc,p.id desc limit $p0", max);
            using var r = cmd.ExecuteReader(); while (r.Read()) jobs.Add(r.GetInt32(0));
        }
        int count = 0, processed = 0;
        var titles = jobs.Select(MetaById).Where(x => x != null && x.title != "" && x.zh == "").Cast<Meta>().GroupBy(x => x.title).ToList();
        while (titles.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var batch = titles.Take(8).ToList();
            string Payload() => Uri.EscapeDataString(string.Join('\n', batch.Select(g => Regex.Replace(g.Key, @"\s+", " "))));
            while (batch.Count > 1 && Payload().Length > 5000) batch.RemoveAt(batch.Count - 1);
            status($"翻译公开标题 · {processed} / {jobs.Count}");
            async Task<string[]> Request()
            {
                string s = await Fetch("https://translate.googleapis.com/translate_a/single?client=gtx&sl=ja&tl=zh-CN&dt=t&q=" + Payload(), ct);
                using var doc = JsonDocument.Parse(s);
                return string.Concat(doc.RootElement[0].EnumerateArray().Select(z => z[0].GetString())).Trim().Split('\n', StringSplitOptions.TrimEntries);
            }
            var lines = await Request();
            if (lines.Length != batch.Count)
            {
                batch = batch.Take(1).ToList(); await Task.Delay(850, ct); lines = await Request();
            }
            int ok = 0;
            Atomic(() =>
            {
                for (int j = 0; j < batch.Count; j++) foreach (var m in batch[j])
                    {
                        if (lines.Length == batch.Count && lines[j].Length is > 0 and < 2500)
                        {
                            Title(m.mid, lines[j], false); count++; ok++;
                        }
                        else Exec("update pending set attempts=attempts+1 where id=$p0", m.mid);
                        processed++;
                    }
                return 0;
            });
            if (ok == 0) throw new Exception("翻译未通过行数校验，已保留原文");
            titles.RemoveRange(0, batch.Count);
            if (titles.Count > 0) await Task.Delay(900, ct);
        }
        return $"已补充 {count} 条中文标题";
    }
    public async Task<string> Run(string action, string ym, Action<string> status, CancellationToken ct, int only = 0)
    {
        List<string> results = [];
        bool failed = false;
        async Task Step(string key, string label, Func<Task<string>> run)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                string message = await run();
                Put(key, Now); Put(key + "Note", message); results.Add(label + " · " + message);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                failed = true;
                string reason = ex is HttpRequestException { StatusCode: not null } || ex.GetType() == typeof(Exception) ? ex.Message : ex is OperationCanceledException ? "连接超时" : "网络或数据格式异常";
                results.Add(label + " · " + reason);
                Paths.Log("wiki " + key + " " + ex.GetType().Name);
            }
            Put("reports", string.Join("\n", results));
        }
        bool daily = action is "auto" or "all" or "first";
        if (daily) Put("attempt", Now);
        if (action == "avatars") await Step("avatars", "头像", () => Avatars(status, ct));
        if (action == "person" && HasPerson(ym)) await Step("person", "人物补漏", () => Crawl("", false, status, ct, ym));
        // A fresh install already has the current month in its archive queue.
        bool covered = action == "auto" && Pending && Checkpoint() is { } cursor &&
            cursor.Months.Skip(cursor.Index).Contains(DateTime.Now.ToString("yyyy-MM"));
        if (action == "works" || daily && !covered)
        {
            if (daily) ym = DateTime.Now.ToString("yyyy-MM");
            await Step("works", "作品", async () =>
            {
                string msg = await Crawl(ym, action == "auto" && DateTime.Now.DayOfWeek != DayOfWeek.Sunday && State("full") == ym, status, ct);
                Put("month", ym);
                if (action != "auto" || State("full") != ym) Put("full", ym);
                return msg;
            });
        }
        if (action == "pool" || daily) await Step("pool", "LTX", async () =>
        {
            status("读取公开 LTX 资源池…");
            string url = "https://ltx-pool.98t.workers.dev/api/sync";
            if (action == "auto" && long.TryParse(State("cursor"), out var cursor) && cursor > 0) url += "?since=" + cursor;
            return Pool(await Fetch(url, ct), ct);
        });
        if (action is "translate" or "one" || daily && State("translateAuto") != "0")
            await Step("translate", "翻译", () => Translate(action == "first" ? 40 : daily ? 80 : 300, only, status, ct));
        if (!failed && daily) Put("last", Now);
        return string.Join("\n", results);
    }
    public static async Task<int> Fill()
    {
        using var file = new StreamWriter(Paths.Data("fill-test.txt"), false) { AutoFlush = true };
        try
        {
            using var store = new LiveStore();
            for (int n = 0; n < 6; n++)
            {
                int before = store.Num("select count(*) from pending"); if (before == 0) break;
                string result = await store.Run("translate", "", s => file.WriteLine(s), default);
                file.WriteLine(result);
                if (store.Num("select count(*) from pending") >= before || !result.Contains("已补充")) break;
            }
            file.WriteLine("left=" + store.Num("select count(*) from pending")); return 0;
        }
        catch (Exception e) { file.WriteLine(e.GetType().Name); return 1; }
    }
    public static async Task<int> First()
    {
        using var file = new StreamWriter(Paths.Data("feed-test.txt"), false) { AutoFlush = true };
        try
        {
            using var store = new LiveStore();
            string summary = await store.Run("first", "", s => file.WriteLine(s), default);
            file.WriteLine(summary); file.WriteLine(JsonSerializer.Serialize(store.Status()));
            file.WriteLine("catalog=" + store.Get("pragma ref.quick_check") + " wiki=" + store.Get("pragma quick_check"));
            return 0;
        }
        catch (Exception ex) { file.WriteLine(ex.GetType().Name + " " + ex.StackTrace); return 1; }
    }
}
