using System.IO;
namespace Local115;
static class TidyTest
{
    static void Assert(bool x, string why) { if (!x) throw new Exception(why); }
    sealed class Fake : ITidy
    {
        public Dictionary<string, TFile> data = new() { { "0", TidyRules.Root } };
        public int writes, lists;
        public bool interrupt;
        public TFile Add(string id, string parent, string name, long size = 0, char hash = 'A')
        {
            return data[id] = new(id, parent, name, data[parent].full, size == 0, size, size == 0 ? "" : new string(hash, 40));
        }
        public Task<TFile[]> List(TFile dir, CancellationToken ct)
        {
            lists++;
            return Task.FromResult(data.Values.Where(x => x.parent == dir.id).ToArray());
        }
        public Task<TInfo> Detail(string id, CancellationToken ct)
        {
            List<string> path = []; var f = data[id];
            for (var p = f.parent; p != ""; p = data[p].parent) path.Add(p);
            return Task.FromResult(new TInfo(f, !data.Values.Any(x => x.parent == id), path.ToArray()));
        }
        public Task<string> Write(TStep s, CancellationToken ct)
        {
            writes++;
            if (s.op == "mkdir") return Task.FromResult(Add((10000 + writes).ToString(), s.target, s.name).id);
            var f = s.item!;
            if (s.op == "trash") data.Remove(f.id);
            else data[f.id] = f with { name = s.name, dir = s.dir, parent = s.target };
            if (interrupt) throw new Exception("simulated");
            return Task.FromResult(f.id);
        }
    }
    static async Task Deny(Func<Task> run)
    {
        try { await run(); } catch { return; }
        throw new Exception("unsafe request accepted");
    }
    public static ITidy Demo()
    {
        var a = new Fake();
        a.Add("1", "0", "演示目录"); a.Add("2", "1", "云下载"); a.Add("3", "1", "ltx破解"); a.Add("4", "1", "待整理");
        a.Add("5", "1", "示例资料.pdf", 2400000);
        a.Add("6", "1", "推广广告.mp4", 13000000);
        a.Add("7", "1", "示例资料副本.pdf", 2400000);
        a.Add("8", "1", "空目录");
        for (int i = 0; i < 5; i++)
        {
            var stem = "DEMO-" + (120 + i) + "-CD" + (i % 2 + 1);
            a.Add((20 + i).ToString(), "2", stem + ".mp4", 3500000000 + i * 12344567L, (char)('A' + i));
            a.Add((30 + i).ToString(), i < 2 ? "3" : "4", stem + ".mkv", (i < 2 ? 2600000000L : 4800000000L) + i * 13445566, (char)('1' + i));
        }
        a.Add("9", "1", "[demo.com]春日旅行 下集.mp4", 210000000);
        a.Add("90", "4", "春日旅行 备份.mp4", 210000000);
        return a;
    }
    static async Task Continuation(string logs)
    {
        var api = new Fake();
        api.Add("1","0","A"); api.Add("2","0","B"); api.Add("3","0","星标");
        api.Add("4","1","[demo.com]旅行.mp4",1000);
        api.Add("5","2","备份.mp4",1000);
        api.Add("6","3","备份.mp4",1000);
        api.Add("7","0","旅行.mp4",2000,'B');
        var run = new TidyRun(api, TidyRules.Root, new(8,true,"","",[]), logs);
        await run.Scan(_=>{},default);
        var originalToken = run.token;
        var originalDeadline = run.expires;
        TPlan Plan(string mode) => run.Prepare(run.token,run.rows.Where(r=>r.mode==mode).Select(r=>r.index).ToArray());
        async Task<TidyRun> Apply(TPlan p) => await run.Execute(p.Digest(),"确认执行",_=>{},default);
        int before=api.lists;
        var clean=Plan("clean");
        run=await Apply(clean);
        Assert(api.lists==before+1 && run.token!=originalToken && run.expires==originalDeadline,"no rescan after rename");
        Assert(!run.rows.Any(x=>x.mode=="clean") && run.rows.Single(x=>x.mode=="exact").keep?.name=="旅行.mp4","renamed keeper");
        await Deny(()=>Task.FromResult(run.Prepare(originalToken,[0])));
        var exact=Plan("exact");
        await Deny(()=>Apply(clean));
        Assert(api.writes==1,"old approval invalid");
        run=await Apply(exact);
        Assert(run.files==2 && !run.rows.Any(r=>r.item.id=="5"||r.mode=="exact") && api.data.ContainsKey("6"),"recycle updates all categories");
        Assert(run.rows.Single(r=>r.mode=="empty").item.id=="2","newly emptied folder");
        run=await Apply(Plan("empty"));
        Assert(run.folders==2 && !run.rows.Any(r=>r.item.id=="2"),"folder removed");
        var flat=Plan("flat");
        Assert(flat.steps.Length==2 && flat.steps[0].op=="rename","move conflict");
        run=await Apply(flat);
        Assert(run.rows.Any(r=>r.item.id=="4" && r.item.full=="/旅行 (2).mp4") && run.rows.All(r=>r.mode!="flat"),"rename then move");
        run=await Apply(Plan("classify"));
        Assert(run.rows.Where(r=>r.mode=="flat").Count(r=>r.item.dir=="/视频")==2 && run.rows.All(r=>r.mode!="classify"),"resolved new folder reference");
        var next=Plan("flat");
        api.data[next.rows[0].item.id]=next.rows[0].item with {name="externally changed.mp4"};
        int writes=api.writes;
        await Deny(()=>Apply(next));
        Assert(api.writes==writes,"external changes stopped");
        var shallow = new TidyRun(api, TidyRules.Root, new(0,true,"","",[]), logs);
        api.Add("42","0","memo.txt",120);
        await shallow.Scan(_=>{},default);
        run=shallow;
        run=await Apply(Plan("classify"));
        Assert(run.files==0 && run.folders==1 && run.rows.All(r=>r.mode!="empty") && run.skipped==3,"depth limit after archiving");
    }
    static async Task<string> Offline()
    {
        var logs = Path.Combine(Path.GetTempPath(), "115-tidy-" + Guid.NewGuid().ToString("N"));
        await Continuation(logs);
        Fake a = new();
        a.Add("1", "0", "ltx破解"); a.Add("2", "0", "整理"); a.Add("3", "0", "星标"); a.Add("4", "0", "空夹"); a.Add("5", "0", "配套"); a.Add("6", "0", "云下载");
        a.Add("10", "1", "XYZ-123-CD1.mp4", 100);
        a.Add("11", "2", "XYZ-123-CD1.mkv", 200, 'B');
        a.Add("12", "2", "XYZ-123-CD2.mkv", 200, 'C');
        a.Add("13", "2", "XYZ-123.mkv", 200, 'D');
        a.Add("14", "2", "www.abc.com@xyz123-CD2.mp4", 110, 'D');
        a.Add("15", "2", "[abc.com]演出 第1集.mov", 100, 'F');
        a.Add("16", "2", "安装教程.mp4", 10);
        a.Add("17", "2", "安装教程花絮.mp4", 10);
        a.Add("18", "3", "广告.mp4", 20);
        a.Add("19", "5", "demo.srt", 10);
        a.Add("20", "5", "demo.mkv", 100);
        a.Add("21", "0", "同名.txt", 10, 'B'); a.Add("22", "2", "同名.txt", 10, 'B');
        a.Add("23", "2", "XYZ-123-CD3.mkv", 1000, 'B');
        a.Add("24", "2", "XYZ-123-CD3.mp4", 1000, 'C');
        a.Add("26", "2", "TEST-999-CD1.mp4", 302, 'D');
        a.Add("27", "2", "TEST-999-CD2.mp4", 302, 'D');
        async Task<TidyRun> Scan(int depth = 8)
        {
            var r = new TidyRun(a, TidyRules.Root, new(depth, true, ".txt", ".md", []), logs);
            await r.Scan(_ => { }, default); return r;
        }
        var limited = await Scan(0);
        Assert(limited.skipped == 5 && limited.files == 1 && !limited.rows.Any(x => x.mode == "empty"), "depth");
        var excluded = new TidyRun(a, TidyRules.Root, new(8, true, "", "", ["2"]), logs);
        await excluded.Scan(_ => { }, default);
        Assert(!excluded.rows.Any(r => r.item.parent == "2"), "exclusions");
        var r = await Scan();
        var rows = r.rows;
        Assert(!rows.Any(x => x.mode == "exact" && (x.item.id == "26" || x.item.id == "27")), "exact split guard");
        Assert(rows.Count(x => x.mode == "version") == 2 && rows.Single(x => x.mode == "version" && x.item.id == "11").keep?.id == "10", "versions");
        Assert(rows.Single(x => x.mode == "ads").item.id == "16" && !rows.Any(x => x.item.id == "18" || x.item.id == "20" && x.action != ""), "protect");
        Assert(rows.Any(x => x.name == "XYZ-123-CD2.mp4") && rows.Any(x => x.name == "演出 第1集.mov"), "clean");
        Assert(rows.Count(x => x.mode == "replace") == 2 && rows.Single(x => x.mode == "exact" && x.item.id == "22").keep!.id == "21", "hash");
        Assert(rows.Single(x => x.mode == "empty").item.id == "4", "empty");
        var p = r.Prepare(r.token, [rows.Single(x => x.mode == "flat" && x.item.id == "22").index]);
        Assert(p.steps.Length == 2 && p.steps[0].name == "同名 (2).txt", "collision");
        Task Go(TidyRun run, TPlan plan) => run.Execute(plan.Digest(), "确认执行", _ => { }, default);
        await Deny(() => r.Execute(p.Digest(), "", _ => { }, default));
        await Deny(() => r.Execute("wrong", "确认执行", _ => { }, default));
        Assert(a.writes == 0, "unauthorized write");
        await Go(r, p); await Deny(() => Go(r, p)); Assert(a.writes == 2 && a.data["22"].parent == "0", "move");
        async Task<(TidyRun, TPlan)> Plan(string mode)
        {
            var x = await Scan(); return (x, x.Prepare(x.token, x.rows.Where(y => y.mode == mode).Select(y => y.index).ToArray()));
        }
        (r, p) = await Plan("empty"); a.Add("25", "4", "new", 15); await Deny(() => Go(r, p)); Assert(a.writes == 2, "nonempty");
        (r, p) = await Plan("version"); a.data["10"] = a.data["10"] with { name = "change" }; await Deny(() => Go(r, p)); Assert(a.writes == 2, "keeper changed");
        (r, p) = await Plan("ads"); a.interrupt = true; await Deny(() => Go(r, p)); a.interrupt = false;
        Assert(TidyRun.HasPending(logs), "pending"); await TidyRun.Audit(a, logs, default);
        Assert(!TidyRun.HasPending(logs) && a.writes == 3, "audit resubmit");
        for (int i = 100; i < 155; i++) a.Add(i.ToString(), "2", "f" + i + ".jpg", i);
        (r, p) = await Plan("classify"); await Go(r, p);
        Assert(r.verified > 50 && r.verified == p.steps.Length && a.data["100"].dir == "/图片", "batch");
        foreach (var file in Directory.GetFiles(logs)) File.Delete(file);
        Directory.Delete(logs);
        return "PASS continuation, fresh approvals, scope, rules, depth, protected, subtitles, parts, LTX, hash, ads, clean, replacement, collision, approval, replay, stale, empty, pending, audit, batch=" + r.verified;
    }
    static async Task<string> ReadOnly()
    {
        var api = Drive.Tidy(new Library());
        var root = await api.List(TidyRules.Root, default);
        var sample = root.First(x => x.folder && !x.star);
        var item = await api.Detail(sample.id, default);
        Assert(item.item.full == sample.full && item.item.parent == sample.parent && item.item.folder, "folder mismatch");
        var list = await api.List(sample, default);
        var file = list.FirstOrDefault(f => f.hashed);
        if (file != null)
        {
            var d = (await api.Detail(file.id, default)).item;
            Assert(d.full == file.full && d.parent == file.parent && d.sha == file.sha, "file mismatch");
        }
        var scan = new TidyRun(api, sample, new TOptions(0, true, "", "", []), "");
        await scan.Scan(_ => { }, default);
        Assert(scan.files == list.Count(x => !x.folder) && scan.folders == 1, "scan");
        return $"PASS rules={scan.rows.Count} read-only root={root.Length} sample={list.Length} checkedFile={file != null}";
    }
    public static async Task<int> Run(bool live)
    {
        string path = Paths.Data(live ? "tidy-read.txt" : "tidy-test.txt");
        try { File.WriteAllText(path, live ? await ReadOnly() : await Offline()); return 0; }
        catch (Exception ex) { File.WriteAllText(path, live ? ex.GetType().Name + " " + (ex.GetType() == typeof(Exception) ? ex.Message : "") : ex.ToString()); return 1; }
    }
}
