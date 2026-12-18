using System.Text.RegularExpressions;
using System.Text;
using System.Net;
using System.Text.Json;
using System.Security.Cryptography;
using System.IO;
namespace Local115;
record Incoming(string url, string identity, string title, string type, long size);
class PlanRow
{
    public int id { get; init; }
    public string title { get; set; } = "";
    public string type { get; set; } = "";
    public string code { get; set; } = "";
    public string part { get; set; } = "";
    public bool ltx { get; set; }
    public string caption { get; set; } = "";
    public string note { get; set; } = "";
    public bool chosen { get; set; }
    public bool locked { get; set; }
    public long size { get; set; }
    public bool cover { get; set; }
    public int workId;
    public Incoming? input;
    public Movie? movie;
    public string retry = "";
}
record Submission(int id, string state, string message);
class CloudPlan
{
    public readonly string ticket = Guid.NewGuid().ToString("N");
    public readonly List<PlanRow> rows = [];
    public static string Digest(string str) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(str)));
    public static Incoming? Parse(string link)
    {
        if (link.Length is < 7 or > 16384 || link.Any(char.IsControl)) return null;
        if (link.StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase))
        {
            string hash = "", title = ""; long n = 0;
            foreach (var part in link[8..].Split('&'))
            {
                var pair = part.Split('=', 2); if (pair.Length != 2) continue;
                var val = WebUtility.UrlDecode(pair[1]);
                switch (pair[0].ToLowerInvariant())
                {
                    case "xt":
                        var m = Regex.Match(val, @"^urn:btih:([0-9a-f]{40}|[a-z2-7]{32})$", RegexOptions.IgnoreCase);
                        if (m.Success) hash = m.Groups[1].Value.ToUpperInvariant();
                        break;
                    case "dn": title = val; break;
                    case "xl": long.TryParse(val, out n); break;
                }
            }
            if (hash.Length == 0) return null;
            if (hash.Length == 32)
            {
                int bits = 0, b = 0; var octets = new List<byte>();
                foreach (var c in hash) { b = b << 5 | "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".IndexOf(c); bits += 5; if (bits >= 8) { bits -= 8; octets.Add((byte)(b >> bits)); } }
                hash = Convert.ToHexString(octets.ToArray());
            }
            return new(link, "bt:" + hash, title == "" ? "磁力链接 · " + hash[..10] : title, "磁力", Math.Max(n, 0));
        }
        if (link.StartsWith("ed2k://", StringComparison.OrdinalIgnoreCase))
        {
            var m = Regex.Match(link, @"^ed2k://\|file\|([^|]+)\|(\d+)\|([0-9A-F]{32})\|(?:[^#]*?\|)?/(?:\|sources,[^|]+\|/)?$", RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(200));
            if (!m.Success || !long.TryParse(m.Groups[2].Value, out var n) || n <= 0) return null;
            return new(link, "ed:" + m.Groups[3].Value.ToUpperInvariant(), Uri.UnescapeDataString(m.Groups[1].Value), "ED2K", n);
        }
        if (link.Any(char.IsWhiteSpace) || !Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || uri.UserInfo != "" || uri.IsLoopback || uri.Host == "" || !uri.Host.Contains('.') || uri.Host.EndsWith(".local") || IPAddress.TryParse(uri.Host, out var ip) && Private(ip)) return null;
        var name = Uri.UnescapeDataString(uri.Segments.LastOrDefault()?.TrimEnd('/') ?? "");
        foreach (var part in uri.Query.TrimStart('?').Split('&'))
        {
            var kv = part.Split('=', 2);
            if (kv.Length == 2 && kv[0].ToLowerInvariant() is "filename" or "name" or "file") name = WebUtility.UrlDecode(kv[1]);
        }
        return new(link, "web:" + uri.GetLeftPart(UriPartial.Path) + uri.Query, string.IsNullOrEmpty(name) ? uri.Host : name, uri.Scheme.ToUpperInvariant(), 0);
    }
    static bool Private(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        return b.Length != 4 || b[0] is 0 or 10 or 127 || b[0] >= 224 || b[0] == 169 && b[1] == 254 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] >= 16 && b[1] <= 31;
    }
    internal static Video ParseVideo(string title)
    {
        // Keep suffixes such as .CD1 when no real extension was supplied.
        var v = new Video { name = Regex.Replace(title, @"(?i)\.(mp4|mkv|avi|ts|wmv|mov|iso|m4v|webm|torrent)$", "") + ".mp4" }; Codes.Parse(v);
        return v;
    }
    internal static string VideoPart(Video v, Movie? movie) =>
        Codes.Part(v.tail, movie?.files.Any(f => Regex.IsMatch(f.part, "^[A-E]$")) == true || Regex.IsMatch(v.tail, @"^[-_]?[ABDE](?![A-Z0-9])"));

    public CloudPlan(Library lib, string text, IEnumerable<CloudItem> existing, HashSet<string> recent, List<Draft>? staged = null)
    {
        if (text.Length > 4194304) throw new Exception("文本超过 4 MB，请分批导入");
        var lines = text.TrimStart('\uFEFF').Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length is 0 or > 500) throw new Exception("请每次输入 1 到 500 条链接，每行一条");
        var remote = new HashSet<string>();
        var failed = new Dictionary<string, CloudItem>();
        foreach (var item in existing)
        {
            var r = Parse(item.url);
            if (r == null) continue;
            if (item.status == "failed") { failed.TryAdd(r.identity, item); continue; }
            remote.Add(r.identity);
        }
        var seen = new HashSet<string>();
        foreach (string link in lines)
        {
            var x = Parse(link);
            var row = new PlanRow { id = rows.Count + 1, input = x }; rows.Add(row);
            var draft = staged?[row.id - 1];
            if (draft != null)
            {
                row.caption = draft.title; row.code = draft.code; row.ltx = draft.ltx;
                if (x == null) { row.title = draft.file == "" ? draft.code : draft.file; row.locked = true; row.note = draft.uncertain ? "结果未知，请核对下载任务" : "资源已撤回或变更"; continue; }
            }
            if (x == null) { row.title = "第 " + row.id + " 行"; row.note = "格式不支持或链接无效"; row.locked = true; continue; }
            row.title = string.Concat(x.title.Where(c => !char.IsControl(c)));
            row.size = x.size; row.type = x.type;
            if (!seen.Add(x.identity)) { row.note = "本批链接重复"; row.locked = true; continue; }
            if (recent.Contains(Digest(x.identity)) || remote.Contains(x.identity)) { row.note = "已提交或任务列表已有"; row.locked = true; continue; }
            if (failed.TryGetValue(x.identity, out var prior))
            {
                row.note = "此前失败，可重试";
                if (prior.restart && Regex.IsMatch(prior.hash, "^[a-fA-F0-9]{32,64}$")) row.retry = prior.hash;
            }
            var v = ParseVideo(row.title);
            if (draft != null && draft.code != "")
            {
                if (v.code != "" && Codes.Key(v.code) != Codes.Key(draft.code))
                {
                    row.note = "文件名与所选番号不同，请核对"; row.chosen = false; continue;
                }
                v.code = draft.code;
            }
            row.code = v.code; row.ltx = v.ltx > 0 || draft?.ltx == true;
            row.chosen = true;
            if (v.code == "") { if (row.note == "") row.note = "无可识别番号"; continue; }
            lib.all.TryGetValue(v.code, out var movie);
            row.part = VideoPart(v, movie);
            var meta = movie?.meta;
            if (meta == null) { var matches = lib.Find(v.code); if (matches.Count == 1) meta = matches[0]; }
            if (meta != null)
            {
                row.caption = meta.zh != "" ? meta.zh : meta.title;
                row.movie = new Movie { key = v.code, code = v.code, meta = meta, covers = lib.Covers(meta, v.code) };
                row.cover = row.movie.covers.Length > 0;
            }
            var local = movie?.files.Where(f => f.part == row.part).ToList() ?? [];
            if (local.Count > 0)
            {
                if (row.ltx && local.All(f => f.ltx == 0)) row.note = "可升级 LTX，保留原文件";
                else { row.chosen = false; row.note = "片库已有同番号同分片"; }
            }
            else if (row.note == "") row.note = row.ltx ? "优先 LTX" : "可添加";
        }
        foreach (var group in rows.Where(r => r.chosen && r.code != "").GroupBy(r => (r.code, r.part)))
        {
            foreach (var row in group.OrderByDescending(r => r.ltx).ThenByDescending(r => r.size).Skip(1))
            {
                row.chosen = false; row.note = "已优选同一分片的其他链接";
            }
        }
    }
    public static async Task Run(IEnumerable<PlanRow> selected, Func<PlanRow, Task<CloudReply>> submit, Action<Submission> report, CancellationToken ct, int wait = 950)
    {
        bool stop = false; bool first = true;
        foreach (var row in selected)
        {
            if (row.locked || row.input == null) continue;
            if (!stop && !first && wait > 0) { try { await Task.Delay(wait, ct); } catch (OperationCanceledException) { stop = true; } }
            if (stop || ct.IsCancellationRequested) { report(new(row.id, "skipped", "未提交")); continue; }
            first = false; report(new(row.id, "sending", "提交中"));
            var res = await submit(row);
            report(new(row.id, res.unknown ? "unknown" : res.ok ? "ok" : "failed", res.ok ? "115 已接收" : res.error));
            if (res.unknown || !res.ok && Regex.IsMatch(res.error, "登录|验证|频繁|次数|配额|额度|上限|限制|风控")) stop = true;
        }
    }
    public static async Task Test(Library lib)
    {
        Drafts.Test();
        string hash = new string('A', 40);
        var magnet = "magnet:?xt=urn:btih:" + hash;
        string web = "https://example.org/";
        var p = new CloudPlan(lib, string.Join("\n", new[]{
   magnet,magnet+"&dn=dup",web+"MIRD-270-CD1.mp4",web+"MIRD-270-CD3.mp4",web+"MIRD-270-CD3-LTX.mp4",
   "ed2k://|file|TEK-073.mp4|1024|"+hash[..32]+"|/","bad","http://localhost/test",web+"MIRD-270-CD2.mp4",web+"file%20one.mp4",web+"file%20two.mp4"
  }), [new(hash, "", "done", "", 100, "", "", "", false, true) { url = web + "file%20one.mp4" }], []);
        if (!p.rows.Where(x => x.chosen).Select(x => x.id).SequenceEqual([1, 5, 11]) || !p.rows[4].cover || p.rows[5].type != "ED2K" || !p.rows[9].locked) throw new Exception("selection");
        var d = new Draft(1, 1, "", "MIRD-270", "sample", "", "磁力", 0, false);
        var q = new CloudPlan(lib, magnet + "\ninvalid", [], [], [d, d with { uncertain = true }]);
        if (q.rows[0].code != "MIRD-270" || !q.rows[1].locked) throw new Exception("draft sources");
        var sent = new List<Submission>(); int cnt = 0;
        await Run(p.rows.Where(x => x.chosen), x => Task.FromResult(++cnt == 1 ? new CloudReply(true, "", "") : new(false, "", "timeout", true)), sent.Add, default, 0);
        if (cnt != 2 || sent.Last().state != "skipped" || !sent.Any(z => z.state == "unknown")) throw new Exception("uncertain");
        if (!Drive.Interpret(JsonSerializer.Deserialize<JsonElement>("{\"state\":true,\"data\":{\"info_hash\":\"x\"}}")).ok || Drive.Interpret(JsonSerializer.Deserialize<JsonElement>("{\"state\":false,\"error\":\"拒绝\"}")).ok) throw new Exception("api");
        if (Parse("magnet:?xt=urn:btih:" + new string('A', 32))!.identity != "bt:" + new string('0', 40)) throw new Exception("base32");
        File.WriteAllText(Paths.Data("cloud-test.txt"), "PASS: persistent drafts, retry handling, 11 input rows, 3 selected. ED2K, magnet, HTTP, duplicate, CD, LTX, invalid, existing, submit/unknown/stop.");
    }
}
