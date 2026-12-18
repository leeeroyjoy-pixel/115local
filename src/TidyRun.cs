using System.IO;
using System.Text;
using System.Text.Json;
namespace Local115;
class TidyRun(ITidy api, TFile root, TOptions opt, string logs, DateTime? deadline = null)
{
    public readonly string token = Guid.NewGuid().ToString("N");
    public readonly DateTime expires = deadline ?? DateTime.UtcNow.AddHours(24);
    public List<TRow> rows { get; private set; } = [];
    public int files, folders, skipped, nohash;
    public bool used;
    public TPlan? plan;
    readonly HashSet<string> excluded = new(opt.exclude);
    readonly List<TFile> items = [];
    // Only directories actually entered during the scan can be inferred to be empty.
    readonly HashSet<string> visited = [];
    static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
    static bool Same(TFile x, TFile y) => x.id == y.id && x.parent == y.parent && x.folder == y.folder && x.full == y.full && x.name == y.name && (x.folder || x.hashed && x.sha == y.sha);
    async Task<TInfo> Current(TFile f, CancellationToken ct)
    {
        var d = await api.Detail(f.id, ct);
        Check(Same(f, d.item) && !excluded.Contains(f.id) && !d.ancestors.Any(excluded.Contains) && !TidyRules.Locked(d.item, opt.protect)
            && (root.id == "0" || root.id == f.id || d.ancestors.Contains(root.id)), "项目、保护状态或路径已变化，已停止。请重新扫描");
        return d;
    }
    public async Task Scan(Action<string> progress, CancellationToken ct)
    {
        Check(opt.depth >= 0 && opt.depth <= 64 && opt.find.Length <= 100 && opt.replace.Length <= 100 && opt.exclude.Length <= 10000, "请检查扫描选项");
        Check(root.folder && !TidyRules.Locked(root, opt.protect), "所选目录受保护，请更换目录或调整星标保护");
        await Current(root, ct);
        var queue = new Queue<(TFile dir, int depth)>(); queue.Enqueue((root, 0));
        HashSet<string> seen = [root.id], empty = [];
        while (queue.TryDequeue(out var entry))
        {
            var (dir, depth) = entry;
            ct.ThrowIfCancellationRequested();
            progress($"已扫描 {folders:N0} 个目录、{files:N0} 个文件 · {dir.full}");
            var list = await api.List(dir, ct); visited.Add(dir.id); folders++;
            if (list.Length == 0 && dir.id != root.id) empty.Add(dir.id);
            foreach (var f in list)
            {
                Check(seen.Add(f.id), "目录树发生变化，请重新扫描");
                items.Add(f);
                if (!f.folder) { files++; if (!f.hashed) nohash++; }
                if (TidyRules.Locked(f, opt.protect) || excluded.Contains(f.id)) { excluded.Add(f.id); continue; }
                if (f.folder)
                {
                    if (depth < opt.depth) queue.Enqueue((f, depth + 1));
                    else skipped++;
                }
            }
        }
        progress("正在本机生成清单…");
        rows = await Task.Run(() => TidyRules.Make(root, opt, items, empty, excluded), ct);
        ct.ThrowIfCancellationRequested();
    }
    public void Export()
    {
        Directory.CreateDirectory(logs);
        File.WriteAllText(Path.Combine(logs, token + "-scan.json"), JsonSerializer.Serialize(new { root, opt, files, folders, skipped, nohash, items, rows }, Format));
    }
    public TPlan Prepare(string scan, int[] indices)
    {
        plan = null;
        Check(!used && scan == token && DateTime.UtcNow < expires, "扫描已失效，请重新扫描");
        var ids = indices.ToHashSet();
        var selected = rows.Where(r => ids.Contains(r.index)).ToArray();
        Check(selected.Length > 0 && selected.Length == indices.Length && selected.Select(r => r.mode).Distinct().Count() == 1 && selected.All(r => r.action != ""), "每轮只能执行同一类清单中的可选项");
        var targets = selected.Select(x => x.item.id).ToHashSet();
        Check(targets.Count == selected.Length && selected.All(x => x.keep == null || !targets.Contains(x.keep.id)), "清单存在重复操作或涉及保留文件");
        List<TStep> steps = [];
        HashSet<string> refs = [];
        foreach (var r in selected)
        {
            if (r.target.StartsWith('@') && refs.Add(r.target)) steps.Add(new("mkdir", null, root.id, root.full, r.target[1..]));
            var f = r.item;
            if (r.action == "move" && r.name != f.name)
            {
                steps.Add(new("rename", f, f.parent, f.dir, r.name)); f = f with { name = r.name };
            }
            steps.Add(new(r.action, f, r.target, r.dest, r.name, r.keep));
        }
        return plan = new(Guid.NewGuid().ToString("N"), expires, root, opt, selected, steps.ToArray());
    }
    public static readonly JsonSerializerOptions Format = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public record Pending(TStep step, string id, string log, int index);
    static string PendingPath(string logs) => Path.Combine(logs, "pending.json");
    static void Durable(string file, string text, bool append = false)
    {
        using var fs = new FileStream(file, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read);
        fs.Write(Encoding.UTF8.GetBytes(text)); fs.Flush(true);
    }
    static void Record(string path, int i, TStep s, string id, string status)
    {
        string Q(string v) => "\"" + (v.TrimStart().FirstOrDefault() is '=' or '-' or '@' or '+' ? "'" : "") + v.Replace("\"", "\"\"") + "\"";
        string[] fields = [DateTime.Now.ToString("s"), i.ToString(), s.op, id, s.item?.full ?? "", s.op == "trash" ? "回收站" : s.dir.TrimEnd('/') + "/" + s.name, status];
        Durable(path, string.Join(",", fields.Select(Q)) + "\r\n", true);
    }
    static async Task<bool> Verify(ITidy api, TStep s, string id, CancellationToken ct)
    {
        if (s.op == "trash")
        {
            var parent = (await api.Detail(s.target, ct)).item;
            return parent.full == s.item!.dir && !(await api.List(parent, ct)).Any(x => x.id == id);
        }
        if (id == "") return false;
        var actual = (await api.Detail(id, ct)).item;
        return actual.parent == s.target && actual.dir == s.dir && actual.name == s.name && actual.folder == (s.op == "mkdir") && (actual.folder || actual.sha == s.item!.sha);
    }
    static FileStream Lock(string logs)
    {
        Directory.CreateDirectory(logs);
        return new FileStream(Path.Combine(logs, "run.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
    }
    public static bool HasPending(string logs) => File.Exists(PendingPath(logs));
    public static async Task<string> Audit(ITidy api, string logs, CancellationToken ct)
    {
        using var l = Lock(logs);
        string path = PendingPath(logs);
        if (!File.Exists(path)) return "没有待核验的操作";
        var p = JsonSerializer.Deserialize<Pending>(File.ReadAllText(path))!;
        var s = p.step;
        string id = p.id;
        if (s.op == "mkdir" && id == "")
        {
            var dir = (await api.Detail(s.target, ct)).item;
            var matches = (await api.List(dir, ct)).Where(x => x.folder && x.name == s.name).ToArray();
            if (matches.Length == 1) id = matches[0].id;
        }
        bool ok = false;
        if (s.op == "mkdir" && id == "") ok = false;
        else if (s.op == "trash" || s.op == "mkdir") ok = await Verify(api, s, id, ct);
        else
        {
            var d = (await api.Detail(id, ct)).item;
            if (d.parent == s.target && d.name == s.name && d.dir == s.dir && d.sha == s.item!.sha) ok = true;
            else Check(Same(d, s.item!), "状态与原文件及目标均不一致，请查看 pending.json 和 115 目录");
        }
        Record(Path.Combine(logs, Path.GetFileName(p.log)), p.index, s, id, ok ? "复核符合预期" : "复核未见变更");
        File.Move(path, Path.Combine(logs, Guid.NewGuid() + "-audited.json"));
        return (ok ? "复核符合预期" : "复核未见变更") + "，未重发请求。请重新扫描。";
    }
    async Task Before(TStep s, CancellationToken ct)
    {
        if (s.item != null)
        {
            var d = await Current(s.item, ct);
            if (s.keep != null) await Current(s.keep, ct);
            if (s.op == "trash")
            {
                if (s.item.folder) Check(d.empty && s.item.name is not ("云下载" or "星标") && (await api.List(s.item, ct)).Length == 0, "目录未通过双重验空，已保留");
                return;
            }
        }
        var target = await api.Detail(s.target, ct);
        Check(target.item.folder && target.item.full == s.dir && !TidyRules.Locked(target.item, opt.protect) && !excluded.Contains(s.target) && !target.ancestors.Any(excluded.Contains) && (root.id == "0" || s.target == root.id || target.ancestors.Contains(root.id)), "目标目录已变化");
        var list = await api.List(target.item, ct);
        Check(!list.Any(x => TidyRules.Norm(x.name) == TidyRules.Norm(s.name)), "目标已出现重名，请重新扫描");
    }
    // Rebuild suggestions from verified operations. Never reuse row numbers, approvals,
    // or extend the original scan's lifetime when continuing with another category.
    TidyRun Next(IReadOnlyList<(TStep step, string id)> changes)
    {
        var next = new TidyRun(api, root, opt, logs, expires);
        next.visited.UnionWith(visited);
        next.excluded.UnionWith(excluded);
        var filesById = items.ToDictionary(f => f.id);
        foreach (var (s, id) in changes)
        {
            if (s.op == "mkdir")
            {
                var dir = new TFile(id, s.target, s.name, s.dir, true);
                filesById.Add(id, dir);
                if (opt.depth > 0) next.visited.Add(id);
                continue;
            }
            Check(filesById.TryGetValue(id, out var f) && f == s.item, "清单更新失败，请重新扫描");
            if (s.op == "trash")
            {
                filesById.Remove(id);
                next.visited.Remove(id);
                continue;
            }
            Check(s.op is "move" or "rename" && !f!.folder, "操作记录异常，请重新扫描");
            // At depth zero an archive move can put a file outside the scanned scope.
            if (!next.visited.Contains(s.target)) filesById.Remove(id);
            else filesById[id] = f! with { name = s.name, parent = s.target, dir = s.dir };
        }
        next.items.AddRange(filesById.Values);
        next.folders = next.visited.Count;
        var empty = new HashSet<string>(next.visited);
        empty.Remove(root.id);
        foreach (var item in next.items)
        {
            empty.Remove(item.parent);
            if (TidyRules.Locked(item, opt.protect)) next.excluded.Add(item.id);
            if (!item.folder)
            {
                next.files++;
                if (!item.hashed) next.nohash++;
            }
            else if (!next.visited.Contains(item.id) && !next.excluded.Contains(item.id)) next.skipped++;
        }
        next.rows = TidyRules.Make(root, opt, next.items, empty, next.excluded);
        return next;
    }

    public int verified;
    public async Task<TidyRun> Execute(string digest, string phrase, Action<string> progress, CancellationToken ct)
    {
        var p = plan ?? throw new Exception("请先核对清单");
        Check(phrase == "确认执行" && digest == p.Digest() && !used && DateTime.UtcNow < expires, "清单已失效或未确认");
        used = true;
        using var l = Lock(logs);
        string pending = PendingPath(logs);
        Check(!File.Exists(pending), "上次操作尚未核验，请先复核");
        string path = Path.Combine(logs, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + p.token);
        Durable(path + ".json", JsonSerializer.Serialize(new { digest, plan = p }, Format));
        string log = path + ".csv";
        Durable(log, "\uFEFF时间,步骤,动作,项目ID,源路径,目标,状态\r\n");
        var refs = new Dictionary<string, string>();
        var changes = new List<(TStep step, string id)>(p.steps.Length);
        foreach (var block in p.steps.Chunk(50))
        {
            await Current(root, ct);
            foreach (var original in block)
            {
                ct.ThrowIfCancellationRequested();
                var s = original.target.StartsWith('@') ? original with { target = refs[original.target] } : original;
                var i = verified + 1;
                progress($"已核验 {verified} / {p.steps.Length} 步 · " + (s.item?.name ?? s.name));
                try { await Before(s, ct); }
                catch { Record(log, i, s, s.item?.id ?? "", "未提交，前置核验中止"); throw; }
                ct.ThrowIfCancellationRequested();
                Check(DateTime.UtcNow < expires, "清单已到期，请重新扫描");
                var id = s.item?.id ?? "";
                void Save()
                {
                    Durable(pending + ".tmp", JsonSerializer.Serialize(new Pending(s, id, Path.GetFileName(log), i), Format));
                    File.Move(pending + ".tmp", pending, true);
                }
                Save(); Record(log, i, s, id, "待核验");
                // A stop request takes effect between steps. Never resubmit an ambiguous write.
                var result = await api.Write(s, CancellationToken.None);
                if (s.op == "mkdir") { id = result; Save(); refs["@" + s.name] = id; }
                Check(await Verify(api, s, id, CancellationToken.None), "115 返回结果尚未核实，请稍后复核");
                Record(log, i, s, id, "已核验"); File.Delete(pending);
                changes.Add((s, id));
                verified++;
            }
        }
        progress("已完成核验，正在更新其他类别…");
        return await Task.Run(() => Next(changes));
    }
}
