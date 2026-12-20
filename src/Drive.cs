using System.IO;
using System.Text;
using System.Text.Json;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
namespace Local115;
record StreamInfo(string Url, string Cookie, bool Original, StreamInfo? Alternate = null);
static partial class Drive
{
    public const string Agent = "Drive115Local/1.0";
    static readonly string Own = Paths.Data("desktop.dpapi");
    static readonly string Legacy = Paths.Data("linux.dpapi");
    static readonly string Shared = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Drive115-LocalMCP", "session.dpapi");
    public static bool Signed => File.Exists(Own) || File.Exists(Legacy) || File.Exists(Shared);
    static readonly HttpClient api = new(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(25) };
    static string Session()
    {
        if (!Signed) throw new Exception("请先扫码登录 115");
        var f = File.Exists(Own) ? Own : File.Exists(Legacy) ? Legacy : Shared;
        var bytes = ProtectedData.Unprotect(Convert.FromHexString(File.ReadAllText(f).Trim()), null, DataProtectionScope.CurrentUser);
        try { return Encoding.Unicode.GetString(bytes); } finally { CryptographicOperations.ZeroMemory(bytes); }
    }
    static string S(this JsonElement o, string key) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(key, out var v) ? v.ToString() : "";
    static async Task<(JsonElement json, string cookie)> Query(string url, string? auth = null, string? post = null, CancellationToken cancel = default, bool retryPlayback = false)
    {
        using var req = new HttpRequestMessage(post == null ? HttpMethod.Get : HttpMethod.Post, url);
        req.Headers.UserAgent.ParseAdd(Agent);
        if (auth != null)
        {
            if (req.RequestUri?.Host != "webapi.115.com") throw new Exception("授权域名不匹配");
            req.Headers.Add("Cookie", auth);
        }
        if (post != null) req.Content = new StringContent(post, Encoding.UTF8, "application/x-www-form-urlencoded");
        using var res = await api.SendAsync(req, cancel);
        if (retryPlayback && post == null && (int)res.StatusCode is 429 or 502 or 503 or 504)
        {
            var retry = res.Headers.RetryAfter;
            var delay = retry?.Delta ?? retry?.Date - DateTimeOffset.UtcNow ?? TimeSpan.FromSeconds(2);
            if (delay <= TimeSpan.FromSeconds(8))
            {
                await Task.Delay(delay < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : delay, cancel);
                return await Query(url, auth, cancel: cancel);
            }
        }
        if (!res.IsSuccessStatusCode) throw new Exception("115 请求失败，状态 " + (int)res.StatusCode);
        var cookie = res.Headers.TryGetValues("Set-Cookie", out var cs) ? string.Join("; ", cs.Select(x => x.Split(';')[0])) : "";
        using var doc = JsonDocument.Parse(await res.Content.ReadAsByteArrayAsync(cancel));
        var root = doc.RootElement;
        if (root.S("state") is "False" or "0") throw new Exception("115 请求未成功，请检查登录或播放权限 " + root.S("errno"));
        return (root.Clone(), cookie);
    }
    static string Account(string cookie) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Regex.Match(cookie, @"UID=(\d+)").Groups[1].Value)));
    static string Current(Library lib)
    {
        string s = Session();
        if (lib.Get("account") is string owner && owner != Account(s)) throw new Exception("当前登录与片库账号不同，已停止");
        return s;
    }
    internal static string Device(string device) => device switch
    {
        "mac" => "os_mac",
        "windows" => "os_windows",
        "linux" => "os_linux",
        _ => throw new Exception("请选择有效的授权端")
    };
    const string QrHome = "https://qrcodeapi.115.com/";
    static async Task<(JsonElement token, string uid, byte[] png)> Challenge(string device, CancellationToken ct)
    {
        _ = Device(device);
        var t = (await Query(QrHome + "api/1.0/web/1.0/token/", cancel: ct)).json.GetProperty("data");
        string uid = Uri.EscapeDataString(t.S("uid"));
        if (uid == "" || t.S("sign") == "" || !long.TryParse(t.S("time"), out _)) throw new Exception("二维码申请失败，请刷新");
        var raw = await api.GetByteArrayAsync(QrHome + "api/1.0/" + device + "/1.0/qrcode?uid=" + uid, ct);
        if (raw.Length < 100 || raw.Length > 2000000 || raw[0] != 137 || raw[1] != 80) throw new Exception("未取得有效二维码");
        return (t, uid, raw);
    }
    public static async Task CheckQr()
    {
        foreach (var device in new[] { "linux", "mac", "windows" })
        {
            var (_, _, png) = await Challenge(device, default);
            File.AppendAllText(Paths.Data("qr-test.txt"), device + " png=" + png.Length + " bytes\n");
            await Task.Delay(900);
        }
    }
    public static async Task Login(Library lib, string device, Action<string, string> update, CancellationToken ct)
    {
        var end = DateTime.UtcNow.AddSeconds(140);
        var (t, uid, raw) = await Challenge(device, ct);
        ct.ThrowIfCancellationRequested();
        update("code", "data:image/png;base64," + Convert.ToBase64String(raw));
        bool scanned = false;
        while (DateTime.UtcNow < end)
        {
            await Task.Delay(1500, ct);
            JsonElement state;
            try { state = (await Query(QrHome + "get/status/?uid=" + uid + "&time=" + t.S("time") + "&sign=" + Uri.EscapeDataString(t.S("sign")), cancel: ct)).json.GetProperty("data"); }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { continue; }
            string status = state.S("status");
            if (status.StartsWith('-')) throw new Exception(status == "-2" ? "手机端已取消授权" : "二维码已过期，请刷新");
            if (status == "1" && !scanned) { scanned = true; update("scanned", "已扫码，请在 115 手机 App 确认登录"); }
            if (status != "2") continue;
            update("checking", "已确认，正在验证账号…");
            var c = (await Query(QrHome + "app/1.0/" + Device(device) + "/1.0/login/qrcode/", post: "account=" + uid, cancel: ct)).json.GetProperty("data").GetProperty("cookie");
            if (!Regex.IsMatch(c.S("UID"), @"^\d+") || c.S("SEID") == "" || c.S("CID") == "") throw new Exception("115 未签发完整授权");
            string session = string.Join("; ", new[] { "UID", "CID", "SEID", "KID" }.Where(k => c.S(k) != "").Select(k => k + "=" + c.S(k)));
            if (lib.Get("account") is string owner && owner != Account(session)) throw new Exception("扫码账号与当前片库不一致，已保留原授权");
            await Query(Web + "files?aid=1&cid=0&limit=1&offset=0&record_open_time=0", session, cancel: ct);
            byte[] bytes = Encoding.Unicode.GetBytes(session);
            try
            {
                var secret = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
                await File.WriteAllTextAsync(Own + ".tmp", Convert.ToHexString(secret), ct);
                ct.ThrowIfCancellationRequested();
                File.Move(Own + ".tmp", Own, true);
                lib.Set("login-device", device);
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
            return;
        }
        throw new Exception("二维码已过期，请刷新");
    }
    const string Web = "https://webapi.115.com/";
    public static async Task<List<Video>> Scan(Library lib, Action<string> status, CancellationToken ct, bool deep)
    {
        var s = Current(lib);
        var files = new Dictionary<string, Video>(); int total = -1;
        do
        {
            var offset = files.Count;
            var page = (await Query(Web + "files?aid=1&cid=0&cur=0&show_dir=0&type=4&limit=1000&offset=" + offset + "&record_open_time=0&format=json&o=file_size&asc=0", s, cancel: ct)).json;
            if (total < 0) total = int.Parse(page.S("count"));
            if (total <= 0 || page.S("cid") != "0" || offset.ToString() != page.S("offset") || total.ToString() != page.S("count")) throw new Exception("清单变化，请稍后同步");
            foreach (var r in page.GetProperty("data").EnumerateArray())
            {
                var f = new Video { id = r.S("fid"), name = r.S("n"), parent_id = r.S("cid"), sha1 = r.S("sha"), bytes = long.Parse(r.S("s")) };
                if (!Regex.IsMatch(f.id, @"^\d+$") || !Regex.IsMatch(f.parent_id, @"^\d+$") || f.name == "" || !files.TryAdd(f.id, f)) throw new Exception("分页重复或资料缺失，未替换片库");
                f.added = long.Parse(f.id);
            }
            if (files.Count == offset || files.Count > total) throw new Exception("视频清单不完整");
            status($"同步视频  {files.Count:N0} / {total:N0}");
            await Task.Delay(720, ct);
        } while (files.Count < total);
        var old = lib.videos.ToDictionary(x => x.id);
        int common = files.Keys.Count(old.ContainsKey);
        if (common < old.Count * 0.65) throw new Exception("与原片库差异过大，请检查账号。已保留原清单");
        var paths = lib.videos.GroupBy(x => x.parent_id).ToDictionary(x => x.Key, x => x.First().path);
        var dirs = files.Values.GroupBy(x => x.parent_id).ToList();
        int n = 0;
        foreach (var g in dirs)
        {
            ct.ThrowIfCancellationRequested(); n++;
            if (g.Key == "0") paths[g.Key] = "/";
            else if (deep || !paths.ContainsKey(g.Key) || g.Any(x => !old.TryGetValue(x.id, out var prior) || prior.parent_id != g.Key))
            {
                status($"核对目录 {n} / {dirs.Count}");
                var d = (await Query(Web + "category/get?cid=" + g.Key, s, cancel: ct)).json;
                if (d.S("sha1") != "" || d.S("file_name") == "") throw new Exception("目录读取失败");
                paths[g.Key] = "/" + string.Join("/", d.GetProperty("paths").EnumerateArray().Where(y => y.S("file_id") != "0").Select(y => y.S("file_name")).Append(d.S("file_name")));
                await Task.Delay(480, ct);
            }
            foreach (var f in g) f.path = paths[g.Key];
        }
        ct.ThrowIfCancellationRequested();
        lib.Set("account", Account(s)); return files.Values.ToList();
    }
    public static async Task<StreamInfo> Stream(Library lib, Video v, CancellationToken ct = default)
    {
        var s = Current(lib);
        var d = (await Query(Web + "category/get?cid=" + v.id, s, cancel: ct, retryPlayback:true)).json;
        if (!string.Equals(d.S("sha1"), v.sha1, StringComparison.OrdinalIgnoreCase) || d.S("pick_code") == "") throw new Exception("文件已变动，请重新同步");
        var (p, token) = await Query(Web + "files/video?pickcode=" + Uri.EscapeDataString(d.S("pick_code")), s, cancel: ct, retryPlayback:true);
        static bool Allowed(string link) => Uri.TryCreate(link, UriKind.Absolute, out var u) &&
            u.Scheme == "https" && (u.Host.EndsWith(".115.com", StringComparison.Ordinal) || u.Host == "115.com");
        var link = p.S("origin_file_url");
        var preview = p.S("video_url");
        StreamInfo? hls = preview != link && Allowed(preview) ? new(preview,s,false) : null;
        if (Allowed(link)) return new(link,token,true,hls);
        return hls ?? throw new Exception("暂无可用的 115 播放地址");
    }
    public static async Task<HttpResponseMessage> Request(StreamInfo info, string? range, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, info.Url);
        req.Headers.UserAgent.ParseAdd(Agent); req.Headers.Referrer = new Uri("https://115.com/");
        req.Headers.Add("Cookie", info.Cookie);
        if (range != null) req.Headers.Range = System.Net.Http.Headers.RangeHeaderValue.Parse(range);
        return await api.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
    }
}
