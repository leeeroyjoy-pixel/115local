using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace Local115;
partial class LiveStore
{
    static readonly HttpClient client = new(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(26), MaxResponseContentBufferSize = 24 * 1024 * 1024 };
    static async Task<string> Fetch(string url, CancellationToken ct)
    {
        using var r = await client.GetAsync(url, ct);
        if (!r.IsSuccessStatusCode) throw new Exception($"资料源返回 HTTP {(int)r.StatusCode}");
        return await r.Content.ReadAsStringAsync(ct);
    }
    static string Plain(string html) => WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]*>", " ")).Trim();
    static Post? ParseArticle(HtmlNode a, string ym)
    {
        string post = a.GetAttributeValue("id", ""), title = WebUtility.HtmlDecode(a.SelectSingleNode(".//h2|.//h1")?.InnerText ?? "").Trim();
        if (!Regex.IsMatch(post, @"^post-\d+$") || title.Length is 0 or > 2000) return null;
        var fields = new Dictionary<string, string>();
        foreach (var b in a.Descendants().Where(x => x.Name is "p" or "div" && x.InnerHtml.Length < 26000 && x.InnerHtml.Contains("<br")).OrderByDescending(z => z.InnerHtml.Length))
        {
            foreach (var line in Regex.Split(b.InnerHtml, @"<br\s*/?>|</?p[^>]*>|</?div[^>]*>", RegexOptions.IgnoreCase))
            {
                var match = Regex.Match(line.Trim(), @"^([^<>:：\n]{1,25}?)[:：]\s*(.+)", RegexOptions.Singleline);
                if (match.Success) fields[Regex.Replace(match.Groups[1].Value, @"\s+", "")] = match.Groups[2].Value;
            }
        }
        string F(params string[] labels) => labels.Select(k => Plain(fields.GetValueOrDefault(k, ""))).FirstOrDefault(x => x != "") ?? "";
        string[] Split(params string[] labels)
        {
            string raw = labels.Select(k => fields.GetValueOrDefault(k, "")).FirstOrDefault(x => x != "") ?? "";
            var anchors = Regex.Matches(raw, @"<a\b[^>]*>(.*?)</a>", RegexOptions.Singleline | RegexOptions.IgnoreCase).Select(x => Plain(x.Groups[1].Value)).Where(x => x != "").Distinct().ToArray();
            return anchors.Length > 0 ? anchors : Regex.Split(Plain(raw), @"[\s、,]+").Where(x => x != "").Distinct().ToArray();
        }
        string widget = a.SelectSingleNode(".//script[@id='mgs_Widget_affiliate']")?.GetAttributeValue("src", "") ?? "";
        var codes = new[] { F("配信品番"), F("メーカー品番"), F("品番"), Regex.Match(widget, @"[?&]p=([\w-]+)").Groups[1].Value }
            .Select(s => Regex.Match(s, @"^[a-zA-Z0-9_-]{3,40}").Value).ToArray();
        string img = a.SelectSingleNode(".//img")?.GetAttributeValue("src", "") ?? "";
        string date = F("商品発売日", "配信開始日");
        if (date == "") date = Regex.Match(a.InnerHtml, @"/(\d{4}/\d\d/\d\d)/").Groups[1].Value;
        var male = Split("出演男優", "出演AV男優");
        if (male.Length == 0) male = a.SelectNodes(".//span[contains(@class,'post-tags')]//a")?.Select(z => Plain(z.InnerText)).Where(x => x != "").Distinct().ToArray() ?? [];
        return new(post, new Meta
        {
            title = title,
            codes = codes,
            date = date == "" ? ym : date,
            cast = Split("出演者", "出演女優", "出演"),
            actors = male,
            tags = Split("ジャンル"),
            duration = F("収録時間"),
            director = F("監督"),
            studio = F("メーカー"),
            series = F("シリーズ"),
            label = F("レーベル"),
            cover = img.StartsWith("https://") && !Regex.IsMatch(img, "spacer|blank|1x1") ? img : ""
        });
    }
    async Task<string> Crawl(string ym, bool quick, Action<string> progress, CancellationToken ct, string person = "")
    {
        if (person == "" && !Regex.IsMatch(ym, @"^(19[89]\d|20\d\d)-(0[1-9]|1[012])$")) throw new Exception("请选择月份");
        string home = "https://avdanyuwiki.com/" + (person == "" ? ym.Replace('-', '/') + "/" : "");
        string suffix = person == "" ? "" : "?s=" + Uri.EscapeDataString(person);
        Dictionary<string, Post> posts = [];
        int pages = 1, known = 0;
        for (int i = 1; i <= pages; i++)
        {
            progress($"作品 {ym}{person} · 第 {i} / {pages} 页");
            string html = await Fetch((i == 1 ? home : home + "page/" + i + "/") + suffix, ct);
            if (i == 1) foreach (Match m in Regex.Matches(html, Regex.Escape(home) + @"page/(\d+)/")) pages = Math.Max(pages, Math.Min(200, int.Parse(m.Groups[1].Value)));
            var doc = new HtmlDocument(); doc.LoadHtml(html);
            var articles = doc.DocumentNode.SelectNodes("//article") ?? throw new Exception("作品页面无法解析");
            int prev = posts.Count; bool allKnown = true;
            foreach (var a in articles)
            {
                var p = ParseArticle(a, ym); if (p == null) continue;
                if (Num("select id from posts where post=$p0", p.post) == 0) allKnown = false;
                posts[p.post] = p;
            }
            if (prev == posts.Count || posts.Values.All(p => Keys(p.meta).Length == 0)) throw new Exception("页面重复或字段缺失，请稍后重试");
            known = allKnown ? known + 1 : 0;
            if (quick && known >= 2) break;
            if (i < pages) await Task.Delay(1300, ct);
        }
        progress("正在核对番号并更新索引");
        var rows = person == "" ? posts.Values.ToList() : posts.Values.Where(p => p.meta.cast.Contains(person) || p.meta.actors.Contains(person) || p.meta.director == person).ToList();
        if (person != "" && rows.Count == 0) throw new Exception("未检出精确匹配的作品，未写入");
        return Merge(rows, ym, ct) + $" · 检查 {posts.Count} 条";
    }
    static string J(JsonElement o, string name) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.String or JsonValueKind.Number ? v.ToString().Trim() : "";
    static JsonElement[] ArrayOf(JsonElement o, string name) => o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().ToArray() : [];
    static Incoming? SafeLink(string url)
    {
        if (url.Length > 16384 || url.Any(char.IsControl)) return null;
        if (!url.StartsWith("ed2k://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase)) return null;
        var x = CloudPlan.Parse(url); if (x == null) return null;
        if (x.type == "ED2K" && !Regex.IsMatch(x.title.Trim(), @"(?i)\.(mp4|mkv|wmv|avi|mov|m4v|ts)$")) return null;
        if (x.type == "磁力" && Regex.Matches(url, @"(?i)[?&]xt=").Count != 1) return null;
        return x;
    }
    string Pool(string json, CancellationToken ct)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("items", out var v) || v.ValueKind != JsonValueKind.Array || root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.False) throw new Exception("公共池格式异常");
        var rows = ArrayOf(root, "items");
        if (rows.Length == 0 && State("cursor") == "") throw new Exception("公共池暂无可核验记录");
        var candidates = new Dictionary<string, (string key, string url, string code, string title, string actor)>();
        HashSet<string> skip = [];
        foreach (var row in rows)
        {
            string code = J(row, "code").ToUpperInvariant(), k = Codes.Key(code);
            if (!Regex.IsMatch(code, @"^[A-Z0-9_. -]{3,42}$") || k.Length < 3 || !k.Any(char.IsDigit)) continue;
            foreach (var url in ArrayOf(row, "links").Select(x => x.ToString()).Append(J(row, "link")).Where(u => u != ""))
            {
                var entry = SafeLink(url); if (entry == null) continue;
                if (candidates.TryGetValue(entry.identity, out var prev) && prev.key != k) skip.Add(entry.identity);
                candidates.TryAdd(entry.identity, (k, url, code, J(row, "title"), J(row, "actress")));
            }
        }
        if (rows.Length > 5 && candidates.Count == 0) throw new Exception("公共池未返回有效链接");
        return Atomic(() =>
        {
            Dictionary<string, (int rid, int id)> existing = [];
            using (var cmd = Q("select rid,id,link from resources")) using (var r = cmd.ExecuteReader()) while (r.Read())
                {
                    var x = SafeLink(r.GetString(2)); if (x != null) existing[x.identity] = (r.GetInt32(0), r.GetInt32(1));
                }
            int removed = 0, added = 0, extras = 0, conflicts = 0;
            int rid = Num("select max(rid) from resources");
            int next = Math.Max(1000000000, Num("select max(id) from listing") + 1);
            foreach (var dead in ArrayOf(root, "deleted"))
            {
                var item = SafeLink(J(dead, "link")); if (item == null) continue;
                Exec("insert or ignore into retired values($p0)", item.identity);
                if (existing.TryGetValue(item.identity, out var old))
                {
                    Exec("delete from resources where rid=$p0", old.rid); removed++;
                }
            }
            if (removed > Math.Max(50, existing.Count / 4)) throw new Exception("公共池撤回量异常，已保留旧数据");
            foreach (var (identity, c) in candidates)
            {
                ct.ThrowIfCancellationRequested();
                if (existing.ContainsKey(identity) || Num("select 1 from retired where identity=$p0", identity) > 0) continue;
                int id = Find(c.key);
                if (id < 0 || skip.Contains(identity)) { conflicts++; continue; }
                if (id == 0) id = Extra(c.key);
                if (id == 0)
                {
                    id = next++;
                    var extra = new Meta { mid = id, title = c.title.Length is > 0 and < 1500 ? c.title : c.code, cast = c.actor.Length is > 0 and < 180 ? [c.actor] : [], codes = [c.code] };
                    Index(extra, true, ""); extras++;
                }
                Exec("insert into resources values($p0,$p1,'LTX 社区',$p2,$p3)", ++rid, id, c.url, SafeLink(c.url)!.size); added++;
            }
            Exec("update listing set available=exists(select 1 from resources where resources.id=listing.id) where available<>exists(select 1 from resources where resources.id=listing.id)");
            if (long.TryParse(J(root, "sync_cursor"), out var cursor) && cursor > 0) Put("cursor", cursor.ToString());
            return $"新增 {added} 条链接，补充 {extras} 部，撤回 {removed} 条，跳过冲突 {conflicts}";
        });
    }
}
