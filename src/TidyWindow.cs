using System.IO;
using System.Text.Json;
using System.Diagnostics;
namespace Local115;
partial class MainWindow
{
    static readonly string tidyLogs = Path.Combine(Paths.Root, "logs", "organize");
    TidyRun? tidy;
    readonly Dictionary<string, TFile> tidyDirs = new() { { "0", TidyRules.Root } };
    bool tidyBusy;
    ITidy? demoApi;
    readonly string demoLogs = Path.Combine(Paths.Root, "build", "tidy-demo", Guid.NewGuid().ToString("N"));
    void PublishTidy(TidyRun scan, bool continued)
    {
        Send("tidyList", new { scan.token, scan.files, scan.folders, scan.skipped, scan.nohash, scan.expires, count = scan.rows.Count, continued, undo=scan.IsUndo });
        foreach (var batch in scan.rows.Chunk(250)) Send("tidyRows", batch);
    }
    async Task Organize(string op, string key, string arg)
    {
        bool Pending() => !verify && TidyRun.HasPending(tidyLogs);
        if (op == "tidyStatus") { Send("tidyStatus", Pending()); return; }
        if (op == "tidyLogs")
        {
            Directory.CreateDirectory(tidyLogs);
            Process.Start(new ProcessStartInfo(tidyLogs) { UseShellExecute = true }); return;
        }
        if (op == "tidyStop") { if (tidyBusy) task?.Cancel(); return; }
        if (op == "tidyReset") { if (!tidyBusy) tidy = null; return; }
        if (task != null || tidyBusy) { Send("tidyEnd", new { message = "已有任务运行，请稍后再试", pending = Pending() }); return; }
        task = new(); tidyBusy = true;
        var ct = task.Token;
        string message = "";
        string[] conflicts = [];
        bool finishedUndo = false;
        ITidy Client() => verify ? demoApi ??= TidyTest.Demo() : Drive.Tidy(library);
        string folder = verify ? demoLogs : tidyLogs;
        void Report(string s) => Send("tidyProgress", s);
        try
        {
            if (op == "tidyBrowse" || op == "tidyScan")
            {
                if (!tidyDirs.TryGetValue(key, out var root)) throw new Exception("请从根目录重新选取范围");
                var api = Client();
                if (op == "tidyBrowse")
                {
                    var list = (await api.List(root, ct)).Where(x => x.folder).ToArray();
                    foreach (var d in list) tidyDirs[d.id] = d;
                    Send("tidyDirs", new { root, list }); return;
                }
                tidy = null;
                var opt = JsonSerializer.Deserialize<TOptions>(arg) ?? throw new Exception("请检查选项");
                var scan = new TidyRun(api, root, opt, folder);
                await scan.Scan(Report, ct);
                tidy = scan;
                PublishTidy(scan, false);
                return;
            }
            if (op == "tidyHistory")
            {
                Send("tidyHistory", TidyRun.History(folder, Client().AccountId)); return;
            }
            if (op == "tidyUndo")
            {
                tidy = null;
                tidy = await TidyRun.UndoScan(Client(), folder, key, Report, ct);
                PublishTidy(tidy,false);
                message = "撤回预览只读取网盘。勾选要恢复的原名，再核对执行。";
                return;
            }
            if (op == "tidyAudit")
            {
                message = await TidyRun.Audit(Drive.Tidy(library), tidyLogs, ct); tidy = null; return;
            }
            var run = tidy ?? throw new Exception("请重新扫描");
            if (op == "tidyExport")
            {
                await Task.Run(run.Export, ct); message = "目录树与建议已导出到整理记录文件夹"; return;
            }
            if (op == "tidyPlan")
            {
                var p = run.Prepare(key, JsonSerializer.Deserialize<int[]>(arg)!);
                Send("tidyPreview", new
                {
                    digest = p.Digest(),
                    p.scope,
                    p.options,
                    ids = p.rows.Select(r => r.index),
                    count = p.steps.Length,
                    create = p.steps.Where(s => s.op == "mkdir").Select(s => s.name),
                    move = p.steps.Count(s => s.op == "move"),
                    rename = p.steps.Count(s => s.op == "rename"),
                    trash = p.steps.Count(s => s.op == "trash"),
                    p.expires
                });
                return;
            }
            if (op == "tidyApply")
            {
                if (run.AccountId != Client().AccountId) throw new Exception("登录账号已变化，请重新扫描");
                var next = await run.Execute(key, arg, Report, ct);
                conflicts = run.conflicts.ToArray();
                if (run.IsUndo)
                {
                    finishedUndo = true;
                    message = $"已核验撤回 {run.verified} 项。未撤回的记录可在「撤回改名」中再次查看。";
                    return;
                }
                PublishTidy(next, true);
                tidy = next;
                message = $"已核验 {run.verified} 步，所有类别已更新。" +
                    (next.rows.Any(r => r.action != "") ? "可直接继续核对其他类别。" : "当前没有待执行的建议。");
            }
        }
        catch (Exception ex)
        {
            message = ex switch { OperationCanceledException => ct.IsCancellationRequested ? "已停止" : "115 连接超时", IOException => "无法写入记录或另一个窗口正在整理，请检查日志目录", _ => ex.GetType() == typeof(Exception) ? ex.Message : "操作未完成，请检查 115 登录和网络后重试" };
            if (tidy?.used == true)
                {
                    conflicts = tidy.conflicts.ToArray();
                    message += $" · 已核验 {tidy.verified} / {tidy.plan!.steps.Length} 步。";
                    message += Pending() ? "请先只读复核。" : "请重新扫描后继续。";
                }
        }
        finally
        {
            bool reset = finishedUndo || tidy?.used == true || op == "tidyAudit";
            if (reset) tidy = null;
            task.Dispose(); task = null; tidyBusy = false;
            Send("tidyEnd", new { message, reset, conflicts, pending = Pending() });
        }
    }
}
