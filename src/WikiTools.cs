using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Text.RegularExpressions;
using System.Diagnostics;
namespace Local115;

partial class LiveStore
{
    public string Original(int id, string query)
    {
        string key = Get("select post from posts where id=$p0 limit 1", id);
        return "https://avdanyuwiki.com/?" + (Regex.IsMatch(key, @"^post-\d+$") ? "p=" + key[5..] : "s=" + Uri.EscapeDataString(query));
    }
    public bool HasPerson(string name) => name.Length is > 0 and < 120 && Num("select 1 from facets where kind in ('actors','cast','director') and value=$p0 limit 1", name) == 1;
    public void AddLink(int id, string url)
    {
        if (MetaById(id) == null) throw new Exception("作品不存在");
        var input = SafeLink(url) ?? throw new Exception("只支持有效的 ED2K 视频或磁力链接");
        Atomic(() =>
        {
            if (Num("select 1 from retired where identity=$p0", input.identity) > 0) throw new Exception("该链接已被公共池撤回");
            using (var c = Q("select link from resources")) using (var r = c.ExecuteReader()) while (r.Read()) if (SafeLink(r.GetString(0))?.identity == input.identity) throw new Exception("链接已存在");
            Exec("insert into resources(id,source,link,bytes) values($p0,'本机添加',$p1,$p2)", id, input.url, input.size);
            Exec("update listing set available=1 where id=$p0", id);
            return 0;
        });
    }
    public async Task<string> Community(int id, int rid, bool report, string description, CancellationToken ct)
    {
        var input = Wiki.Resolve(id, rid);
        string code = Get("select code from listing where id=$p0", id);
        if (code == "") throw new Exception("没有可用番号");
        if (report && description.Length is < 1 or > 100) throw new Exception("请填写 1 到 100 字说明");
        if (!report && Get("select source from resources where rid=$p0", rid) != "本机添加") throw new Exception("该资源已在公开资料中");
        string terminal = State("terminal"); if (terminal == "") { terminal = Guid.NewGuid().ToString("N"); Put("terminal", terminal); }
        string payload = report ? JsonSerializer.Serialize(new { code, link = input.url, description, terminal_id = terminal }) : JsonSerializer.Serialize(new { code, link = input.url, file_name = input.title, size = input.size });
        using var body = new System.Net.Http.StringContent(payload, Encoding.UTF8, "application/json");
        using var r = await client.PostAsync("https://ltx-pool.98t.workers.dev/api/" + (report ? "report" : "submit"), body, ct);
        if (!r.IsSuccessStatusCode) return "未确认接收，请稍后核对公共池";
        using var reply = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        return reply.RootElement.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True ? "公共池已接收" : "未确认接收，请稍后核对公共池";
    }
    async Task<string> Avatars(Action<string> status, CancellationToken ct)
    {
        const string home = "https://raw.githubusercontent.com/gfriends/gfriends/master/";
        status("检查公开头像索引…");
        var wanted = new HashSet<string>();
        using (var c = Q("select value from facets where kind in ('cast','actors') and value not in(select name from ref.avatars) group by value order by count(*) desc"))
        using (var r = c.ExecuteReader()) while (r.Read()) wanted.Add(r.GetString(0));
        using var json = JsonDocument.Parse(await Fetch(home + "Filetree.json", ct));
        Dictionary<string, string> files = [];
        void Add(string folder, string key, string value)
        {
            string name = Path.GetFileNameWithoutExtension(key), file = value.Split('?')[0];
            if (!wanted.Contains(name) || !Regex.IsMatch(file, @"(?i)\.(jpe?g|png|webp)$") || file.Contains('/') || folder.Contains('/') || folder is "." or "..") return;
            files.TryAdd(name, Uri.EscapeDataString(folder) + "/" + Uri.EscapeDataString(file));
        }
        foreach (var folder in json.RootElement.GetProperty("Content").EnumerateObject())
        {
            if (folder.Value.ValueKind == JsonValueKind.Object) foreach (var f in folder.Value.EnumerateObject()) Add(folder.Name, f.Name, f.Value.ToString());
            else if (folder.Value.ValueKind == JsonValueKind.Array) foreach (var f in folder.Value.EnumerateArray()) Add(folder.Name, f.ToString(), f.ToString());
        }
        int done = 0, tried = 0;
        foreach (var name in wanted.Where(files.ContainsKey).Take(60))
        {
            ct.ThrowIfCancellationRequested(); status($"头像 {++tried} / {Math.Min(60, files.Count)}");
            using var r = await client.GetAsync(home + "Content/" + files[name], ct);
            if (!r.IsSuccessStatusCode) continue;
            byte[] b = await r.Content.ReadAsByteArrayAsync(ct);
            if (b.Length is < 100 or > 3000000) continue;
            if (!(b[0] == 255 && b[1] == 216 || b[0] == 137 && b[1] == 80 || Encoding.ASCII.GetString(b, 8, 4) == "WEBP")) continue;
            Exec("insert or ignore into ref.avatars values($p0,$p1)", name, b); done++;
            await Task.Delay(450, ct);
        }
        return $"补充 {done} 张头像";
    }
}
partial class MainWindow
{
    async Task Tools(string action, string value, JsonElement req)
    {
        int id = req.GetProperty("mid").GetInt32();
        if (!wikiImages.TryGetValue("wiki-" + id, out var movie)) throw new Exception("请重新打开详情");
        using var store = new LiveStore();
        string code = movie.code, search = Uri.EscapeDataString(code == "" ? movie.meta!.title : code);
        int rid = req.TryGetProperty("rid", out var x) ? x.GetInt32() : 0;
        if (rid != 0 && !wikiChoices.Contains((id, rid))) throw new Exception("请重新选择资源");
        if (action == "copy") { Clipboard.SetText(code); Send("toast", "已复制番号"); return; }
        if (action == "link") { Clipboard.SetText(Wiki.Resolve(id, rid).url); Send("toast", "已复制链接"); return; }
        if (action is "source" or "trailer" or "db")
        {
            string url = action switch
            {
                "source" => store.Original(id, code == "" ? movie.meta!.title : code),
                "db" => "https://javdb.com/search?f=all&q=" + search,
                _ => "https://javtrailers.com/search/" + search
            };
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); return;
        }
        if (action == "add")
        {
            if (feedTask != null) throw new Exception("请等待更新完成");
            store.AddLink(id, value.Trim()); wiki.Invalidate(); Send("wikiReload", id); return;
        }
        if (action is "report" or "share")
        {
            if (!req.GetProperty("confirmed").GetBoolean()) return;
            try { Send("toast", await store.Community(id, rid, action == "report", value.Trim(), lifetime.Token)); }
            catch { Send("toast", "未确认公共池接收状态，请勿重复提交"); }
        }
    }
}
