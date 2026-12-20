using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace Local115;
static partial class Drive
{
    public static ITidy Tidy(Library lib) => new TidyClient(Current(lib));
    sealed class TidyClient(string session) : ITidy
    {
        public string AccountId { get; } = Account(session);
        static void Id(string id, bool root = false)
        {
            if (!(root && id == "0") && !Regex.IsMatch(id, @"^[1-9][0-9]{0,23}$")) throw new Exception("115 项目标识无效");
        }
        async Task<JsonElement> Call(string path, CancellationToken ct, string? body = null)
        {
            await Task.Delay(200, ct);
            var j = (await Query(Web + path, session, body, ct)).json;
            if (!j.TryGetProperty("state", out var state) || state.ValueKind != JsonValueKind.True) throw new Exception("115 未返回明确的成功状态");
            return j;
        }
        public async Task<TFile[]> List(TFile folder, CancellationToken ct)
        {
            string id = folder.id; Id(id, true);
            Dictionary<string, TFile> items = []; int total = -1;
            do
            {
                int start = items.Count;
                var page = await Call($"files?aid=1&cid={id}&cur=1&show_dir=1&limit=100&offset={start}&record_open_time=0&format=json&o=file_name&asc=1", ct);
                if (total < 0) total = int.Parse(page.S("count"));
                if (total < 0 || page.S("cid") != id || page.S("offset") != start.ToString() || page.S("count") != total.ToString()) throw new Exception("目录分页发生变化，请重新扫描");
                foreach (var x in page.GetProperty("data").EnumerateArray())
                {
                    bool dir = x.S("fid") is "" or "0";
                    var fid = x.S(dir ? "cid" : "fid"); Id(fid);
                    if (x.S(dir ? "pid" : "cid") != id || x.S("n") == "" || fid == id) throw new Exception("目录返回异常，请稍后重试");
                    var f = new TFile(fid, id, x.S("n"), folder.full, dir, dir ? 0 : long.Parse(x.S("s")), dir ? "" : x.S("sha").ToUpperInvariant(), x.S("m") is "1" or "True" || x.S("is_mark") == "1");
                    if (!items.TryAdd(fid, f)) throw new Exception("115 分页重复，请重新扫描");
                }
                if (items.Count > total || items.Count == start && start < total) throw new Exception("未能完整读取目录");
            } while (items.Count < total);
            return items.Values.ToArray();
        }
        public async Task<TInfo> Detail(string id, CancellationToken ct)
        {
            if (id == "0") return new(TidyRules.Root, false, []);
            Id(id);
            var d = await Call("category/get?cid=" + id, ct);
            var paths = d.GetProperty("paths").EnumerateArray().ToArray();
            var ids = paths.Select(x => x.S("file_id")).ToArray();
            if (ids.Length == 0 || d.S("file_name") == "") throw new Exception("115 未返回完整路径");
            foreach (var ancestor in ids) Id(ancestor, true);
            var dir = "/" + string.Join("/", paths.Where(x => x.S("file_id") != "0").Select(x => x.S("file_name")));
            var sha = d.S("sha1").ToUpperInvariant();
            var folder = d.S("file_category") == "0" && sha == "";
            var f = new TFile(id, ids.Last(), d.S("file_name"), dir, folder, long.TryParse(d.S("size"), out var size) ? size : 0, sha, d.S("is_mark") == "1");
            return new(f, folder && d.S("count") == "0" && d.S("folder_count") == "0", ids);
        }
        public async Task<string> Write(TStep step, CancellationToken ct)
        {
            var id = step.item?.id ?? ""; var dest = step.target; Id(dest, true);
            if (step.op != "mkdir") Id(id);
            var name = Uri.EscapeDataString(step.name);
            var (path, body) = step.op switch
            {
                "mkdir" => ("files/add", $"pid={dest}&cname={name}"),
                "rename" => ("files/batch_rename", $"files_new_name%5B{id}%5D={name}"),
                "move" => ("files/move", $"fid%5B0%5D={id}&pid={dest}"),
                "trash" => ("rb/delete", $"fid%5B0%5D={id}&pid={dest}"),
                _ => throw new Exception("不支持的整理动作")
            };
            var r = await Call(path, ct, body);
            if (step.op == "mkdir")
            {
                id = r.S("cid");
                if (id == "" && r.TryGetProperty("data", out var data)) id = data.S("cid");
                if (id == "") id = r.S("file_id");
                Id(id);
            }
            return id;
        }
    }
}
