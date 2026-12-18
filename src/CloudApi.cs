using System.Net.Http;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.IO;
namespace Local115;

// 115's published client wire format. Only the service public key is used.
// Protocol references: p115client clouddownload_request and p115cipher.
static class CloudPacket
{
    static readonly byte[] Modulus = Convert.FromHexString("8686980c0f5a24c4b9d43020cd2c22703ff3f450756529058b1cf88f09b8602136477198a6e2683149659bd122c33592fdb5ad47944ad1ea4d36c6b172aad6338c3bb6ac6227502d010993ac967d1aef00f0c8e038de2e4d3bc2ec368af2e9f10a6f1eda4f7262f136420c07c331b871bf139f74f3010e3c4fe57df3afb71683");
    static byte[] Mask(ReadOnlySpan<byte> seed, byte[] table)
    {
        var mask = new byte[table.Length];
        for (int i = 0; i < mask.Length; i++) mask[i] = (byte)((seed[i] + table[i]) ^ table[^(i + 1)]);
        return mask;
    }
    static void Mix(Span<byte> b, byte[] mask)
    {
        int prefix = b.Length % 4;
        for (int i = 0; i < b.Length; i++) b[i] ^= mask[i < prefix ? i : (i - prefix) % mask.Length];
    }
    public static (string payload, byte[] responseKey) Encode(Dictionary<string, string> map)
    {
        var seed = RandomNumberGenerator.GetBytes(16);
        var key = Mask(seed, [240, 191, 26, 125]);
        byte[] text = JsonSerializer.SerializeToUtf8Bytes(map);
        Mix(text, key); Array.Reverse(text); Mix(text, Convert.FromHexString("7806AD4C33865D184C013F46"));
        byte[] packet = [.. seed, .. text];
        using var rsa = RSA.Create();
        rsa.ImportParameters(new RSAParameters { Modulus = Modulus, Exponent = [1, 0, 1] });
        using var result = new MemoryStream();
        foreach (var chunk in packet.Chunk(117)) result.Write(rsa.Encrypt(chunk, RSAEncryptionPadding.Pkcs1));
        return (Convert.ToBase64String(result.ToArray()), key);
    }
    public static JsonElement Read(string field, byte[] key)
    {
        byte[] bytes = Convert.FromBase64String(field);
        if (bytes.Length < 128 || bytes.Length > 512 * 1024 || bytes.Length % 128 != 0) throw new InvalidDataException();
        using var body = new MemoryStream();
        var modulus = new BigInteger(Modulus, true, true);
        foreach (var chunk in bytes.Chunk(128))
        {
            var block = BigInteger.ModPow(new BigInteger(chunk, true, true), 65537, modulus).ToByteArray(true, true);
            int cut = Array.IndexOf(block, (byte)0);
            if (cut < 1) throw new InvalidDataException();
            body.Write(block.AsSpan(cut + 1));
        }
        var plain = body.ToArray();
        var response = Mask(plain.AsSpan(0, 16), [240, 125, 155, 38, 42, 143, 215, 235, 50, 186, 255, 92]);
        var text = plain.AsSpan(16); Mix(text, response); text.Reverse(); Mix(text, key);
        return JsonSerializer.Deserialize<JsonElement>(text);
    }
}
record CloudReply(bool ok, string hash, string error, bool unknown = false);
record CloudItem(string hash, string title, string status, string label, double percent, string size, string speed, string folder, bool restart, bool canCopy)
{
    [System.Text.Json.Serialization.JsonIgnore] public string url { get; init; } = "";
}
record TaskPage(int page, int pages, int count, int quota, int total, List<CloudItem> rows);
record Destination(string id, string path);
static partial class Drive
{
    const string CloudHost = "https://clouddownload.115.com/";
    const string CloudVersion = "36.2.28";
    static async Task<JsonElement> CloudRequest(Library lib, string action, Dictionary<string, string> form, CancellationToken ct)
    {
        bool packet = action is "add_task_url" or "get_quota_info";
        if (!packet && action is not ("task_lists" or "restart")) throw new InvalidOperationException();
        bool read = action == "task_lists";
        var uri = CloudHost + (packet ? "lixianssp/" : "web/") + "?ac=" + action;
        if (read) uri += "&" + await new FormUrlEncodedContent(form).ReadAsStringAsync(ct);
        using var request = new HttpRequestMessage(read ? HttpMethod.Get : HttpMethod.Post, uri);
        request.Headers.Referrer = new Uri("https://115.com/");
        request.Headers.Add("Cookie", Current(lib));
        byte[]? key = null;
        if (packet)
        {
            request.Headers.UserAgent.ParseAdd($"Mozilla/5.0 115disk/{CloudVersion} 115Browser/{CloudVersion} 115wangpan_android/{CloudVersion}");
            form["app_ver"] = CloudVersion; form["ac"] = action;
            var wire = CloudPacket.Encode(form); key = wire.responseKey;
            request.Content = new FormUrlEncodedContent(new Dictionary<string, string> { { "data", wire.payload } });
        }
        else
        {
            request.Headers.UserAgent.ParseAdd(Agent);
            if (!read) request.Content = new FormUrlEncodedContent(form);
        }
        using var response = await api.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        var root = JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsByteArrayAsync(ct));
        if (key != null && root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.String && data.GetString() is { Length: > 0 } s)
        {
            var inner = CloudPacket.Read(s, key);
            if (root.S("state") is "False" or "0") return root;
            if (inner.ValueKind == JsonValueKind.Object)
            {
                var values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(root.GetRawText())!;
                foreach (var pair in inner.EnumerateObject()) values[pair.Name] = pair.Value;
                return JsonSerializer.SerializeToElement(values);
            }
        }
        return root;
    }
    static int N(JsonElement j, string k, int fallback = 0) => int.TryParse(j.S(k), out int n) ? n : fallback;
    static string Reason(JsonElement r)
    {
        var text = new[] { "error_msg", "error", "message", "msg", "status_text", "errstr" }.Select(k => r.S(k)).FirstOrDefault(x => x.Length > 1 && !x.Contains("://") && x.Length <= 180);
        var n = new[] { "errcode", "errno", "errNo", "code" }.Select(k => r.S(k)).FirstOrDefault(x => x != "" && x != "0");
        return (text ?? "请检查登录状态、下载额度或链接有效性") + (n == null ? "" : " (" + n + ")");
    }
    internal static CloudReply Interpret(JsonElement r)
    {
        if (r.S("state") is "False" or "0") return new(false, "", Reason(r));
        if (r.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
        {
            if (data.S("state") is "False" or "0") return new(false, "", Reason(data));
            if (data.S("info_hash") != "") return new(true, data.S("info_hash"), "");
        }
        if (r.S("state") is "True" or "1") return new(true, r.S("info_hash"), "");
        return new(false, "", "返回格式未知，请先刷新任务列表", true);
    }
    public static Task<CloudReply> Enqueue(Library lib, string link, string folder, CancellationToken ct) =>
     SubmitOne(lib, "add_task_url", new() { { "url", link }, { "wp_path_id", folder } }, ct);
    public static Task<CloudReply> Restart(Library lib, string hash, CancellationToken ct) =>
     SubmitOne(lib, "restart", new() { { "info_hash", hash } }, ct);
    static async Task<CloudReply> SubmitOne(Library lib, string action, Dictionary<string, string> fields, CancellationToken ct)
    {
        try { return Interpret(await CloudRequest(lib, action, fields, ct)); }
        catch { return new(false, "", "提交结果未知，请先刷新任务列表，勿重复提交", true); }
    }
    public static TaskPage ParsePage(JsonElement root, int page)
    {
        if (root.S("state") is "False" or "0") throw new Exception(Reason(root));
        if (!root.TryGetProperty("tasks", out var rows) || rows.ValueKind != JsonValueKind.Array)
        {
            if (root.S("count") == "0") return new(1, 1, 0, N(root, "quota"), N(root, "total"), []);
            throw new Exception("115 任务列表不可用，请检查授权");
        }
        List<CloudItem> list = [];
        foreach (var j in rows.EnumerateArray())
        {
            var status = j.S("display_status"); int code = N(j, "status", -99);
            string label = j.S("status_text");
            string group = status == "finished" || code == 2 ? "done" : status == "failed" || code < 0 || code == 3 || label.Contains("失败") ? "failed" : status.Contains("pause") || label.Contains("暂停") ? "paused" : "active";
            string url = j.S("url"), name = j.S("name"), hash = j.S("info_hash");
            double.TryParse(j.S("percentDone"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double pct);
            if (!double.IsFinite(pct)) pct = 0;
            list.Add(new(hash, name.Length == 0 ? "未命名任务" : name, group, label.Length > 0 ? label : status, Math.Clamp(pct, 0, 100), j.S("size"), j.S("rateDownload"), j.S("wp_path_id"), j.S("available_actions").Contains("restart"), url.Length > 0) { url = url });
        }
        return new(N(root, "page", page), Math.Max(1, N(root, "page_count", 1)), N(root, "count", list.Count), N(root, "quota"), N(root, "total"), list);
    }
    public static async Task<TaskPage> CloudPage(Library lib, int page, CancellationToken ct)
    {
        var x = await CloudRequest(lib, "task_lists", new() { { "page", page.ToString() }, { "page_size", "100" }, { "stat", "0" } }, ct);
        return ParsePage(x, page);
    }
    public static async Task<string> CheckPacket(Library lib)
    {
        var r = await CloudRequest(lib, "get_quota_info", new(), default);
        return "read-only quota state=" + r.S("state") + " fields=" + string.Join(",", r.EnumerateObject().Select(x => x.Name).Take(12)) + " code=" + N(r, "errcode");
    }
    public static async Task<List<Destination>> Folders(Library lib, Destination parent, CancellationToken ct)
    {
        var items = new List<Destination>(); int offset = 0;
        do
        {
            var r = (await Query(Web + $"files?aid=1&cid={parent.id}&cur=1&show_dir=1&nf=1&offset={offset}&limit=500&record_open_time=0&format=json", Current(lib), cancel: ct)).json;
            if (r.S("cid") != parent.id || N(r, "offset") != offset) throw new Exception("目录列表已变化，请重试");
            var rows = r.GetProperty("data");
            foreach (var x in rows.EnumerateArray())
            {
                if (x.S("fid") is not ("" or "0") || x.S("pid") != parent.id || !Regex.IsMatch(x.S("cid"), @"^\d+$")) continue;
                items.Add(new(x.S("cid"), parent.path.TrimEnd('/') + "/" + x.S("n")));
            }
            offset += rows.GetArrayLength();
            if (offset >= N(r, "count") || rows.GetArrayLength() == 0) break;
            await Task.Delay(400, ct);
        } while (true); return items;
    }
    public static async Task CheckDestination(Library lib, Destination folder, CancellationToken ct)
    {
        if ((await ResolveDestination(lib, folder.id, ct)).path != folder.path) throw new Exception("目标目录有变化，请重新选择");
    }
    public static async Task<Destination> ResolveDestination(Library lib, string id, CancellationToken ct)
    {
        if (lib.Get("account") == null) throw new Exception("请先同步一次片库，再添加任务");
        if (!Regex.IsMatch(id, @"^\d+$")) throw new Exception("目录 ID 无效");
        if (id == "0") return new("0", "/");
        var d = (await Query(Web + "category/get?cid=" + id, Current(lib), cancel: ct)).json;
        var current = "/" + string.Join("/", d.GetProperty("paths").EnumerateArray().Where(z => z.S("file_id") != "0").Select(z => z.S("file_name")).Append(d.S("file_name")));
        if (d.S("sha1") != "" || d.S("file_name") == "" || (d.S("file_id") != "" && d.S("file_id") != id))
            throw new Exception("目标目录已失效，请在云下载中重新选择");
        return new(id, current);
    }
}
