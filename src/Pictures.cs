using System.IO;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HtmlAgilityPack;
namespace Local115;
static class Pictures
{
    static readonly HttpClient net = new(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(16), MaxResponseContentBufferSize = 10 * 1024 * 1024 };
    static readonly SemaphoreSlim gate = new(4);
    static readonly SemaphoreSlim preview = new(2);
    static DateTime pause;
    public static bool Cloud(Movie m) => m.meta == null && m.covers.Length > 0;
    sealed record Downloaded(byte[] Full, byte[] Thumb);
    static readonly Dictionary<string,Task<Downloaded?>> jobs = [];
    // Cache compressed thumbnails only. Custom artwork always uses the current file.
    const int MemoryLimit = 8 * 1024 * 1024;
    static readonly Dictionary<string,byte[]> thumbnails = [];
    static readonly Queue<string> insertionOrder = [];
    static int buffered;
    static byte[] Remember(string path, byte[] data)
    {
        if (data.Length > MemoryLimit) return data;
        lock (thumbnails)
        {
            if (thumbnails.ContainsKey(path)) return data;
            while (buffered + data.Length > MemoryLimit)
                if (thumbnails.Remove(insertionOrder.Dequeue(), out var removed)) buffered -= removed.Length;
            thumbnails.Add(path, data);
            insertionOrder.Enqueue(path);
            buffered += data.Length;
        }
        return data;
    }
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> failed = new();
    public static string Hash(string x) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(x)))[..32];
    public static string Custom(string key) => Path.Combine(Paths.Data("covers"), Hash(key) + ".jpg");
    public static string ImagePath(Movie m, bool small) => Paths.Cache((small ? "thumb/" : "full/") + Hash(m.key + "|" + m.meta?.mid + "|" + m.covers.FirstOrDefault()) + ".jpg");
    static bool Allowed(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https" && u.IsDefaultPort && u.Host is "static.115.com" or "pics.dmm.co.jp" or "pics.dmm.com" or "image.mgstage.com" or "www.mgstage.com";
    public static byte[] Shrink(byte[] raw, int size)
    {
        using var stream = new MemoryStream(raw);
        var source = new BitmapImage(); source.BeginInit(); source.CacheOption = BitmapCacheOption.OnLoad;
        source.DecodePixelWidth = size; source.StreamSource = stream; source.EndInit(); source.Freeze();
        if (source.PixelHeight < 75 || source.PixelHeight > 4096) throw new InvalidDataException();
        var enc = new JpegBitmapEncoder { QualityLevel = 88 }; enc.Frames.Add(BitmapFrame.Create(source));
        using var ms = new MemoryStream(); enc.Save(ms); return ms.ToArray();
    }
    public static async Task<byte[]?> Get(Movie m, bool small = true)
    {
        if (m.custom)
        {
            var custom = Custom(m.key);
            if (File.Exists(custom)) return await File.ReadAllBytesAsync(custom);
        }
        var path = ImagePath(m, small);
        if (small) lock (thumbnails) if (thumbnails.TryGetValue(path, out var bytes)) return bytes;
        if (File.Exists(path))
        {
            var data = await File.ReadAllBytesAsync(path);
            return small ? Remember(path, data) : data;
        }
        if (m.covers.Length == 0 || failed.TryGetValue(path, out var until) && until > DateTime.UtcNow) return null;
        if (Cloud(m) && pause > DateTime.UtcNow) return null;
        var big = small ? ImagePath(m, false) : path;
        Task<Downloaded?> job;
        lock (jobs)
        {
            if (!jobs.TryGetValue(big, out job!))
                jobs[big] = job = Download(m, big, small ? path : ImagePath(m, true));
        }
        try
        {
            if (await job is { } result) return small ? Remember(path, result.Thumb) : result.Full;
            return File.Exists(path) ? await File.ReadAllBytesAsync(path) : null;
        }
        finally { lock (jobs) if (jobs.GetValueOrDefault(big) == job) jobs.Remove(big); }
    }
    static async Task<Downloaded?> Download(Movie m, string big, string thumb)
    {
        var limit = Cloud(m) ? preview : gate; await limit.WaitAsync();
        try
        {
            if (File.Exists(big) && File.Exists(thumb)) return null;
            foreach (string url in m.covers.Where(Allowed))
            {
                try
                {
                    if (Cloud(m) && pause > DateTime.UtcNow) return null;
                    using var req = new HttpRequestMessage(HttpMethod.Get, url);
                    req.Headers.UserAgent.ParseAdd("115Local/1.0");
                    req.Headers.Referrer = new Uri(url.StartsWith("https://static.115.com/") ? "https://115.com/" : url.Contains("mgstage.com/") ? "https://www.mgstage.com/" : "https://www.dmm.co.jp/");
                    using var resp = await net.SendAsync(req);
                    if (!resp.IsSuccessStatusCode || resp.Content.Headers.ContentType?.MediaType?.StartsWith("image/") != true) continue;
                    byte[] raw = await resp.Content.ReadAsByteArrayAsync();
                    if (raw.Length < 3000) continue;
                    byte[] mini = Shrink(raw, 640);
                    foreach (var (file, bytes) in new[] { (thumb, mini), (big, raw) })
                    {
                        var tmp = file + ".tmp"; await File.WriteAllBytesAsync(tmp, bytes); File.Move(tmp, file, true);
                    }
                    return new(raw, mini);
                }
                catch (HttpRequestException failure)
                {
                    if (Cloud(m) && failure.HttpRequestError is HttpRequestError.SecureConnectionError or HttpRequestError.NameResolutionError) pause = DateTime.UtcNow.AddMinutes(4);
                }
                catch { }
            }
            failed[big] = failed[thumb] = DateTime.UtcNow.AddMinutes(20); return null;
        }
        finally { limit.Release(); }
    }
    static void ClearMemory()
    {
        lock (thumbnails) { thumbnails.Clear(); insertionOrder.Clear(); buffered = 0; }
    }
    public static void Retry() { ClearMemory(); failed.Clear(); pause = default; }
    public static void Trim(int gb)
    {
        if (gb <= 0) return;
        var files = new DirectoryInfo(Paths.Cache("full")).GetFiles("*.jpg");
        long bytes = files.Sum(x => x.Length) + new DirectoryInfo(Paths.Cache("thumb")).GetFiles("*.jpg").Sum(x => x.Length);
        if (bytes <= gb * 1073741824L) return;
        ClearMemory();
        foreach (var f in files.OrderBy(x => x.LastWriteTimeUtc))
        {
            if (bytes <= gb * 1073741824L) break;
            var t = new FileInfo(Paths.Cache("thumb/" + f.Name));
            try { bytes -= f.Length; f.Delete(); if (t.Exists) { bytes -= t.Length; t.Delete(); } } catch { }
        }
    }
    public static async Task<int> Update(Library lib, string ym, Action<string> status, CancellationToken ct)
    {
        if (!Regex.IsMatch(ym, @"^\d{4}-(?:0[1-9]|1[012])$")) throw new Exception("月份无效");
        string home = "https://avdanyuwiki.com/" + ym.Replace('-', '/') + "/";
        int pages = 1, n = 0;
        for (int i = 1; i <= pages; i++)
        {
            ct.ThrowIfCancellationRequested(); status($"更新 {ym}  ·  第 {i} / {pages} 页");
            using var response = await net.GetAsync(i == 1 ? home : home + "page/" + i + "/", ct);
            if (!response.IsSuccessStatusCode) throw new Exception("资料源暂不可用或需要验证，已有资料不受影响");
            var html = await response.Content.ReadAsStringAsync(ct);
            var doc = new HtmlDocument(); doc.LoadHtml(html);
            var articles = doc.DocumentNode.SelectNodes("//article");
            if (articles == null) throw new Exception("资料源无可解析作品，已暂停更新");
            if (i == 1) foreach (Match a in Regex.Matches(html, Regex.Escape(home) + @"page/(\d+)/")) pages = Math.Max(pages, Math.Min(200, int.Parse(a.Groups[1].Value)));
            foreach (var article in articles)
            {
                string Text(HtmlNode? z) => WebUtility.HtmlDecode(z?.InnerText ?? "").Trim();
                var fields = new Dictionary<string, string>();
                foreach (var b in article.Descendants("p").Concat(article.Descendants("div")).Where(b => b.InnerHtml.Contains("<br") && b.InnerHtml.Length < 24000))
                {
                    foreach (var line in Regex.Split(b.InnerHtml, @"<br\s*/?>"))
                    {
                        var pair = Regex.Match(WebUtility.HtmlDecode(Regex.Replace(line, "<[^>]*>", "")).Trim(), @"^([^:：\n]{1,15})[:：]\s*(.+)");
                        if (pair.Success) fields[pair.Groups[1].Value.Trim()] = pair.Groups[2].Value.Trim();
                    }
                }
                string F(string k) => fields.GetValueOrDefault(k, "");
                string[] Split(string k) => Regex.Split(F(k), @"[\s、,]+").Where(z => z != "").ToArray();
                var widget = article.SelectSingleNode(".//script[@id='mgs_Widget_affiliate']")?.GetAttributeValue("src", "") ?? "";
                var cs = new[] { F("配信品番"), F("メーカー品番"), F("品番"), Regex.Match(widget, @"[?&]p=([\w-]+)").Groups[1].Value };
                string title = Text(article.SelectSingleNode(".//h2|.//h1"));
                if (title == "") continue;
                var img = article.SelectSingleNode(".//img")?.GetAttributeValue("src", "") ?? "";
                var m = new Meta { mid = -1, title = title, codes = cs, cover = Allowed(img) ? img : "", cast = Split(F("出演女優") != "" ? "出演女優" : "出演"), actors = Split("出演男優"), director = F("監督"), duration = F("収録時間"), studio = F("メーカー"), label = F("レーベル"), series = F("シリーズ"), tags = Split("ジャンル"), date = F("商品発売日") != "" ? F("商品発売日") : F("配信開始日") };
                bool saved = false;
                foreach (var code in cs.Where(x => Regex.IsMatch(x, @"^[a-zA-Z0-9_-]{4,26}$")).Select(Codes.Key).Distinct())
                {
                    if (code.Length < 4 || lib.Find(code).Count > 0) continue;
                    lib.Exec("insert or ignore into updates values($a,$b)", code, JsonSerializer.Serialize(m)); saved = true;
                }
                if (saved) n++;
            }
            await Task.Delay(1400, ct);
        }
        return n;
    }
}
